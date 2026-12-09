using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace PD.QuetzInspector.Editor.Utilities
{
    /// <summary>The outcome of one git command. A git that could not start or did not finish in time has exit code -1 and the reason in <see cref="StandardError"/>.</summary>
    internal readonly struct GitResult
    {
        public readonly int ExitCode;
        public readonly string StandardOutput;
        public readonly string StandardError;
        public readonly bool TimedOut;

        public GitResult(int exitCode, string standardOutput, string standardError, bool timedOut)
        {
            ExitCode = exitCode;
            StandardOutput = standardOutput;
            StandardError = standardError;
            TimedOut = timedOut;
        }

        public bool Succeeded => ExitCode == 0;
    }

    /// <summary>
    /// Runs git without a shell in a given folder and decodes both streams as UTF-8. Both streams are read on the thread pool, so a
    /// git that writes much to either cannot block on a full pipe, and the timeout covers the whole run. It never throws.
    /// </summary>
    internal static class GitRunner
    {
        public const int DefaultTimeoutMilliseconds = 10000;
        public const int FailedExitCode = -1;

        // After git exits its pipes close; this bounds the wait for the readers when the run's own budget is spent.
        private const int DrainMilliseconds = 1000;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static int Run(string workingDirectory, string arguments, out string standardOutput, out string standardError)
        {
            GitResult result = Run(workingDirectory, arguments, DefaultTimeoutMilliseconds);
            standardOutput = result.StandardOutput;
            standardError = result.StandardError;
            return result.ExitCode;
        }

        public static GitResult Run(string workingDirectory, string arguments, int timeoutMilliseconds)
        {
            ProcessStartInfo info = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Utf8,
                StandardErrorEncoding = Utf8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            Process process = null;
            try
            {
                Stopwatch clock = Stopwatch.StartNew();
                process = Process.Start(info);
                if (process == null)
                {
                    return Failed($"git {arguments} did not start.", false);
                }

                // Blocking reads on pool threads, so nothing continues on the caller's synchronization context while it waits.
                Task<string> output = Read(process.StandardOutput);
                Task<string> error = Read(process.StandardError);
                if (!process.WaitForExit(timeoutMilliseconds))
                {
                    Kill(process);
                    return Failed($"git {arguments} did not finish within {timeoutMilliseconds} ms.", true);
                }

                int remaining = Math.Max(DrainMilliseconds, timeoutMilliseconds - (int)clock.ElapsedMilliseconds);
                if (!Task.WaitAll(new Task[] { output, error }, remaining))
                {
                    return Failed($"git {arguments} exited, but its output did not close within {remaining} ms.", true);
                }

                return new GitResult(process.ExitCode, output.Result, error.Result, false);
            }
            catch (Exception exception)
            {
                // A process boundary: git missing, a bad folder or a broken pipe all become a failed result.
                return Failed($"git {arguments} could not run: {exception.GetBaseException().Message}", false);
            }
            finally
            {
                process?.Dispose();
            }
        }

        private static GitResult Failed(string message, bool timedOut)
        {
            return new GitResult(FailedExitCode, string.Empty, message, timedOut);
        }

        private static Task<string> Read(StreamReader reader)
        {
            Task<string> task = Task.Run(() => reader.ReadToEnd());

            // A reader abandoned after a timeout may fault later; reading its exception keeps it from surfacing as unobserved.
            task.ContinueWith(completed => completed.Exception, TaskContinuationOptions.OnlyOnFaulted);
            return task;
        }

        private static void Kill(Process process)
        {
            try
            {
                process.Kill();
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
            {
                // It exited on its own in the meantime, or cannot be stopped; either way the run has already failed.
            }
        }
    }
}