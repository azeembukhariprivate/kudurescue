// A file system (NTFS, FAT, exFAT, Mac OS Extended, a Previous Version, the deep scan) and opening the right one for a drive.
using System;
using System.IO;
using System.Text;
using System.Threading;

namespace Kudurescue.Core
{
    /// <summary>A drive opened read-only in one of the formats KUDURESCUE understands (NTFS, FAT12/16/32, exFAT, Mac OS Extended).</summary>
    public interface IVolume : IDisposable
    {
        IBlockDevice Device { get; }

        /// <summary>"NTFS", "FAT32", "exFAT", …</summary>
        string FormatName { get; }

        int ClusterSize { get; }

        /// <summary>Where a cluster starts on the drive, in bytes.</summary>
        long ClusterOffset(long cluster);

        /// <summary>Lists the deleted files, reporting progress and each file found to <paramref name="scan"/>.</summary>
        void Scan(QuickScan scan, CancellationToken cancel);
    }

    public static class Volumes
    {
        /// <summary>Opens a drive or image in whichever supported format it has.</summary>
        public static IVolume Open(IBlockDevice device, bool ownsDevice = true)
        {
            try
            {
                var sector = new byte[Math.Max(2048, device.SectorSize)];
                device.Read(0, sector, 0, (int)Math.Min(sector.Length, device.Length));
                var oem = Encoding.ASCII.GetString(sector, 3, 8);
                if (oem == "NTFS    " || oem == "-FVE-FS-") return NtfsVolume.Open(device, ownsDevice);
                if (oem == "EXFAT   ") return ExFatVolume.Open(device, ownsDevice);
                if (FatBoot.Looks(sector)) return FatVolume.Open(device, ownsDevice);
                if (HfsPlusVolume.Looks(sector)) return HfsPlusVolume.Open(device, ownsDevice);
                if (HfsPlusVolume.LooksApfs(sector))
                    throw new InvalidDataException("This drive uses APFS, the format Macs have used since 2017. Its deleted files can be found with Deep scan, which looks for them by what's inside them.");
                throw new InvalidDataException("This drive's format isn't recognised. It may be damaged, unformatted or use a format KUDURESCUE doesn't support.");
            }
            catch
            {
                if (ownsDevice) device.Dispose();
                throw;
            }
        }
    }
}
