// Whole disks (\\.\PhysicalDrive0, 1, ...): listed so that drives Windows gives no letter, such as a memory card or USB
// stick formatted on a Mac, can still be scanned; and which disk a folder is on, so recovered files never go back onto
// the disk being scanned.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Kudurescue.Core
{
    /// <summary>A whole disk: every partition on it, with a letter or not.</summary>
    public sealed class DiskDetails
    {
        /// <summary>Windows' number for it (Disk 0 is usually the one Windows is on).</summary>
        public int Number { get; set; }
        /// <summary>How big it is.</summary>
        public long Size { get; set; }
        /// <summary>Its make and model.</summary>
        public string Product { get; set; }
        /// <summary>What kind of disk.</summary>
        public DriveKind Kind { get; set; }
        /// <summary>The letters of the drives on it, like "E:".</summary>
        public List<string> Letters { get; set; } = new List<string>();
        /// <summary>True when Windows is on it.</summary>
        public bool IsSystem { get; set; }

        /// <summary>Where Windows opens it.</summary>
        public string Path => Disks.PathOf(Number);
        /// <summary>Its name, like "Disk 2".</summary>
        public string Name => Disks.NameOf(Number);

        /// <summary>It in words: name, model, size and the letters on it.</summary>
        public string Title
        {
            get
            {
                var text = Name + (string.IsNullOrWhiteSpace(Product) ? string.Empty : " · " + Product) + " · " + Format.Size(Size);
                text += Letters.Count == 0 ? " · " + Lang.T("no drive letter") : " · " + string.Join(" ", Letters);
                if (IsSystem) text += " · " + Lang.T("Windows is on it");
                return text;
            }
        }
    }

    public static class Disks
    {
        /// <summary>How whole disks are named to Windows.</summary>
        public const string Prefix = @"\\.\PhysicalDrive";

        /// <summary>Where Windows opens disk <paramref name="number"/>.</summary>
        public static string PathOf(int number) => Prefix + number;

        /// <summary>Its name as shown, like "Disk 2".</summary>
        public static string NameOf(int number) => Lang.T("Disk {0}", number);

        /// <summary>The disk number in a path like \\.\PhysicalDrive2, or -1 when it's something else (an image file).</summary>
        public static int NumberOf(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return -1;
            var rest = path.Substring(Prefix.Length);
            return rest.Length > 0 && rest.Length <= 3 && rest.All(char.IsDigit) ? int.Parse(rest) : -1;
        }

        /// <summary>Every disk on this PC. Works without administrator rights; reading one needs them.</summary>
        public static List<DiskDetails> List()
        {
            var list = new List<DiskDetails>();
            var drives = Drives.List();
            var letters = drives.Where(d => d.Size > 0).Select(d => (Drive: d, Disks: DisksOf(@"\\.\" + d.Letter))).ToList();
            var misses = 0;
            for (var n = 0; n < 64 && misses < 8; n++)
            {
                using (var handle = Native.CreateFile(PathOf(n), 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (handle.IsInvalid) { misses++; continue; }
                    misses = 0;
                    var disk = new DiskDetails { Number = n };
                    var geometry = new byte[256];
                    if (Native.DeviceIoControl(handle, Native.IOCTL_DISK_GET_DRIVE_GEOMETRY_EX, null, 0, geometry, geometry.Length, out var got, IntPtr.Zero) && got >= 32)
                        disk.Size = BitConverter.ToInt64(geometry, 24);
                    var (product, kind) = Drives.Ask(handle, false);
                    disk.Product = product;
                    disk.Kind = kind;
                    foreach (var (drive, _) in letters.Where(x => x.Disks.Contains(n)))
                    {
                        disk.Letters.Add(drive.Letter);
                        if (drive.IsSystem) disk.IsSystem = true;
                    }
                    if (disk.Size > 0) list.Add(disk);
                }
            }
            return list;
        }

        /// <summary>The disks a drive is on (a drive spread over several disks is on each), from a path like \\.\E: or \\?\Volume{...}.</summary>
        public static List<int> DisksOf(string volume)
        {
            var result = new List<int>();
            try
            {
                using (var handle = Native.CreateFile(volume.TrimEnd('\\'), 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (handle.IsInvalid) return result;
                    var output = new byte[8 + 24 * 32];
                    if (!Native.DeviceIoControl(handle, Native.IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, null, 0, output, output.Length, out var got, IntPtr.Zero)) return result;
                    result.AddRange(DiskNumbers(output, got));
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is IOException) { }
            return result;
        }

        /// <summary>The disk numbers in Windows' answer: a count, then 24 bytes per piece of the drive, starting with its disk.</summary>
        public static IEnumerable<int> DiskNumbers(byte[] answer, int length)
        {
            if (length < 8) yield break;
            var count = BitConverter.ToInt32(answer, 0);
            for (var i = 0; i < count && 8 + i * 24 + 4 <= length; i++) yield return BitConverter.ToInt32(answer, 8 + i * 24);
        }

        /// <summary>
        /// Whether a folder is on disk <paramref name="number"/> (on any of its drives, also through links and stand-in
        /// letters). When Windows can't say for a folder on this PC, it counts as on it, so nothing is saved there by mistake.
        /// Network folders are never on it.
        /// </summary>
        public static bool IsOnDisk(string folder, int number)
        {
            var full = System.IO.Path.GetFullPath(folder);
            if (full.StartsWith(@"\\", StringComparison.Ordinal) && !full.StartsWith(@"\\?\", StringComparison.Ordinal) && !full.StartsWith(@"\\.\", StringComparison.Ordinal))
                return false;
            try
            {
                var root = System.IO.Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Network) return false;
            }
            catch (ArgumentException) { }
            var real = Drives.RealVolume(full);
            if (real == null)
            {
                var mount = new StringBuilder(1024);
                var name = new StringBuilder(128);
                if (Native.GetVolumePathName(full, mount, mount.Capacity) && Native.GetVolumeNameForVolumeMountPoint(mount.ToString(), name, name.Capacity))
                    real = name.ToString();
            }
            if (real == null) return true;
            var disks = DisksOf(real);
            return disks.Count == 0 || disks.Contains(number);
        }
    }
}
