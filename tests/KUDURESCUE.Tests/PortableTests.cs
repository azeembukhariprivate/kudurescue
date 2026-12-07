// Portable mode (kudu-common's Core/Portable.cs): settings kept in the Data folder's settings.txt, read back after
// another copy changed them, and a new portable copy bringing the files from this PC, leaving out what can be made again.
using System;
using System.IO;
using System.Linq;
using Kudurescue.Core;

namespace Kudurescue.Tests
{
    public static class PortableTests
    {
        private static void Check(bool condition, string what)
        {
            if (!condition) throw new Exception(what);
        }

        /// <summary>Runs the checks; throws when one fails.</summary>
        public static void Run()
        {
            var dir = Path.Combine(Path.GetTempPath(), "kudu-portable-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var data = Path.Combine(dir, "Data");
            Directory.CreateDirectory(dir);
            try
            {
                Portable.UseForTests(data);
                Check(Portable.IsOn && Portable.Folder == data && Portable.Place("a", "b") == Path.Combine(data, "a", "b"), "the data folder");
                var key = @"Software\" + AppInfo.Name;
                Check(SettingsStore.Get(key, "Theme") == null, "nothing kept yet");
                SettingsStore.Set(key, "Theme", "Dark");
                SettingsStore.Set(key, "Odd", "tab\there, new\nline, back\\slash \\t");
                SettingsStore.Set(key + @"\Sub", "Theme", "Light");
                Check(SettingsStore.Get(key, "theme") == "Dark", "read back, any case");
                Check(SettingsStore.Get(key, "Odd") == "tab\there, new\nline, back\\slash \\t", "tabs, line breaks and backslashes kept: " + SettingsStore.Get(key, "Odd"));
                Check(SettingsStore.Get(key + @"\Sub", "Theme") == "Light", "a key inside the app's key");
                var lines = File.ReadAllLines(Portable.SettingsFile);
                Check(lines.Length == 3 && lines.Contains(key + "\tTheme\tDark"), "one line each: " + string.Join(" | ", lines));

                // Another copy of the app (the tray part, say) changes the file: read again.
                File.WriteAllText(Portable.SettingsFile, key + "\tTheme\tLight\n");
                File.SetLastWriteTimeUtc(Portable.SettingsFile, DateTime.UtcNow.AddMinutes(1));
                Check(SettingsStore.Get(key, "Theme") == "Light" && SettingsStore.Get(key, "Odd") == null, "changes made elsewhere are seen");
                SettingsStore.Set(key + @"\Sub", "A", "1");
                SettingsStore.DeleteKey(key + @"\Sub");
                Check(SettingsStore.Get(key + @"\Sub", "A") == null && SettingsStore.Get(key, "Theme") == "Light", "a key removed, the rest kept");

                // A new portable copy brings this PC's files along, without what can be made again, and replaces nothing.
                var usual = Path.Combine(dir, "usual");
                Directory.CreateDirectory(Path.Combine(usual, "Inside"));
                File.WriteAllText(Path.Combine(usual, "kept.txt"), "kept");
                File.WriteAllText(Path.Combine(usual, "Inside", "deeper.txt"), "deeper");
                foreach (var name in AppInfo.PortableLeaveOut)
                {
                    Directory.CreateDirectory(Path.Combine(usual, "Inside"));
                    File.WriteAllText(Path.Combine(usual, "Inside", name), "made again");
                }
                var fresh = Path.Combine(dir, "Fresh");
                Directory.CreateDirectory(fresh);
                File.WriteAllText(Path.Combine(fresh, "kept.txt"), "already there");
                Portable.CopyFolder(usual, fresh);
                Check(File.ReadAllText(Path.Combine(fresh, "kept.txt")) == "already there", "nothing replaced");
                Check(File.ReadAllText(Path.Combine(fresh, "Inside", "deeper.txt")) == "deeper", "folders inside brought along");
                Check(AppInfo.PortableLeaveOut.All(n => !File.Exists(Path.Combine(fresh, "Inside", n)) && !Directory.Exists(Path.Combine(fresh, "Inside", n))),
                    "left out: " + string.Join(", ", AppInfo.PortableLeaveOut));
                Portable.CopyFolder(Path.Combine(dir, "not there"), Path.Combine(dir, "Fresh2"));
                Check(!Directory.Exists(Path.Combine(dir, "Fresh2")), "nothing to bring: nothing made");
            }
            finally
            {
                Portable.UseForTests(null);
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }
    }
}
