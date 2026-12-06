// The drives on this PC: their letter, name, file system, size, free room, kind (SSD, hard disk, USB, memory card) and
// whether TRIM is on.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Kudurescue.Core
{
    /// <summary>What kind of drive it is.</summary>
    public enum DriveKind { InternalSsd, InternalHdd, Usb, MemoryCard, Virtual, Other }

    public sealed class DriveDetails
    {
        /// <summary>Its letter, like "D:".</summary>
        public string Letter { get; set; }  // "D:"
        /// <summary>Its name.</summary>
        public string Label { get; set; }
        /// <summary>Its file system.</summary>
        public string Format { get; set; }
        /// <summary>How big it is.</summary>
        public long Size { get; set; }
        /// <summary>How much room is free.</summary>
        public long Free { get; set; }
        /// <summary>What kind of drive.</summary>
        public DriveKind Kind { get; set; }
        /// <summary>True when TRIM is on (an SSD wipes deleted files soon, so less can be found).</summary>
        public bool Trim { get; set; }
        /// <summary>True for the Windows drive.</summary>
        public bool IsSystem { get; set; }
        /// <summary>The drive's make and model.</summary>
        public string Product { get; set; }

        /// <summary>Its top folder.</summary>
        public string Root => Letter + "\\";
        /// <summary>True for NTFS.</summary>
        public bool IsNtfs => string.Equals(Format, "NTFS", StringComparison.OrdinalIgnoreCase);
        /// <summary>True for FAT12, FAT16 or FAT32.</summary>
        public bool IsFat => Format != null && (Format.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) || Format.Equals("exFAT", StringComparison.OrdinalIgnoreCase));

        /// <summary>SSDs with TRIM wipe deleted data soon after deletion, so there's little left to find.</summary>
        public bool TrimWarning => Kind == DriveKind.InternalSsd && Trim;

        public string KindText
        {
            get
            {
                switch (Kind)
                {
                    case DriveKind.InternalSsd: return "Internal SSD";
                    case DriveKind.InternalHdd: return "Internal hard drive";
                    case DriveKind.Usb: return "USB drive";
                    case DriveKind.MemoryCard: return "Memory card";
                    case DriveKind.Virtual: return "Virtual drive";
                    default: return "Drive";
                }
            }
        }

        /// <summary>Its name as shown.</summary>
        public string Title => string.IsNullOrWhiteSpace(Label) ? (string.IsNullOrWhiteSpace(Product) ? KindText : Product) : Label;
    }

    public static class Drives
    {
        /// <summary>Every drive that can be looked at.</summary>
        public static List<DriveDetails> List()
        {
            var list = new List<DriveDetails>();
            var system = (Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\").Substring(0, 2).ToUpperInvariant();
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                var details = new DriveDetails { Letter = d.Name.Substring(0, 2).ToUpperInvariant() };
                details.IsSystem = details.Letter == system;
                try
                {
                    if (!d.IsReady) { details.Format = "Not ready"; }
                    else
                    {
                        details.Label = d.VolumeLabel;
                        details.Format = d.DriveFormat;
                        details.Size = d.TotalSize;
                        details.Free = d.AvailableFreeSpace;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    details.Format = "Locked or not ready";
                }
                Describe(details, d.DriveType == DriveType.Removable);
                list.Add(details);
            }
            return list;
        }

        /// <summary>Asks Windows what kind of device the drive is on (USB, SD card, SSD) and whether it uses TRIM. Works without administrator rights.</summary>
        private static void Describe(DriveDetails details, bool removable)
        {
            details.Kind = removable ? DriveKind.Usb : DriveKind.InternalHdd;
            try
            {
                using (var handle = Native.CreateFile(@"\\.\" + details.Letter, 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (handle.IsInvalid) return;
                    var (product, kind) = Ask(handle, removable);
                    details.Product = product;
                    details.Kind = kind;
                    var trim = Query(handle, 8, 12); // StorageDeviceTrimProperty
                    details.Trim = trim != null && trim.Length >= 9 && trim[8] != 0;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is IOException)
            {
                // Not on Windows, or the device doesn't answer: keep the simple guess.
            }
        }

        /// <summary>A drive's or disk's make and model and what kind of device it is (USB, SD card, SSD, hard disk).</summary>
        internal static (string Product, DriveKind Kind) Ask(Microsoft.Win32.SafeHandles.SafeFileHandle handle, bool removable)
        {
            var kind = removable ? DriveKind.Usb : DriveKind.InternalHdd;
            string product = null;
            var device = Query(handle, 0, 1024); // StorageDeviceProperty
            if (device != null && device.Length >= 32)
            {
                var bus = BitConverter.ToInt32(device, 28);
                var productOffset = BitConverter.ToInt32(device, 16);
                product = ReadString(device, productOffset);
                switch (bus)
                {
                    case 7: kind = DriveKind.Usb; break;            // BusTypeUsb
                    case 0xC: case 0xD: kind = DriveKind.MemoryCard; break; // BusTypeSd, BusTypeMmc
                    case 0xE: case 0xF: kind = DriveKind.Virtual; break;   // BusTypeVirtual, BusTypeFileBackedVirtual
                }
            }
            if (kind == DriveKind.InternalHdd)
            {
                var seek = Query(handle, 7, 12); // StorageDeviceSeekPenaltyProperty
                if (seek != null && seek.Length >= 9 && seek[8] == 0) kind = DriveKind.InternalSsd;
            }
            return (product, kind);
        }

        /// <summary>Asks a drive for some of its details.</summary>
        private static byte[] Query(Microsoft.Win32.SafeHandles.SafeFileHandle handle, int propertyId, int size)
        {
            var query = new byte[12];
            BitConverter.GetBytes(propertyId).CopyTo(query, 0); // QueryType 0 = PropertyStandardQuery
            var output = new byte[size];
            return Native.DeviceIoControl(handle, Native.IOCTL_STORAGE_QUERY_PROPERTY, query, query.Length, output, output.Length, out var returned, IntPtr.Zero)
                ? output.Take(returned).ToArray() : null;
        }

        /// <summary>A text inside a drive's answer.</summary>
        private static string ReadString(byte[] data, int offset)
        {
            if (offset <= 0 || offset >= data.Length) return null;
            var end = offset;
            while (end < data.Length && data[end] != 0) end++;
            var s = Encoding.ASCII.GetString(data, offset, end - offset).Trim();
            return s.Length == 0 ? null : s;
        }

        /// <summary>
        /// Whether a folder is on the given drive, also when the drive is mounted in a folder, or the folder is reached
        /// through a link (a junction or symbolic link) or a stand-in drive letter (subst) that leads onto the drive.
        /// Recovered files must never be saved to the drive they're recovered from.
        /// </summary>
        public static bool IsOnDrive(string folder, string drive)
        {
            var letter = VolumeDevice.DriveLetter(drive);
            try
            {
                var full = Path.GetFullPath(folder);
                // Where the folder really is: Windows follows every link and stand-in letter for us.
                var real = RealVolume(full);
                if (real != null)
                {
                    var scanned = new StringBuilder(128);
                    if (Native.GetVolumeNameForVolumeMountPoint(letter + @":\", scanned, scanned.Capacity))
                        return string.Equals(real, scanned.ToString(), StringComparison.OrdinalIgnoreCase);
                }
                var mount = new StringBuilder(1024);
                if (Native.GetVolumePathName(full, mount, mount.Capacity))
                {
                    var a = new StringBuilder(128);
                    var b = new StringBuilder(128);
                    if (Native.GetVolumeNameForVolumeMountPoint(mount.ToString(), a, a.Capacity) &&
                        Native.GetVolumeNameForVolumeMountPoint(letter + @":\", b, b.Capacity))
                        return string.Equals(a.ToString(), b.ToString(), StringComparison.OrdinalIgnoreCase);
                }
                return char.ToUpperInvariant(full[0]) == letter && full.Length > 1 && full[1] == ':';
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                return char.ToUpperInvariant(folder.TrimStart()[0]) == letter;
            }
        }

        /// <summary>
        /// The volume a folder is really on ("\\?\Volume{...}\"), after following links and stand-in drive letters, or
        /// null when Windows can't say (a network folder, for one). A folder that doesn't exist yet is looked up through
        /// the nearest folder above it that does.
        /// </summary>
        public static string RealVolume(string folder)
        {
            var existing = Path.GetFullPath(folder);
            while (!Directory.Exists(existing))
            {
                var parent = Path.GetDirectoryName(existing);
                if (string.IsNullOrEmpty(parent)) return null;
                existing = parent;
            }
            using (var handle = Native.CreateFile(existing, 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE | Native.FILE_SHARE_DELETE,
                IntPtr.Zero, Native.OPEN_EXISTING, Native.FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero))
            {
                if (handle.IsInvalid) return null;
                var path = new StringBuilder(1024);
                var length = Native.GetFinalPathNameByHandle(handle, path, (uint)path.Capacity, Native.VOLUME_NAME_GUID);
                if (length == 0 || length >= path.Capacity) return null;
                // "\\?\Volume{guid}\rest\of\path": keep the volume part, with its closing backslash.
                var text = path.ToString();
                var end = text.IndexOf('}');
                return text.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) && end > 0 && end + 1 < text.Length
                    ? text.Substring(0, end + 2) : null;
            }
        }

        /// <summary>Free space where the folder is, or -1 if unknown.</summary>
        public static long FreeSpace(string folder)
        {
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(folder));
                if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return -1;
                var d = new DriveInfo(root);
                return d.IsReady ? d.AvailableFreeSpace : -1;
            }
            catch
            {
                return -1;
            }
        }
    }
}
