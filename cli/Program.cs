// Shared KUDU code: this file comes from kudu-common (https://github.com/azeembukhariprivate/kudu-common).
// Change it there and run its sync script; the build fails when this copy differs from kudu-common.
// The console helper next to each KUDU app (<APP>.com). Consoles and scripts find "kuducopy" as KUDUCOPY.com before
// KUDUCOPY.exe, so the app's script commands wait, show their output and give an exit code like any console program.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace KuduCli
{
    public static class Program
    {
        /// <summary>Runs the app beside this helper with the same command line and passes on its output and exit code.</summary>
        public static int Main()
        {
            var self = Process.GetCurrentProcess().MainModule.FileName;
            var app = Path.ChangeExtension(self, ".exe");
            if (!File.Exists(app))
            {
                Console.Error.WriteLine("The app isn't next to this helper: " + app);
                return 3;
            }

            // Nothing asked: just open the app, without keeping the console waiting.
            var rest = Rest(Environment.CommandLine);
            if (rest.Trim().Length == 0)
            {
                Process.Start(new ProcessStartInfo(app) { UseShellExecute = true, WorkingDirectory = Environment.CurrentDirectory })?.Dispose();
                return 0;
            }

            var start = new ProcessStartInfo(app, rest)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = false,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = Environment.CurrentDirectory
            };

            // Ends the app with this helper (Ctrl+C or a closed console): nothing keeps running unseen.
            var job = CloseTogether.Make();
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
            }
            catch (IOException)
            {
                // No console (output sent to a file): the bytes are written as they come anyway.
            }
            using (var stdout = Console.OpenStandardOutput())
            using (var stderr = Console.OpenStandardError())
            using (var p = Process.Start(start))
            {
                CloseTogether.Add(job, p);
                var a = new Thread(() => Copy(p.StandardOutput.BaseStream, stdout)) { IsBackground = true };
                var b = new Thread(() => Copy(p.StandardError.BaseStream, stderr)) { IsBackground = true };
                a.Start();
                b.Start();
                p.WaitForExit();
                a.Join();
                b.Join();
                return p.ExitCode;
            }
        }

        /// <summary>
        /// Copies what the app writes as it comes. When whoever reads stops (a script that takes only the first lines),
        /// the rest is still read and dropped, so the app never waits on a full pipe.
        /// </summary>
        private static void Copy(Stream from, Stream to)
        {
            var buffer = new byte[4096];
            var reading = true;
            try
            {
                int n;
                while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (!reading) continue;
                    try
                    {
                        to.Write(buffer, 0, n);
                        to.Flush();
                    }
                    catch (IOException)
                    {
                        reading = false;
                    }
                }
            }
            catch (IOException)
            {
                // The app's side closed.
            }
        }

        /// <summary>The command line after the helper's own name, exactly as typed (so quoting reaches the app unchanged).</summary>
        public static string Rest(string commandLine)
        {
            var s = commandLine ?? string.Empty;
            var i = 0;
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                var close = s.IndexOf('"', 1);
                i = close < 0 ? s.Length : close + 1;
            }
            while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return s.Substring(i);
        }
    }

    /// <summary>A Windows job that ends the app when this helper ends.</summary>
    internal static class CloseTogether
    {
        public static IntPtr Make()
        {
            var job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return job;
            var info = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = KillOnJobClose } };
            var size = Marshal.SizeOf(typeof(ExtendedLimits));
            var ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                SetInformationJobObject(job, ExtendedLimitInformation, ptr, (uint)size);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
            return job;
        }

        public static void Add(IntPtr job, Process p)
        {
            if (job != IntPtr.Zero) AssignProcessToJobObject(job, p.Handle);
        }

        private const uint KillOnJobClose = 0x2000;
        private const int ExtendedLimitInformation = 9;

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll")]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint size);

        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
