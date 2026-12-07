// The commands for scripts: looking for deleted files in an image, recovering them, saved scans and mistakes.
using System;
using System.IO;
using System.Linq;
using Kudurescue.Core;

namespace Kudurescue.Tests
{
    internal static partial class Program
    {
        /// <summary>Runs a command as a script would: its exit code and what it wrote.</summary>
        private static (int Code, string Output) Script(params string[] args)
        {
            var output = new StringWriter();
            ScriptOutput.Capture = output;
            try
            {
                return (Commands.Run(args), output.ToString().Replace("\r\n", "\n"));
            }
            finally
            {
                ScriptOutput.Capture = null;
            }
        }

        private static void ScriptCommands()
        {
            var dir = Path.Combine(_temp, "script");
            Directory.CreateDirectory(dir);
            var image = Image();

            // --find
            var find = Script("--find", image);
            Equal(ScriptExit.Done, find.Code, "found: 0 (" + find.Output + ")");
            Check(find.Output.Contains("Looking for deleted files on ") && find.Output.Contains("(NTFS)"), "what's read: " + find.Output);
            Check(find.Output.Split('\n').Any(l => l.StartsWith("Excellent ") && l.EndsWith(@"Photos\IMG_0001.JPG")), "a photo, likely to come back: " + find.Output);
            Check(find.Output.Split('\n').Any(l => l.StartsWith("Overwritten ") && l.EndsWith("overwritten.bin")), "an overwritten file");
            Check(find.Output.Split('\n').Any(l => l.Contains("% there") && l.EndsWith("partial.doc")), "a partly whole file");
            Check(find.Output.Contains("Found ") && find.Output.Contains("can come back whole, 1 in part."), "the count: " + find.Output);

            var photos = Script("--find", image, "--kind", "photos", "--name", "*.jpg");
            Check(photos.Code == 0 && photos.Output.Contains("Found 1 deleted file ") && photos.Output.Contains("IMG_0001.JPG"), "a kind and a pattern: " + photos.Output);
            Check(Script("--find", image, "--name", "REPORT").Output.Contains(@"Old\report.pdf"), "a part of a name, any case");
            var none = Script("--find", image, "--name", "holiday;*.xyz");
            Check(none.Code == ScriptExit.Found && none.Output.Contains("None of the deleted files found fit what was asked."), "nothing fits: 1");

            var csv = Path.Combine(dir, "found.csv");
            var saved = Path.Combine(dir, "scan" + SavedScan.Extension);
            Equal(ScriptExit.Done, Script("--find", image, "--csv", csv, "--save", saved).Code, "a list and a saved scan");
            var lines = File.ReadAllLines(csv);
            Check(lines[0].StartsWith("Path,Size,Chance") && lines.Any(l => l.StartsWith(@"Photos\IMG_0001.JPG,10000,Excellent,100,photos,")), "the CSV: " + string.Join(" | ", lines.Take(4)));
            Check(SavedScan.Load(saved).Files.Count == Scan().Count && SavedScan.Load(saved).ImagePath == Path.GetFullPath(image), "the saved scan");
            var fromSaved = Script("--find", saved, "--kind", "documents");
            Check(fromSaved.Code == 0 && fromSaved.Output.Contains("From the saved scan") && fromSaved.Output.Contains("report.pdf") && !fromSaved.Output.Contains("IMG_0001"), "a saved scan's files: " + fromSaved.Output);

            // --recover
            var dest = Path.Combine(dir, "back");
            var recover = Script("--recover", image, "--to", dest);
            Equal(ScriptExit.Done, recover.Code, "recovered: 0 (" + recover.Output + ")");
            Check(File.ReadAllBytes(Path.Combine(dest, "Photos", "IMG_0001.JPG")).SequenceEqual(PhotoData), "the photo, byte for byte");
            Check(File.ReadAllBytes(Path.Combine(dest, "Old", "report.pdf")).SequenceEqual(ReportData), "in its folder");
            Check(!Directory.GetFiles(dest, "*PARTIAL*", SearchOption.AllDirectories).Any() && !File.Exists(Path.Combine(dest, "overwritten.bin")), "no partly whole or overwritten files");
            Check(recover.Output.Contains("1 file is only partly there and left out; --partial recovers them too.") && recover.Output.Contains("can't come back."), "what was left out: " + recover.Output);

            var flat = Path.Combine(dir, "flat");
            var some = Script("--recover", image, "--to", flat, "--partial", "--no-folders", "--name", "partial.doc;IMG_*");
            Equal(ScriptExit.Done, some.Code, "partly whole too: 0 (" + some.Output + ")");
            Check(File.Exists(Path.Combine(flat, "IMG_0001.JPG")) && File.Exists(Path.Combine(flat, "partial (PARTIAL).doc")), "in one folder, marked: " + string.Join(", ", Directory.GetFiles(flat).Select(Path.GetFileName)));
            Check(some.Output.Contains("Recovered 2 files") && some.Output.Contains("1 of them only in part"), "the summary: " + some.Output);
            Equal(ScriptExit.Done, Script("--recover", image, "--to", flat, "--name", "IMG_*", "--no-folders").Code, "again");
            Check(File.Exists(Path.Combine(flat, "IMG_0001 (2).JPG")), "never over a file there");
            Equal(ScriptExit.Found, Script("--recover", image, "--to", flat, "--name", "overwritten.bin").Code, "nothing can come back: 1");

            var fromScan = Path.Combine(dir, "from-scan");
            Equal(ScriptExit.Done, Script("--recover", saved, "--to", fromScan, "--name", "report.pdf").Code, "from a saved scan");
            Check(File.ReadAllBytes(Path.Combine(fromScan, "Old", "report.pdf")).SequenceEqual(ReportData), "the file from a saved scan");
            var changed = Path.Combine(dir, "changed.img");
            File.Copy(image, changed);
            var otherScan = Path.Combine(dir, "other" + SavedScan.Extension);
            var s = SavedScan.Load(saved);
            s.ImagePath = changed;
            s.Save(otherScan);
            using (var f = new FileStream(changed, FileMode.Open)) { f.Position = 0x30; f.WriteByte(0x77); } // the drive changed
            var refused = Script("--recover", otherScan, "--to", Path.Combine(dir, "never"));
            Check(refused.Code == ScriptExit.Failed && refused.Output.Contains("looks different") && !Directory.Exists(Path.Combine(dir, "never")), "a changed drive is refused: " + refused.Output);

            // An image with several partitions.
            var gpt = Path.Combine(_temp, "gpt.img");
            if (!File.Exists(gpt)) ImagePartitions();
            var which = Script("--find", gpt);
            Check(which.Code == ScriptExit.WrongUse && which.Output.Contains("holds 2 partitions") && which.Output.Contains("1: NTFS") && which.Output.Contains("2: FAT32"), "which partition: " + which.Output);
            Check(Script("--find", gpt, "--partition", "1").Output.Contains("IMG_0001.JPG"), "the first partition");
            Check(Script("--find", gpt, "--partition", "2").Output.Contains("(FAT32)"), "the second");
            Equal(ScriptExit.WrongUse, Script("--find", gpt, "--partition", "3").Code, "a partition that isn't there");

            // Mistakes.
            Equal(ScriptExit.WrongUse, Script("--find").Code, "nothing to read");
            Equal(ScriptExit.WrongUse, Script("--find", Path.Combine(dir, "none.img")).Code, "an image that isn't there");
            Equal(ScriptExit.WrongUse, Script("--find", image, "--kind", "pictures").Code, "a kind it doesn't know");
            Equal(ScriptExit.WrongUse, Script("--find", image, "--save", Path.Combine(dir, "x.txt")).Code, "a saved scan's ending");
            Equal(ScriptExit.WrongUse, Script("--find", saved, "--deep").Code, "--deep on a saved scan");
            Equal(ScriptExit.WrongUse, Script("--find", "D:", "--partition", "2").Code, "--partition on a drive");
            Equal(ScriptExit.WrongUse, Script("--recover", image).Code, "no --to");
            Equal(ScriptExit.WrongUse, Script("--recover", image, "--to", csv).Code, "--to a file");
            Equal(ScriptExit.WrongUse, Script("--recover", image, "--to", dest, "--csv", csv).Code, "--csv is --find's");
            var junk = Path.Combine(dir, "junk.img");
            File.WriteAllBytes(junk, new byte[1 << 20]);
            var unknown = Script("--find", junk, "--partition", "1");
            Check(unknown.Code != ScriptExit.Done, "an empty image: " + unknown.Output);

            var help = Script("--help");
            Check(help.Code == 0 && help.Output.Contains("kudurescue --recover <drive, image or saved scan>") && help.Output.Contains("Exit codes:"), "help");
            Check(Commands.IsScript(new[] { "--find", "D:" }) && Commands.IsScript(new[] { "--drives" }) && !Commands.IsScript(new[] { "--scan", "D:", "--deep" }) &&
                  !Commands.IsScript(new[] { "--open", "a.kudurescue" }) && !Commands.IsScript(new[] { "--self-test" }), "script command lines");
        }
    }
}
