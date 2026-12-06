// The tests for Mac drives: Mac OS Extended read from a drive made on a Mac and from a drive made byte by byte with
// files deleted the way a Mac deletes them, Mac partitions in a disk, and APFS sent to Deep scan.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Kudurescue.Core;

namespace Kudurescue.Tests
{
    internal static partial class Program
    {
        /// <summary>A Mac OS Extended drive made on a Mac: folders, names, sizes and where each file's data is.</summary>
        private static void HfsFromAMac()
        {
            using (var volume = Volumes.Open(new ImageDevice(Samples.HfsPlus)))
            {
                var hfs = volume as HfsPlusVolume;
                Check(hfs != null, "opened as Mac OS Extended");
                Equal("Mac OS Extended", volume.FormatName, "format");
                Equal(4096, volume.ClusterSize, "block size");
                var files = hfs.Existing();
                FoundFile F(string rel) => files.FirstOrDefault(f => f.RelativePath == rel) ?? throw new Exception(rel + " not in " + string.Join(", ", files.Select(f => f.RelativePath)));
                Equal(53L, F(@"a_directory\a_file").Size, "a file in a folder, with its size");
                Equal(22L, F(@"a_directory\another_file").Size, "another one");
                Equal(116L, F("passwords.txt").Size, "a file at the top");
                Equal(new DateTime(2022, 1, 14, 7, 19, 42, DateTimeKind.Utc), F(@"a_directory\a_file").Modified, "the time it was changed, in UTC");
                string Read(FoundFile f)
                {
                    var b = new byte[f.Size];
                    volume.Device.Read(volume.ClusterOffset(f.Runs[0].Lcn), b, 0, b.Length);
                    return Encoding.ASCII.GetString(b);
                }
                Equal("This is a text file.\n\nWe should be able to parse it.\n", Read(F(@"a_directory\a_file")), "its data is where the catalog says");
                Equal("This is another file.\n", Read(F(@"a_directory\another_file")), "and the other's");
                Check(!files.Any(f => f.Name == "a_link"), "a link to another file isn't a file of its own");
                Equal(0, QuickScan.RunToEnd(volume, "mac").Count, "nothing was deleted on it");
                Check(hfs.FreeRanges().Sum(r => r.Length) > 3_000_000 && hfs.FreeRanges().All(r => !hfs.IsUsed(r.Start / 4096)), "its free space, from the allocation file");
            }
        }

        /// <summary>Deleted files on a journaled Mac drive: from the journal and from a catalog piece no longer used.</summary>
        private static void HfsDeletedFiles()
        {
            var path = Path.Combine(_temp, "mac.img");
            var made = HfsPlusSample.Write(path);
            var dest = Path.Combine(_temp, "mac-recovered");
            List<FoundFile> found;
            using (var volume = Volumes.Open(new ImageDevice(path)))
            {
                Equal("Mac OS Extended", volume.FormatName, "format");
                found = QuickScan.RunToEnd(volume, "mac");
                Recovery.Run(volume, found.Where(f => f.CanRecover).ToList(), new RecoverOptions { Destination = dest });
                var existing = ((HfsPlusVolume)volume).Existing().Select(f => f.RelativePath).ToList();
                Check(made.Existing.All(existing.Contains), "the files there now: " + string.Join(", ", existing));
            }
            FoundFile F(string rel) => found.FirstOrDefault(f => f.RelativePath == rel) ?? throw new Exception(rel + " not found in " + string.Join(", ", found.Select(f => f.RelativePath)));
            foreach (var pair in made.Recoverable)
            {
                Equal(Chance.Excellent, F(pair.Key).Chance, pair.Key + " can come back whole");
                Check(File.ReadAllBytes(Path.Combine(dest, pair.Key.Replace('\\', Path.DirectorySeparatorChar))).SequenceEqual(pair.Value), pair.Key + " recovered byte for byte");
            }
            Equal(2, F(@"Photos\party.jpg").Runs.Count, "a file in two pieces");
            Equal(10, F("huge.dat").Runs.Count, "a file in ten pieces: the last two from an older piece of the extents file");
            Equal(new DateTime(2024, 4, 20, 15, 30, 0, DateTimeKind.Utc), F(@"Trip\map.png").Modified, "the time it was changed");
            Equal(Chance.Overwritten, F(made.Overwritten).Chance, "a file whose blocks another file uses now");
            Check(!found.Any(f => f.Name == made.Skipped), "the Mac's own .DS_Store files aren't listed");
            Check(!found.Any(f => made.Existing.Contains(f.RelativePath)), "files still there aren't listed");
            Equal(made.Recoverable.Count + 1, found.Count, "each deleted file once, though the journal and the catalog both have it");
        }

        /// <summary>Deep scan of a Mac drive looks only in its free space.</summary>
        private static void HfsDeepScan()
        {
            var path = Path.Combine(_temp, "mac-deep.img");
            HfsPlusSample.Write(path);
            using (var device = new ImageDevice(path))
            using (var inner = (HfsPlusVolume)Volumes.Open(device, false))
            using (var deep = new DeepVolume(device, inner, false))
            {
                Check(deep.FormatName.Contains("Mac OS Extended"), "searches the free space of a Mac drive: " + deep.FormatName);
                var free = inner.FreeRanges().Sum(r => r.Length);
                Equal(free, deep.Free.Bytes, "only the free space is searched");
                Check(free < device.Length && !inner.FreeRanges().Any(r => r.Start <= 2 * 4096), "the drive's own parts are left out");
            }
        }

        /// <summary>A Mac partition in a disk (GPT), a real disk with other partitions, and APFS.</summary>
        private static void MacPartitions()
        {
            // The sample drive as the second partition of a GPT disk, named the way a Mac names it.
            var volume = File.ReadAllBytes(Path.Combine(_temp, "mac.img"));
            const int first = 40;
            var disk = new byte[(first + volume.Length / 512 + 34) * 512L];
            disk[450] = 0xEE;
            disk[454] = 1;
            BitConverter.GetBytes((uint)(disk.Length / 512 - 1)).CopyTo(disk, 458);
            disk[510] = 0x55;
            disk[511] = 0xAA;
            Encoding.ASCII.GetBytes("EFI PART").CopyTo(disk, 512);
            BitConverter.GetBytes(2L).CopyTo(disk, 512 + 72);
            BitConverter.GetBytes(128).CopyTo(disk, 512 + 80);
            BitConverter.GetBytes(128).CopyTo(disk, 512 + 84);
            var entry = 1024;
            new Guid("48465300-0000-11AA-AA11-00306543ECAC").ToByteArray().CopyTo(disk, entry);
            Guid.NewGuid().ToByteArray().CopyTo(disk, entry + 16);
            BitConverter.GetBytes((long)first).CopyTo(disk, entry + 32);
            BitConverter.GetBytes((long)first + volume.Length / 512 - 1).CopyTo(disk, entry + 40);
            Encoding.Unicode.GetBytes("Mac Stick").CopyTo(disk, entry + 56);
            volume.CopyTo(disk, first * 512);
            var diskPath = Path.Combine(_temp, "mac-disk.img");
            File.WriteAllBytes(diskPath, disk);
            using (var image = DriveImages.OpenFile(diskPath))
            {
                var parts = DriveImages.Partitions(image);
                Equal(1, parts.Count, "one partition");
                Equal("Mac OS Extended", parts[0].Format, "a Mac partition");
                Equal("Mac Stick", parts[0].Label, "with the name the Mac gave it");
                Check(parts[0].Title.Contains("Mac OS Extended") && parts[0].Title.Contains("Mac Stick"), "shown with both: " + parts[0].Title);
                using (var v = Volumes.Open(new OffsetDevice(image, parts[0].Offset, parts[0].Length, "mac", false)))
                    Check(QuickScan.RunToEnd(v).Any(f => f.RelativePath == @"Trip\map.png"), "its deleted files are found");
            }

            // A real disk with a GPT table and two partitions in a format KUDURESCUE doesn't read.
            using (var image = DriveImages.OpenFile(Samples.Gpt))
            {
                var parts = DriveImages.Partitions(image);
                Equal(2, parts.Count, "two partitions in the real disk");
                Check(parts.All(p => p.Format == "Unknown" && p.Label == "Linux filesystem"), "named as the disk names them: " + string.Join(", ", parts.Select(p => p.Title)));
                Equal(2048L * 512, parts[0].Offset, "where the first starts");
            }

            // APFS, made on a Mac: recognised, and left to Deep scan.
            using (var image = DriveImages.OpenFile(Samples.Apfs))
            {
                var parts = DriveImages.Partitions(image);
                Check(parts.Count == 1 && parts[0].Format == DriveImages.Apfs, "APFS recognised: " + string.Join(", ", parts.Select(p => p.Title)));
                try
                {
                    Volumes.Open(image, false);
                    throw new Exception("APFS should be refused by Quick scan");
                }
                catch (InvalidDataException ex)
                {
                    Check(ex.Message.Contains("Deep scan"), "the message says Deep scan can look: " + ex.Message);
                }
                using (var deep = new DeepVolume(image, null, false))
                    Equal(image.Length, deep.Free.Bytes, "Deep scan looks through the whole APFS drive");
            }
        }
    }
}
