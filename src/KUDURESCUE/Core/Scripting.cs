// Shared KUDU code: this file comes from kudu-common (https://github.com/azeembukhariprivate/kudu-common).
// Change it there and run its sync script; the build fails when this copy differs from kudu-common.
// Commands for scripts: reading the command line ("--compare a.txt b.txt --report r.html"), writing results to the
// console (through the app's .com helper, or the console it was started from), and the exit codes every app uses.
// What this writes stays in English: scripts read it. lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Kudurescue.Core
{
    /// <summary>The exit codes of the apps' script commands.</summary>
    public static class ScriptExit
    {
        /// <summary>Done (for comparisons: no differences).</summary>
        public const int Done = 0;
        /// <summary>Done, and something was found: differences, problems, open doors, files that failed.</summary>
        public const int Found = 1;
        /// <summary>The command line was wrong (nothing was done).</summary>
        public const int WrongUse = 2;
        /// <summary>It couldn't be done.</summary>
        public const int Failed = 3;
    }

    /// <summary>A mistake in the command line (the exit code is <see cref="ScriptExit.WrongUse"/>).</summary>
    public sealed class ScriptUsageException : Exception
    {
        public ScriptUsageException(string message) : base(message) { }
    }

    /// <summary>
    /// A command line read as a command ("--compare"), named values ("--report r.html"), switches ("--quiet") and plain
    /// values (the files). A name is "--" and letters; "--name=value" works too, and "--" ends the names.
    /// </summary>
    public sealed class ScriptArgs
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _switches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _plain = new List<string>();

        /// <summary>The command (the first name, without "--"; empty when there is none).</summary>
        public string Command { get; private set; } = string.Empty;
        /// <summary>The plain values, in order.</summary>
        public IReadOnlyList<string> Plain => _plain;

        /// <summary>
        /// Reads the arguments. `switches` are the names that never take a value (every other name takes the next
        /// argument as its value, unless it is missing or is itself a name).
        /// </summary>
        public static ScriptArgs Parse(IEnumerable<string> args, params string[] switches)
        {
            var result = new ScriptArgs();
            var flags = new HashSet<string>(switches ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var list = (args ?? Enumerable.Empty<string>()).ToList();
            var namesOver = false;
            for (var i = 0; i < list.Count; i++)
            {
                var a = list[i] ?? string.Empty;
                if (namesOver || !IsName(a))
                {
                    result._plain.Add(a);
                    continue;
                }
                if (a == "--")
                {
                    namesOver = true;
                    continue;
                }
                var name = a.Substring(2);
                string value = null;
                var eq = name.IndexOf('=');
                if (eq > 0)
                {
                    value = name.Substring(eq + 1);
                    name = name.Substring(0, eq);
                }
                if (result.Command.Length == 0)
                {
                    result.Command = name.ToLowerInvariant();
                    if (value != null) result._plain.Add(value);
                    continue;
                }
                if (value == null && !flags.Contains(name) && i + 1 < list.Count && !IsName(list[i + 1])) value = list[++i];
                if (value == null) result._switches.Add(name);
                else result._values[name] = value;
            }
            return result;
        }

        /// <summary>True for "--name" (and "--"); "-" alone and "-x" are plain values.</summary>
        private static bool IsName(string a) => a.StartsWith("--", StringComparison.Ordinal);

        /// <summary>True when the switch (or a named value) was given.</summary>
        public bool Has(string name)
        {
            _used.Add(name);
            return _switches.Contains(name) || _values.ContainsKey(name);
        }

        /// <summary>A named value, or `otherwise` when it wasn't given. A name given with no value is a mistake.</summary>
        public string Value(string name, string otherwise = null)
        {
            _used.Add(name);
            if (_values.TryGetValue(name, out var v)) return v;
            if (_switches.Contains(name)) throw new ScriptUsageException($"--{name} needs a value.");
            return otherwise;
        }

        /// <summary>A whole number given by name, within the limits, or `otherwise`.</summary>
        public int Number(string name, int otherwise, int least = int.MinValue, int most = int.MaxValue)
        {
            var text = Value(name);
            if (text == null) return otherwise;
            if (!int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) || n < least || n > most)
                throw new ScriptUsageException(most == int.MaxValue
                    ? $"--{name} must be a whole number of at least {least}."
                    : $"--{name} must be a whole number from {least} to {most}.");
            return n;
        }

        /// <summary>One of the words allowed (in lower case), or `otherwise` when it wasn't given.</summary>
        public string Choice(string name, string otherwise, params string[] allowed)
        {
            var text = Value(name);
            if (text == null) return otherwise;
            var found = allowed.FirstOrDefault(a => string.Equals(a, text, StringComparison.OrdinalIgnoreCase));
            if (found == null) throw new ScriptUsageException($"--{name} must be one of: {string.Join(", ", allowed)}.");
            return found;
        }

        /// <summary>Exactly `count` plain values (`what` names them in the message), else a mistake.</summary>
        public IReadOnlyList<string> Expect(int count, string what)
        {
            if (_plain.Count != count) throw new ScriptUsageException($"--{Command} needs {what}.");
            return _plain;
        }

        /// <summary>At least one plain value (`what` names them in the message), else a mistake.</summary>
        public IReadOnlyList<string> AtLeastOne(string what)
        {
            if (_plain.Count == 0) throw new ScriptUsageException($"--{Command} needs {what}.");
            return _plain;
        }

        /// <summary>Call after reading every name: a name that was never asked for is a mistake (a typo, usually).</summary>
        public void NothingElse()
        {
            var extra = _switches.Concat(_values.Keys).FirstOrDefault(n => !_used.Contains(n));
            if (extra != null) throw new ScriptUsageException($"--{Command} doesn't know --{extra}.");
        }
    }

    /// <summary>
    /// Writes a script command's results. Started through the app's .com helper, the output goes back through it; started
    /// straight from a console, the app writes into that console.
    /// </summary>
    public static class ScriptOutput
    {
        private static TextWriter _out;
        private static TextWriter _error;

        /// <summary>For the tests: where lines go instead of the console.</summary>
        public static TextWriter Capture { get; set; }

        /// <summary>Writes a line of results.</summary>
        public static void Line(string text = "")
        {
            Prepare();
            Write(Capture ?? _out, text + Environment.NewLine);
        }

        /// <summary>Writes a line saying what went wrong.</summary>
        public static void Problem(string text)
        {
            Prepare();
            Write(Capture ?? _error, text + Environment.NewLine);
        }

        /// <summary>Writes the text as it is, for progress on one line ("\r" goes back to its start).</summary>
        public static void Progress(string text)
        {
            if (Capture != null) return;
            Prepare();
            Write(_error, text);
        }

        /// <summary>
        /// Writes, and carries on when whoever reads has stopped (a script that takes only the first lines): the work
        /// isn't stopped halfway because nobody reads the rest.
        /// </summary>
        private static void Write(TextWriter to, string text)
        {
            if (to == null) return;
            try
            {
                to.Write(text);
            }
            catch (IOException)
            {
                if (to == _out) _out = TextWriter.Null;
                if (to == _error) _error = TextWriter.Null;
            }
        }

        /// <summary>Opens the outputs the first time: what the app was given, else the console it was started from.</summary>
        private static void Prepare()
        {
            if (Capture != null || _out != null) return;
            try
            {
                if (GetStdHandle(StdOutput) == IntPtr.Zero && GetStdHandle(StdError) == IntPtr.Zero) AttachConsole(AttachParent);
                _out = Writer(Console.OpenStandardOutput());
                _error = Writer(Console.OpenStandardError());
            }
            catch (IOException)
            {
                _out = _error = TextWriter.Null;
            }
        }

        /// <summary>A writer that sends each line straight away, in UTF-8 without a mark.</summary>
        private static TextWriter Writer(Stream stream) =>
            stream == Stream.Null ? TextWriter.Null : new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };

        /// <summary>
        /// Runs a command: its exit code, or 2 for a mistake in the command line and 3 when it couldn't be done (the
        /// reason is written first).
        /// </summary>
        public static int Run(Func<int> command)
        {
            try
            {
                return command();
            }
            catch (ScriptUsageException ex)
            {
                Problem(ex.Message);
                Problem("Use --help to see what can be done.");
                return ScriptExit.WrongUse;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException
                || ex is InvalidDataException || ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                Problem(ex.Message);
                return ScriptExit.Failed;
            }
        }

        /// <summary>Writes the help: the app's name and version, the commands, and the exit codes.</summary>
        public static int Help(string commands)
        {
            Line($"{AppInfo.Name} {AppInfo.VersionText}");
            Line();
            foreach (var line in commands.Replace("\r\n", "\n").TrimEnd('\n').Split('\n')) Line(line);
            Line();
            Line("Exit codes: 0 done, 1 done and something was found (see each command), 2 the command line was wrong,");
            Line("3 it couldn't be done.");
            return ScriptExit.Done;
        }

        private const int StdOutput = -11;
        private const int StdError = -12;
        private const int AttachParent = -1;

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int which);

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);
    }
}
