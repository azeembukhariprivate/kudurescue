// Shared KUDU code: this file comes from kudu-common (https://github.com/azeembukhariprivate/kudu-common).
// Change it there and run its sync script; the build fails when this copy differs from kudu-common.
// Portable mode: a "<APP>.portable" file next to the app makes it keep its settings and everything else it saves in a
// "Data" folder beside it, instead of the registry and %LocalAppData%, so it can run from a USB stick and take its
// settings along. The portable zip comes with that file. The first time a portable copy starts on a PC that already
// has the app's settings and files, it brings them along (leaving out what can be made again, AppInfo.PortableLeaveOut).
// Things that make Windows itself do something (Explorer's menu, starting with Windows, scheduled tasks) still go into
// Windows when they're switched on. lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Kudurescue.Core
{
    public static class Portable
    {
        /// <summary>The file next to the app that turns portable mode on ("KUDUTREE.portable").</summary>
        public static string Marker => AppInfo.Name + ".portable";

        /// <summary>The folder the app runs from.</summary>
        public static string AppFolder => Path.GetDirectoryName(AppInfo.ExePath) ?? string.Empty;

        private static bool? _on;
        private static string _testFolder;

        /// <summary>True when the app keeps everything next to itself.</summary>
        public static bool IsOn
        {
            get
            {
                if (_testFolder != null) return true;
                if (_on == null)
                {
                    try { _on = AppFolder.Length > 0 && File.Exists(Path.Combine(AppFolder, Marker)); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { _on = false; }
                }
                return _on.Value;
            }
        }

        /// <summary>The usual place for the app's files: %LocalAppData%\&lt;APP&gt;.</summary>
        public static string UsualFolder
        {
            get
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(string.IsNullOrEmpty(local) ? Path.GetTempPath() : local, AppInfo.Name);
            }
        }

        /// <summary>Where the app keeps its files: "Data" next to it when portable, else %LocalAppData%\&lt;APP&gt;.</summary>
        public static string Folder => _testFolder ?? (IsOn ? Path.Combine(AppFolder, "Data") : UsualFolder);

        /// <summary>
        /// A place inside the app's folder (for example "Models"): next to the app when portable, else the usual one.
        /// </summary>
        public static string Place(params string[] parts) => Path.Combine(new[] { Folder }.Concat(parts).ToArray());

        /// <summary>The settings file used when portable.</summary>
        public static string SettingsFile => Path.Combine(Folder, "settings.txt");

        /// <summary>For the tests: portable, with this as the data folder (null: back to normal).</summary>
        public static void UseForTests(string folder)
        {
            _testFolder = folder;
            SettingsStore.Forget();
        }

        /// <summary>
        /// Call first thing when the app starts. A portable copy starting for the first time on a PC that has the app's
        /// settings and files brings them into its Data folder (the originals stay where they are); one that already has
        /// a Data folder but no settings file yet (made before settings were kept there) brings only the settings.
        /// </summary>
        public static void Start()
        {
            if (!IsOn || _testFolder != null) return;
            bool fresh;
            try
            {
                fresh = !Directory.Exists(Folder);
                if (!fresh && File.Exists(SettingsFile)) return;
                Directory.CreateDirectory(Folder);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return; // a read-only place: settings work for this run only
            }
            BringSettings(Folder, @"Software\" + AppInfo.Name);
            if (fresh) CopyFolder(UsualFolder, Folder);
        }

        /// <summary>
        /// Brings the settings in the registry key (and its sub keys) and the files in `from` into a new portable copy's
        /// folder. Files that can't be read (in use, say) are left out; links are never followed.
        /// </summary>
        public static void BringIn(string from, string to, string keyPath)
        {
            BringSettings(to, keyPath);
            CopyFolder(from, to);
        }

        /// <summary>Writes the settings in the registry key (and its sub keys) into the folder's settings file.</summary>
        public static void BringSettings(string to, string keyPath)
        {
            try
            {
                var values = new List<(string Key, string Name, string Value)>();
                void Read(RegistryKey key, string path)
                {
                    foreach (var name in key.GetValueNames())
                    {
                        var v = key.GetValue(name);
                        if (v is string || v is int || v is long) values.Add((path, name, Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)));
                    }
                    foreach (var sub in key.GetSubKeyNames())
                        using (var k = key.OpenSubKey(sub))
                            if (k != null) Read(k, path + @"\" + sub);
                }
                using (var key = Registry.CurrentUser?.OpenSubKey(keyPath))
                    if (key != null) Read(key, keyPath);
                if (values.Count > 0) SettingsStore.WriteAll(Path.Combine(to, "settings.txt"), values);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is PlatformNotSupportedException)
            {
                // No settings to bring: the usual ones are used.
            }
        }

        /// <summary>Copies a folder's files (none replaced), leaving out links and the names in AppInfo.PortableLeaveOut.</summary>
        public static void CopyFolder(string from, string to)
        {
            DirectoryInfo dir;
            try
            {
                dir = new DirectoryInfo(from);
                if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) return;
                Directory.CreateDirectory(to);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return;
            }
            IEnumerable<FileSystemInfo> items;
            try { items = dir.EnumerateFileSystemInfos().ToList(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return; }
            foreach (var item in items)
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (AppInfo.PortableLeaveOut.Any(n => string.Equals(n, item.Name, StringComparison.OrdinalIgnoreCase))) continue;
                var target = Path.Combine(to, item.Name);
                if (item is DirectoryInfo) CopyFolder(item.FullName, target);
                else
                {
                    try { if (!File.Exists(target)) File.Copy(item.FullName, target); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* in use: left out */ }
                }
            }
        }
    }

    /// <summary>
    /// The app's settings by registry key and name: HKEY_CURRENT_USER as usual, or the portable copy's settings.txt
    /// (a line each: key, name and value, separated by tabs).
    /// </summary>
    public static class SettingsStore
    {
        private static readonly object Gate = new object();
        private static Dictionary<string, string> _values;
        private static DateTime _read;
        private static string _readFrom;

        /// <summary>A setting, or null when it isn't there or can't be read.</summary>
        public static string Get(string keyPath, string name)
        {
            if (Portable.IsOn)
            {
                lock (Gate)
                {
                    Load();
                    return _values.TryGetValue(Id(keyPath, name), out var v) ? v : null;
                }
            }
            try
            {
                using (var key = Registry.CurrentUser?.OpenSubKey(keyPath))
                {
                    var v = key?.GetValue(name);
                    return v == null ? null : v as string ?? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException || ex is PlatformNotSupportedException)
            {
                return null;
            }
        }

        /// <summary>Keeps a setting (quietly does nothing when it can't be kept).</summary>
        public static void Set(string keyPath, string name, string value)
        {
            if (Portable.IsOn)
            {
                using (var shared = ForThisFile())
                lock (Gate)
                {
                    _values = null; // another copy may have changed something
                    Load();
                    _values[Id(keyPath, name)] = value ?? string.Empty;
                    Save();
                }
                return;
            }
            try
            {
                using (var key = Registry.CurrentUser?.CreateSubKey(keyPath))
                    key?.SetValue(name, value ?? string.Empty);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException || ex is PlatformNotSupportedException)
            {
                // Settings are best-effort.
            }
        }

        /// <summary>Removes a key and everything in it.</summary>
        public static void DeleteKey(string keyPath)
        {
            if (Portable.IsOn)
            {
                using (var shared = ForThisFile())
                lock (Gate)
                {
                    _values = null;
                    Load();
                    foreach (var id in _values.Keys.Where(k => k.StartsWith(keyPath + "\t", StringComparison.OrdinalIgnoreCase)
                                                             || k.StartsWith(keyPath + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
                        _values.Remove(id);
                    Save();
                }
                return;
            }
            try { Registry.CurrentUser?.DeleteSubKeyTree(keyPath, false); } // no registry outside Windows (the tests)
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException || ex is PlatformNotSupportedException) { }
        }

        /// <summary>For the tests: read the file again next time.</summary>
        internal static void Forget()
        {
            lock (Gate) _values = null;
        }

        /// <summary>Writes a whole settings file (a new portable copy's).</summary>
        internal static void WriteAll(string file, IEnumerable<(string Key, string Name, string Value)> values)
        {
            var sb = new StringBuilder();
            foreach (var v in values) sb.Append(Line(v.Key, v.Name, v.Value));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
        }

        private static string Id(string keyPath, string name) => keyPath + "\t" + name;

        /// <summary>One line of the file; tabs, line breaks and backslashes in the value are written as \t, \n, \r and \\.</summary>
        private static string Line(string keyPath, string name, string value) =>
            keyPath + "\t" + Escape(name) + "\t" + Escape(value) + "\n";

        private static string Escape(string s)
        {
            s = (s ?? string.Empty).Replace("\\", "\\\\");
            return s.Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static string Unescape(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (var i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i == s.Length - 1) { sb.Append(s[i]); continue; }
                var c = s[++i];
                sb.Append(c == 't' ? '\t' : c == 'n' ? '\n' : c == 'r' ? '\r' : c);
            }
            return sb.ToString();
        }

        /// <summary>Reads the file when it changed since it was last read.</summary>
        private static void Load()
        {
            var file = Portable.SettingsFile;
            DateTime time;
            try { time = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { time = DateTime.MinValue; }
            if (_values != null && time == _read && file == _readFrom) return;
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(file))
                    foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p.Length != 3 || p[0].Length == 0) continue;
                        // The key keeps its backslashes as they are; the name and value were written with \\ for one.
                        values[Id(p[0], Unescape(p[1]))] = Unescape(p[2]);
                    }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Unreadable this time: the usual settings until it can be read.
            }
            _values = values;
            _read = time;
            _readFrom = file;
        }

        /// <summary>Writes the file (to a new file first, then put in place).</summary>
        private static void Save()
        {
            var file = Portable.SettingsFile;
            try
            {
                var sb = new StringBuilder();
                foreach (var pair in _values.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var tab = pair.Key.IndexOf('\t');
                    sb.Append(Line(pair.Key.Substring(0, tab), pair.Key.Substring(tab + 1), pair.Value));
                }
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var temp = file + ".new";
                File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
                if (!File.Exists(file)) File.Move(temp, file);
                else
                {
                    try { File.Replace(temp, file, null); }
                    catch (IOException)
                    {
                        // Some USB sticks can't swap files in one go.
                        File.Delete(file);
                        File.Move(temp, file);
                    }
                }
                _read = File.GetLastWriteTimeUtc(file);
                _readFrom = file;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Settings are best-effort (a read-only stick, say).
            }
        }

        /// <summary>One copy of the app at a time changes the file (the window and the tray part, say).</summary>
        private static IDisposable ForThisFile()
        {
            Mutex mutex = null;
            try
            {
                var name = @"Local\" + AppInfo.Name + "-settings-" + (Portable.SettingsFile.ToLowerInvariant().GetHashCode() & 0x7fffffff).ToString(System.Globalization.CultureInfo.InvariantCulture);
                mutex = new Mutex(false, name);
                try { mutex.WaitOne(5000); }
                catch (AbandonedMutexException) { }
                return new Release(mutex);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is WaitHandleCannotBeOpenedException || ex is PlatformNotSupportedException)
            {
                mutex?.Dispose();
                return new Release(null);
            }
        }

        private sealed class Release : IDisposable
        {
            private Mutex _mutex;
            public Release(Mutex mutex) { _mutex = mutex; }
            public void Dispose()
            {
                if (_mutex == null) return;
                try { _mutex.ReleaseMutex(); }
                catch (ApplicationException) { /* never got it */ }
                _mutex.Dispose();
                _mutex = null;
            }
        }
    }
}
