#nullable enable
using System;
using System.IO;

namespace RPS {
    /// <summary>
    /// Problems only: what was skipped, what failed, and why a run stopped. Runs without problems write nothing, so a
    /// missing or old log is good news.
    /// </summary>
    public sealed class IssueLog {
        public const string FileName = "issues.log";
        const long MaxSize = 1000000;

        public string File { get; }

        public IssueLog(string folder) {
            this.File = Path.Combine(folder, FileName);
        }

        /// <summary>Adds a line. A log that can't be written must not stop the run; it is said on the screen.</summary>
        public void Add(string problem) {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(this.File)!);
                // The same photo can be skipped every night: keep one older file, not everything
                if (System.IO.File.Exists(this.File) && new FileInfo(this.File).Length > MaxSize) System.IO.File.Move(this.File, Path.ChangeExtension(this.File, ".old.log"), true);
                System.IO.File.AppendAllText(this.File, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + problem.ReplaceLineEndings(" ") + Environment.NewLine);
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                Console.Error.WriteLine("The log can't be written: " + e.Message);
            }
        }

        public void Add(RetireReport r) {
            if (r.Outcome == RetireOutcome.Skipped || r.Outcome == RetireOutcome.Failed) this.Add(r.Outcome.ToString().ToLowerInvariant() + "  " + r.Path + "  " + r.Message);
        }
    }
}
