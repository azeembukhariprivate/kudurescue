// KUDURESCUE's commands for scripts (no window): list the drives, look for deleted files on a drive or in an image, and
// recover them to another drive. Nothing is ever written to the drive being read.
// What this writes stays in English. lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Kudurescue.Core
{
    public static class Commands
    {
        /// <summary>What --help shows.</summary>
        public const string HelpText =
@"Commands for scripts (they open no window). Reading a drive directly needs a console opened as administrator;
drive images don't. Nothing is ever written to the drive being read.

  kudurescue --drives
      The drives, with their format, size and free space, and the disks they're on.

  kudurescue --find <drive or image> [--deep] [--kind <kinds>] [--name <name>] [--partition <n>]
                    [--csv <file>] [--save <file.kudurescue>]
      Looks for deleted files and lists them: how likely each is to come back, its size, when it was deleted and the
      folder it was in. A drive is like D:; an image is a .img, .dd, .raw, .bin or .vhd file, or \\.\PhysicalDrive2 for
      a drive with no letter. A saved scan (.kudurescue) lists what it found, without reading the drive again.
      --deep             also look through the free space for files by what's inside them (slow; finds files whose
                         names are gone, and drives whose format can't be read)
      --kind             only these kinds, with commas between: photos, videos, documents, music, archives, email,
                         design, data, programs, other
      --name             only names with this in them, or that fit a pattern like *.jpg (several with ;)
      --partition <n>    which partition, when an image or disk holds several (they're listed when it's needed)
      --csv <file>       save the list as a CSV file
      --save <file>      save the scan, to open in KUDURESCUE later
      Exit code 0 when files were found, 1 when none were.

  kudurescue --recover <drive, image or saved scan> --to <folder> [--partial] [--no-folders]
                       [--deep] [--kind <kinds>] [--name <name>] [--partition <n>]
      Looks for deleted files as --find does (or takes a saved scan's) and saves the ones that can come back into the
      folder, which must be on another drive. A file already there is never replaced: a new name is used.
      --partial          also files that are only partly there (their names say PARTIAL; photos and Office files
                         get a repaired copy too)
      --no-folders       everything in the one folder, not in the folders they were in
      Exit code 0 when every file was recovered, 1 when none matched or some couldn't be.

  kudurescue --help | --version";

        /// <summary>Makes a repaired photo look its best (set by Program.Main: Windows' own reader; null in the tests).</summary>
        public static Func<string, byte[], byte[]> Polish { get; set; }

        /// <summary>True when the command line asks for a script command rather than a window.</summary>
        public static bool IsScript(string[] args)
        {
            var first = args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal))?.ToLowerInvariant();
            return first == "--drives" || first == "--find" || first == "--recover" || first == "--help" || first == "--version" ||
                   args.Any(a => a == "-h" || a == "/?");
        }

        /// <summary>Runs a script command and returns its exit code.</summary>
        public static int Run(string[] args) => ScriptOutput.Run(() =>
        {
            if (args.Any(a => a == "-h" || a == "/?")) return ScriptOutput.Help(HelpText);
            var cmd = ScriptArgs.Parse(args, "deep", "partial", "no-folders");
            switch (cmd.Command)
            {
                case "help": return ScriptOutput.Help(HelpText);
                case "version":
                    ScriptOutput.Line($"{AppInfo.Name} {AppInfo.VersionText}");
                    return ScriptExit.Done;
                case "drives": return ListDrives(cmd);
                case "find": return Find(cmd);
                case "recover": return Recover(cmd);
                default: throw new ScriptUsageException($"Unknown command --{cmd.Command}.");
            }
        });

        // ================================================================== --drives

        private static int ListDrives(ScriptArgs cmd)
        {
            if (cmd.Plain.Count > 0) throw new ScriptUsageException("--drives takes nothing after it.");
            cmd.NothingElse();
            foreach (var d in Drives.List().Where(d => d.Size > 0))
                ScriptOutput.Line($"{d.Letter,-3} {d.Format,-6} {Format.Size(d.Size),9}  {Format.Size(d.Free),9} free  {KindOf(d.Kind)}" +
                                  (string.IsNullOrWhiteSpace(d.Label) ? string.Empty : "  \"" + d.Label + "\"") + (d.IsSystem ? "  (Windows is on it)" : string.Empty));
            var disks = Disks.List();
            if (disks.Count > 0)
            {
                ScriptOutput.Line();
                ScriptOutput.Line("Disks (a drive with no letter is read through its disk):");
                foreach (var k in disks)
                    ScriptOutput.Line($"{k.Path,-19} {Format.Size(k.Size),9}  {(string.IsNullOrWhiteSpace(k.Product) ? KindOf(k.Kind) : k.Product)}" +
                                      (k.Letters.Count == 0 ? "  (no letter)" : "  " + string.Join(" ", k.Letters)));
            }
            if (!Admin.IsAdmin) ScriptOutput.Line("Looking for deleted files on a drive needs a console opened as administrator.");
            return ScriptExit.Done;
        }

        /// <summary>A drive's kind in words.</summary>
        private static string KindOf(DriveKind kind)
        {
            switch (kind)
            {
                case DriveKind.InternalSsd: return "SSD";
                case DriveKind.InternalHdd: return "hard drive";
                case DriveKind.Usb: return "USB drive";
                case DriveKind.MemoryCard: return "memory card";
                case DriveKind.Virtual: return "virtual drive";
                default: return "drive";
            }
        }

        // ================================================================== what to read

        /// <summary>A drive, image or saved scan opened for a command.</summary>
        private sealed class Source : IDisposable
        {
            /// <summary>What it's called in the output.</summary>
            public string Title;
            /// <summary>The drive read ("D:"), when it's a drive: nothing may be written to it.</summary>
            public string Drive;
            /// <summary>The disk read, when it's a whole disk: nothing may be written to any drive on it.</summary>
            public int Disk = -1;
            public string ImagePath;
            public long PartOffset, PartLength;
            /// <summary>The drive read (null for a saved Recycle Bin scan, and when only listing a saved scan).</summary>
            public IVolume Volume;
            /// <summary>The files a saved scan found.</summary>
            public List<FoundFile> Saved;

            public void Dispose() => Volume?.Dispose();
        }

        /// <summary>True for "D:" or "D:\".</summary>
        private static bool IsDriveLetter(string text) => Regex.IsMatch(text, @"^[A-Za-z]:\\?$");

        /// <summary>Opens what the command names. A saved scan only opens its drive when <paramref name="toRecover"/>.</summary>
        private static Source Open(string what, bool deep, int partition, bool toRecover)
        {
            if (what.EndsWith(SavedScan.Extension, StringComparison.OrdinalIgnoreCase)) return OpenSaved(what, deep, partition, toRecover);
            if (IsDriveLetter(what))
            {
                if (partition > 0) throw new ScriptUsageException("--partition is only for images and disks.");
                var letter = char.ToUpperInvariant(what[0]) + ":";
                NeedAdmin(letter);
                var device = VolumeDevice.Open(letter);
                return new Source { Title = letter, Drive = letter, Volume = OpenVolume(device, deep) };
            }
            var disk = Disks.NumberOf(what);
            if (disk >= 0) NeedAdmin("a disk");
            else
            {
                if (!File.Exists(what)) throw new ScriptUsageException($"\"{what}\" isn't a drive (like D:) or an image file that can be found.");
                what = Path.GetFullPath(what);
            }
            var image = DriveImages.OpenFile(what);
            try
            {
                var name = disk >= 0 ? "Disk " + disk : Path.GetFileName(what);
                var parts = DriveImages.Partitions(image);
                ImagePart part;
                if (parts.Count == 0) part = new ImagePart { Index = 1, Offset = 0, Length = image.Length, Format = "Unknown" };
                else if (partition > 0)
                    part = parts.FirstOrDefault(p => p.Index == partition) ??
                           throw new ScriptUsageException($"{name} has no partition {partition}.{Environment.NewLine}{PartsList(parts)}");
                else if (parts.Count == 1) part = parts[0];
                else throw new ScriptUsageException($"{name} holds {parts.Count} partitions: say which with --partition.{Environment.NewLine}{PartsList(parts)}");
                if (part.Format == "BitLocker") throw new InvalidOperationException("That partition is locked with BitLocker, so it can't be read here.");

                var whole = part.Offset == 0 && part.Length >= image.Length;
                IBlockDevice device = whole ? image : new OffsetDevice(image, part.Offset, part.Length, $"{name} (partition {part.Index})", true);
                var source = new Source
                {
                    Title = name + (parts.Count > 1 ? $", partition {part.Index}" : string.Empty),
                    Disk = disk,
                    ImagePath = what,
                    PartOffset = part.Offset,
                    PartLength = whole ? 0 : part.Length
                };
                image = null; // the device owns it now
                source.Volume = OpenVolume(device, deep || part.Format == "Unknown" || part.Format == DriveImages.Apfs);
                return source;
            }
            finally
            {
                image?.Dispose();
            }
        }

        /// <summary>The partitions, one a line.</summary>
        private static string PartsList(IEnumerable<ImagePart> parts) =>
            string.Join(Environment.NewLine, parts.Select(p => $"  {p.Index}: {p.Format}, {Format.Size(p.Length)}" + (string.IsNullOrEmpty(p.Label) ? string.Empty : ", " + p.Label)));

        /// <summary>Opens a drive's format, or a deep scan of it. The device is closed when it can't be read.</summary>
        private static IVolume OpenVolume(IBlockDevice device, bool deep)
        {
            if (deep) return DeepVolume.Open(device);
            try
            {
                return Volumes.Open(device);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException(ex.Message + " --deep looks for files by what's inside them.", ex);
            }
        }

        /// <summary>Reading drives and disks directly needs administrator rights.</summary>
        private static void NeedAdmin(string what)
        {
            if (!Admin.IsAdmin)
                throw new InvalidOperationException($"Reading {what} directly needs administrator rights: open the console as administrator, then try again.");
        }

        /// <summary>A saved scan: its files, and to recover, the drive or image it was made from (checked to be the same).</summary>
        private static Source OpenSaved(string path, bool deep, int partition, bool toRecover)
        {
            if (deep) throw new ScriptUsageException("--deep is for drives and images; a saved scan already holds what it found.");
            if (partition > 0) throw new ScriptUsageException("--partition is for images and disks; a saved scan knows its partition.");
            if (!File.Exists(path)) throw new ScriptUsageException($"\"{path}\" can't be found.");
            var saved = SavedScan.Load(path);
            var source = new Source
            {
                Title = string.IsNullOrEmpty(saved.Title) ? Path.GetFileName(path) : saved.Title,
                Drive = string.IsNullOrEmpty(saved.ImagePath) ? saved.Drive : null,
                Disk = Disks.NumberOf(saved.ImagePath),
                ImagePath = saved.ImagePath,
                PartOffset = saved.PartOffset,
                PartLength = saved.PartLength,
                Saved = saved.Files ?? new List<FoundFile>()
            };
            if (!toRecover || saved.Kind == "RecycleBin") return source;
            if (saved.Kind == "Snapshot") throw new InvalidOperationException("Files from Previous Versions are recovered in KUDURESCUE's window.");

            IBlockDevice device;
            if (!string.IsNullOrEmpty(saved.ImagePath))
            {
                if (source.Disk >= 0) NeedAdmin("a disk");
                var image = DriveImages.OpenFile(saved.ImagePath);
                device = saved.PartLength > 0 ? new OffsetDevice(image, saved.PartOffset, saved.PartLength, image is VolumeDevice ? image.Name : Path.GetFileName(saved.ImagePath), true) : image;
            }
            else
            {
                if (string.IsNullOrEmpty(saved.Drive)) throw new InvalidDataException("This saved scan doesn't say which drive it was made from.");
                NeedAdmin(saved.Drive);
                device = VolumeDevice.Open(saved.Drive);
            }
            if (saved.Fingerprint != null && SavedScan.FingerprintOf(device) != saved.Fingerprint)
            {
                device.Dispose();
                throw new InvalidOperationException("The drive looks different from when the scan was saved (it may have been formatted, or it's another drive), " +
                                                    "so the files could come back wrong. Scan it again.");
            }
            source.Volume = saved.Kind == "Deep" ? DeepVolume.Open(device) : Volumes.Open(device);
            return source;
        }

        // ================================================================== which files

        /// <summary>The --kind and --name choices.</summary>
        private sealed class Filter
        {
            public HashSet<FileKind> Kinds;
            public List<Regex> Names;

            public bool Takes(FoundFile f) =>
                !f.IsFolder && (Kinds == null || Kinds.Contains(f.Kind)) && (Names == null || Names.Any(n => n.IsMatch(f.Name ?? string.Empty)));
        }

        /// <summary>Reads --kind and --name.</summary>
        private static Filter ReadFilter(ScriptArgs cmd)
        {
            var filter = new Filter();
            var kinds = cmd.Value("kind");
            if (kinds != null)
            {
                filter.Kinds = new HashSet<FileKind>();
                foreach (var k in kinds.Split(',').Select(k => k.Trim()).Where(k => k.Length > 0))
                {
                    if (!Enum.TryParse<FileKind>(k, true, out var kind) || int.TryParse(k, out _))
                        throw new ScriptUsageException($"--kind doesn't know \"{k}\". The kinds are: photos, videos, documents, music, archives, email, design, data, programs, other.");
                    filter.Kinds.Add(kind);
                }
                if (filter.Kinds.Count == 0) throw new ScriptUsageException("--kind needs one or more kinds, like photos,documents.");
            }
            var names = cmd.Value("name");
            if (names != null)
            {
                filter.Names = names.Split(';').Select(n => n.Trim()).Where(n => n.Length > 0).Select(NamePattern).ToList();
                if (filter.Names.Count == 0) throw new ScriptUsageException("--name needs a name or a pattern like *.jpg.");
            }
            return filter;
        }

        /// <summary>A part of a name ("holiday"), or a pattern with * and ? ("IMG_*.jpg") that the whole name must fit.</summary>
        public static Regex NamePattern(string text)
        {
            if (text.IndexOfAny(new[] { '*', '?' }) < 0) return new Regex(Regex.Escape(text), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return new Regex("^" + Regex.Escape(text).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // ================================================================== looking

        /// <summary>Scans a drive or image to the end, showing how far it is.</summary>
        private static QuickScan Scan(Source source)
        {
            ScriptOutput.Line($"Looking for deleted files on {source.Title} ({source.Volume.FormatName})...");
            var scan = new QuickScan(source.Volume, source.Drive ?? source.Title);
            var run = Task.Run(() => scan.Run());
            var last = -1;
            while (!run.Wait(1000))
            {
                var percent = (int)(scan.Fraction * 100);
                if (percent == last) continue;
                last = percent;
                ScriptOutput.Progress($"\r  {percent}%, {scan.Files.Count} found   ");
            }
            run.GetAwaiter().GetResult();
            ScriptOutput.Progress("\r" + new string(' ', 40) + "\r");
            if (scan.State == ScanState.Failed) throw new IOException(scan.Error);
            if (scan.Unreadable > 0) ScriptOutput.Line(Plural(scan.Unreadable, "place on the drive", "places on the drive") + " couldn't be read.");
            return scan;
        }

        /// <summary>The files found, from a saved scan or a new scan.</summary>
        private static List<FoundFile> FilesOf(Source source, out QuickScan scan)
        {
            scan = null;
            if (source.Saved != null)
            {
                ScriptOutput.Line($"From the saved scan \"{source.Title}\".");
                return source.Saved;
            }
            scan = Scan(source);
            return scan.Files;
        }

        /// <summary>How likely a file is to come back, in a word or two.</summary>
        public static string ChanceText(FoundFile f)
        {
            switch (f.Chance)
            {
                case Chance.Excellent: return "Excellent";
                case Chance.Unsure: return "Unsure";
                case Chance.Partial: return f.GoodPercent + "% there";
                case Chance.Overwritten: return "Overwritten";
                default: return "Lost";
            }
        }

        /// <summary>A date, or nothing when it isn't known.</summary>
        private static string Day(DateTime d) => d > new DateTime(1980, 1, 2) ? d.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;

        /// <summary>Where a found file was ("Photos\IMG_0001.JPG"; "(Recycle Bin)" or "(found by its contents)" before it when so).</summary>
        private static string Where(FoundFile f) =>
            (f.Source == FoundSource.RecycleBin ? "(Recycle Bin) " : f.Source == FoundSource.Carved ? "(found by its contents) " : string.Empty) + f.RelativePath;

        // ================================================================== --find

        private static int Find(ScriptArgs cmd)
        {
            var what = cmd.Expect(1, "one drive, image or saved scan")[0];
            var deep = cmd.Has("deep");
            var partition = cmd.Number("partition", 0, 1, 128);
            var filter = ReadFilter(cmd);
            var csv = Full(cmd.Value("csv"));
            var save = Full(cmd.Value("save"));
            cmd.NothingElse();
            if (save != null && !save.EndsWith(SavedScan.Extension, StringComparison.OrdinalIgnoreCase))
                throw new ScriptUsageException($"--save needs a file name ending in {SavedScan.Extension}.");
            if (save != null && what.EndsWith(SavedScan.Extension, StringComparison.OrdinalIgnoreCase))
                throw new ScriptUsageException("--save is for drives and images; this is a saved scan already.");

            var named = Named(what);
            NotOnTheDrive(named, csv, "--csv");
            NotOnTheDrive(named, save, "--save");
            using (var source = Open(what, deep, partition, false))
            {
                NotOnTheDrive(source, csv, "--csv"); // a saved scan's drive
                var all = FilesOf(source, out var scan);
                var files = all.Where(filter.Takes).OrderBy(f => f.Folder, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var f in files)
                    ScriptOutput.Line($"{ChanceText(f),-11} {Format.Size(f.Size),9}  {Day(f.Deleted),-10}  {Where(f)}");

                var whole = files.Count(f => f.Chance == Chance.Excellent || f.Chance == Chance.Unsure);
                var part = files.Count(f => f.Chance == Chance.Partial);
                ScriptOutput.Line(files.Count == 0
                    ? (all.Any(f => !f.IsFolder) ? "None of the deleted files found fit what was asked." : "No deleted files were found.")
                    : $"Found {Plural(files.Count, "deleted file")} ({Format.Size(files.Sum(f => f.Size))}): {whole} can come back whole" +
                      (part > 0 ? $", {part} in part" : string.Empty) + ".");
                if (files.Count > 0 && source.Saved == null && !(source.Volume is DeepVolume))
                    ScriptOutput.Line("--deep also looks through the free space, for files whose names are gone.");

                if (csv != null)
                {
                    WriteCsv(csv, files);
                    ScriptOutput.Line("The list is in " + csv);
                }
                if (save != null)
                {
                    var deepVolume = source.Volume as DeepVolume;
                    new SavedScan
                    {
                        Kind = deepVolume != null ? "Deep" : "Quick",
                        Title = (deepVolume != null ? "Deep scan of " : "Quick scan of ") + source.Title,
                        Drive = source.Drive,
                        ImagePath = source.ImagePath,
                        PartOffset = source.PartOffset,
                        PartLength = source.PartLength,
                        Fingerprint = SavedScan.FingerprintOf(source.Volume.Device),
                        Finished = scan.State == ScanState.Finished,
                        ResumeAt = deepVolume?.Position ?? 0,
                        Files = all
                    }.Save(save);
                    ScriptOutput.Line("The scan is saved in " + save);
                }
                return files.Count > 0 ? ScriptExit.Done : ScriptExit.Found;
            }
        }

        /// <summary>A full path, or null.</summary>
        private static string Full(string path)
        {
            if (path == null) return null;
            try { return Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException) { throw new ScriptUsageException($"\"{path}\" isn't a valid file or folder name."); }
        }

        /// <summary>Refuses a place on the drive (or disk) being read: writing there could overwrite the deleted files.</summary>
        private static void NotOnTheDrive(Source source, string path, string option)
        {
            if (path == null) return;
            var folder = Path.GetDirectoryName(path) ?? path;
            if (source.Disk >= 0 && Disks.IsOnDisk(folder, source.Disk))
                throw new ScriptUsageException($"{option}: that's on the disk being read, and writing there could overwrite the files you want back. Choose another drive.");
            if (source.Drive != null && Drives.IsOnDrive(folder, source.Drive))
                throw new ScriptUsageException($"{option}: that's on {source.Drive}, the drive being read, and writing there could overwrite the files you want back. Choose another drive.");
        }

        /// <summary>The drive or disk a command line names (a saved scan's are known once it's read).</summary>
        private static Source Named(string what) =>
            new Source { Drive = IsDriveLetter(what) ? char.ToUpperInvariant(what[0]) + ":" : null, Disk = Disks.NumberOf(what) };

        /// <summary>The list as a CSV file (opens in Excel, UTF-8 with its mark).</summary>
        private static void WriteCsv(string path, IEnumerable<FoundFile> files)
        {
            var sb = new StringBuilder();
            sb.Append("Path,Size,Chance,Percent there,Kind,Modified,Deleted,Found in,Note\r\n");
            foreach (var f in files)
                sb.Append(string.Join(",", Csv(f.RelativePath), f.Size.ToString(CultureInfo.InvariantCulture), Csv(ChanceText(f)),
                    f.GoodPercent.ToString(CultureInfo.InvariantCulture), f.Kind.ToString().ToLowerInvariant(), Day(f.Modified), Day(f.Deleted),
                    f.Source == FoundSource.RecycleBin ? "Recycle Bin" : f.Source == FoundSource.Carved ? "Contents" : f.Source == FoundSource.Snapshot ? "Previous Versions" : "Index",
                    Csv(f.Note))).Append("\r\n");
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        /// <summary>A CSV value, quoted when it needs to be.</summary>
        private static string Csv(string s)
        {
            s = s ?? string.Empty;
            return s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        // ================================================================== --recover

        private static int Recover(ScriptArgs cmd)
        {
            var what = cmd.Expect(1, "one drive, image or saved scan")[0];
            var to = Full(cmd.Value("to")) ?? throw new ScriptUsageException("--recover needs --to <folder>, on another drive.");
            var deep = cmd.Has("deep");
            var partition = cmd.Number("partition", 0, 1, 128);
            var partial = cmd.Has("partial");
            var keepFolders = !cmd.Has("no-folders");
            var filter = ReadFilter(cmd);
            cmd.NothingElse();
            if (File.Exists(to)) throw new ScriptUsageException("--to needs a folder; that's a file.");

            NotOnTheDrive(Named(what), Path.Combine(to, "x"), "--to"); // before the drive is even opened
            using (var source = Open(what, deep, partition, true))
            {
                NotOnTheDrive(source, Path.Combine(to, "x"), "--to");
                var matched = FilesOf(source, out _).Where(filter.Takes).ToList();
                var files = matched.Where(f => f.Chance == Chance.Excellent || f.Chance == Chance.Unsure || (partial && f.Chance == Chance.Partial)).ToList();
                var leftPartial = partial ? 0 : matched.Count(f => f.Chance == Chance.Partial);
                var gone = matched.Count(f => !f.CanRecover);
                if (files.Count == 0)
                {
                    ScriptOutput.Line(matched.Count == 0 ? "No deleted files were found that fit what was asked." : "None of the files found can come back" +
                        (leftPartial > 0 ? $" whole; {Plural(leftPartial, "file")} could in part, with --partial." : "."));
                    return ScriptExit.Found;
                }

                var bytes = files.Sum(f => f.Size);
                var free = Drives.FreeSpace(to);
                if (free >= 0 && free < bytes)
                    throw new InvalidOperationException($"Not enough space: {Format.Size(bytes)} is needed, but there's {Format.Size(free)} free there.");

                ScriptOutput.Line($"Recovering {Plural(files.Count, "file")} ({Format.Size(bytes)}) to {to}...");
                var total = Math.Max(1, bytes);
                var last = -1L;
                var result = Recovery.Run(source.Volume, files, new RecoverOptions { Destination = to, KeepFolders = keepFolders, RecoverPartial = partial, Polish = Polish },
                    (f, done) =>
                    {
                        var percent = done * 100 / total;
                        if (percent == last) return;
                        last = percent;
                        ScriptOutput.Progress($"\r  {percent}%   ");
                    });
                ScriptOutput.Progress("\r          \r");

                foreach (var p in result.Problems) ScriptOutput.Line($"  Couldn't be recovered: {p.File}: {p.Reason}");
                ScriptOutput.Line($"Recovered {Plural(result.Recovered, "file")} ({Format.Size(result.Bytes)}) to {to}." +
                                  (result.Partial > 0 ? $" {result.Partial} of them only in part (their names say PARTIAL)." : string.Empty));
                if (result.Repaired > 0) ScriptOutput.Line($"{Plural(result.Repaired, "repaired copy", "repaired copies")} made next to the partly whole files.");
                if (result.BadSectors > 0) ScriptOutput.Line($"{Plural(result.BadSectors, "damaged sector")} couldn't be read; those parts were filled with zeros. The drive may be failing.");
                if (leftPartial > 0) ScriptOutput.Line($"{Plural(leftPartial, "file is", "files are")} only partly there and left out; --partial recovers them too.");
                if (gone > 0) ScriptOutput.Line($"{Plural(gone, "file has", "files have")} been overwritten and can't come back.");
                return result.Problems.Count == 0 && result.Recovered == files.Count ? ScriptExit.Done : ScriptExit.Found;
            }
        }

        /// <summary>"1 file", "3 files".</summary>
        public static string Plural(int n, string one, string many = null) =>
            n.ToString("N0", CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many ?? one + "s");
    }
}
