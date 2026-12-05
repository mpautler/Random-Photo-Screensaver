#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace RPS {
    /// <summary>Outcome of retiring a file into its folder's zip.</summary>
    public sealed class RetireResult {
        public bool Success { get; init; }
        /// <summary>The original was removed (only after the zip was checked).</summary>
        public bool SourceRemoved { get; init; }
        public string Path { get; init; } = "";
        public string ZipPath { get; init; } = "";
        public string EntryName { get; init; } = "";
        /// <summary>For the user: what happened, or why nothing changed.</summary>
        public string Message { get; init; } = "";
    }

    /// <summary>
    /// "Soft delete": moves a photo or video into a zip file in its own folder (default "_retired.zip"), so it is no
    /// longer shown but can be unzipped back in place. Nothing is lost if anything fails along the way:
    /// 1. the folder must allow creating and deleting a file (checked with a test file);
    /// 2. a new zip is written next to the old one (a temporary file): the existing entries copied, then the file;
    /// 3. the new zip is read back and the file's entry compared with the original (length and SHA-256);
    /// 4. the new zip replaces the old one;
    /// 5. only then is the original deleted.
    /// The old zip is never changed in place, so an interrupted run (network drop, power cut) leaves it as it was.
    /// </summary>
    public static class Retirer {
        public const string DefaultZipName = "_retired.zip";
        const string TempSuffix = ".rps-tmp";

        static readonly HashSet<string> StoredExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            // Already compressed: stored as they are (fast, no gain from compressing)
            ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".webp", ".avif", ".heic", ".mp4", ".m4v", ".mov", ".webm", ".ogv",
            ".mkv", ".avi", ".wmv", ".mpg", ".mpeg", ".3gp", ".zip",
        };

        /// <summary>
        /// The zip file name to use: a plain file name ending in .zip. Anything else (empty, a path, characters
        /// Windows doesn't allow) falls back to <see cref="DefaultZipName"/>.
        /// </summary>
        public static string ZipNameOrDefault(string? name) {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.').Length == 0) return DefaultZipName;
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) name += ".zip";
            return name;
        }

        /// <summary>Null if files can be created and deleted in the folder, else a message saying why not.</summary>
        public static string? CheckFolderAccess(string folder) {
            string test = System.IO.Path.Combine(folder, ".rps-write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (var fs = new FileStream(test, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) {
                    fs.WriteByte(0);
                }
                return File.Exists(test) ? "Can't delete files in '" + folder + "'" : null;
            } catch (UnauthorizedAccessException) {
                return "No permission to change files in '" + folder + "'";
            } catch (IOException e) {
                return "Can't write to '" + folder + "': " + e.Message;
            }
        }

        /// <summary>Retires <paramref name="path"/> into <paramref name="zipName"/> in its folder (see the class summary).</summary>
        public static RetireResult Retire(string path, string? zipName, CancellationToken cancel = default) {
            zipName = ZipNameOrDefault(zipName);
            string fileName = System.IO.Path.GetFileName(path);
            string? folder = System.IO.Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder) || !File.Exists(path)) return Fail(path, "", "'" + fileName + "' no longer exists");
            string zipPath = System.IO.Path.Combine(folder, zipName);
            if (string.Equals(System.IO.Path.GetFullPath(path), System.IO.Path.GetFullPath(zipPath), StringComparison.OrdinalIgnoreCase)) return Fail(path, zipPath, "Can't retire the zip file itself");

            string? access = CheckFolderAccess(folder);
            if (access != null) return Fail(path, zipPath, access + "; '" + fileName + "' was not retired");

            RemoveStaleTemps(folder, zipName);
            string temp = zipPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + TempSuffix;
            string entryName;
            try {
                var source = new FileInfo(path);
                long sourceLength = source.Length;
                int oldCount = 0;
                long copied = 0;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                using (var newZip = new ZipArchive(output, ZipArchiveMode.Create)) {
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (File.Exists(zipPath)) {
                        using var oldZip = ZipFile.OpenRead(zipPath);
                        foreach (var entry in oldZip.Entries) {
                            cancel.ThrowIfCancellationRequested();
                            CopyEntry(entry, newZip);
                            names.Add(entry.FullName);
                            oldCount++;
                        }
                    }
                    entryName = UniqueEntryName(fileName, names);
                    var added = newZip.CreateEntry(entryName, StoredExtensions.Contains(source.Extension) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                    added.LastWriteTime = ClampZipTime(source.LastWriteTime);
                    // Hash while copying, so a file on a network share is read once
                    using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
                    using (var entryStream = added.Open()) {
                        byte[] buffer = new byte[1 << 16];
                        int n;
                        while ((n = input.Read(buffer, 0, buffer.Length)) > 0) {
                            cancel.ThrowIfCancellationRequested();
                            hash.AppendData(buffer, 0, n);
                            copied += n;
                            entryStream.Write(buffer, 0, n);
                        }
                    }
                }
                cancel.ThrowIfCancellationRequested();

                // Read the new zip back: every old entry is there and the file's copy matches the original
                if (copied != sourceLength) throw new IOException("the file changed while it was being retired");
                byte[] sourceHash = hash.GetHashAndReset();
                using (var check = ZipFile.OpenRead(temp)) {
                    if (check.Entries.Count != oldCount + 1) throw new InvalidDataException("the new zip has " + check.Entries.Count + " entries, expected " + (oldCount + 1));
                    var entry = check.GetEntry(entryName) ?? throw new InvalidDataException("the file is missing from the new zip");
                    if (entry.Length != sourceLength) throw new InvalidDataException("the copy in the zip has a different size");
                    using var es = entry.Open();
                    if (!SHA256.HashData(es).AsSpan().SequenceEqual(sourceHash)) throw new InvalidDataException("the copy in the zip differs from the original");
                }
                if (new FileInfo(path).Length != sourceLength) throw new IOException("the file changed while it was being retired");

                // Swap in the new zip
                SwapIn(temp, zipPath);
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is OperationCanceledException || e is NotSupportedException) {
                TryDelete(temp);
                string why = e is OperationCanceledException ? "stopped" : e.Message;
                return Fail(path, zipPath, "'" + fileName + "' was not retired (" + why + "); nothing was changed");
            }

            // The file is safely in the zip: remove the original
            try {
                File.Delete(path);
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                return new RetireResult { Success = true, SourceRemoved = false, Path = path, ZipPath = zipPath, EntryName = entryName,
                    Message = "'" + fileName + "' was added to " + zipName + " but the original couldn't be removed: " + e.Message };
            }
            return new RetireResult { Success = true, SourceRemoved = true, Path = path, ZipPath = zipPath, EntryName = entryName,
                Message = "Retired '" + fileName + "' to " + zipName };
        }

        static void CopyEntry(ZipArchiveEntry from, ZipArchive to) {
            var copy = to.CreateEntry(from.FullName, StoredExtensions.Contains(System.IO.Path.GetExtension(from.FullName)) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
            copy.LastWriteTime = from.LastWriteTime;
            copy.ExternalAttributes = from.ExternalAttributes;
            if (from.FullName.EndsWith("/") && from.Length == 0) return; // folder entry
            using var input = from.Open();
            using var output = copy.Open();
            input.CopyTo(output, 1 << 16);
        }

        /// <summary>The file name, or "name (2).ext", "name (3).ext" ... if the zip already has it (retired before).</summary>
        public static string UniqueEntryName(string fileName, ISet<string> existing) {
            if (!existing.Contains(fileName)) return fileName;
            string stem = System.IO.Path.GetFileNameWithoutExtension(fileName), ext = System.IO.Path.GetExtension(fileName);
            for (int n = 2; ; n++) {
                string candidate = stem + " (" + n + ")" + ext;
                if (!existing.Contains(candidate)) return candidate;
            }
        }

        static DateTimeOffset ClampZipTime(DateTime t) {
            // Zip dates run from 1980 to 2107
            if (t.Year < 1980) t = new DateTime(1980, 1, 1);
            if (t.Year > 2107) t = new DateTime(2107, 12, 31);
            return new DateTimeOffset(t);
        }

        /// <summary>
        /// Replaces the zip with the checked new one. File.Replace swaps them in one step; where the share doesn't
        /// support it, the old zip is renamed aside first and put back if the new one can't be moved in.
        /// </summary>
        static void SwapIn(string temp, string zipPath) {
            if (!File.Exists(zipPath)) {
                File.Move(temp, zipPath);
                return;
            }
            try {
                File.Replace(temp, zipPath, null, true);
                return;
            } catch (Exception e) when ((e is IOException || e is PlatformNotSupportedException) && File.Exists(temp) && File.Exists(zipPath)) {
                // Fall back below
            }
            string aside = zipPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".rps-old";
            File.Move(zipPath, aside);
            try {
                File.Move(temp, zipPath);
            } catch {
                File.Move(aside, zipPath);
                throw;
            }
            TryDelete(aside);
        }

        /// <summary>Temporary zips left by a run that was interrupted (older than an hour, so not one in progress).</summary>
        static void RemoveStaleTemps(string folder, string zipName) {
            try {
                foreach (string f in Directory.EnumerateFiles(folder, zipName + ".*" + TempSuffix)) {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromHours(1)) TryDelete(f);
                }
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        static void TryDelete(string path) {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        static RetireResult Fail(string path, string zipPath, string message) {
            return new RetireResult { Success = false, Path = path, ZipPath = zipPath, Message = message };
        }
    }

    /// <summary>
    /// Runs retire jobs one at a time in the background, so two files going into the same zip don't race and the
    /// slideshow never waits. <paramref name="done"/> is called on a background thread.
    /// </summary>
    public sealed class RetireQueue {
        readonly object gate = new object();
        Task last = Task.CompletedTask;
        int pending;

        public int Pending => Volatile.Read(ref this.pending);

        public Task Enqueue(string path, string? zipName, Action<RetireResult> done) {
            Interlocked.Increment(ref this.pending);
            lock (this.gate) {
                this.last = this.last.ContinueWith(_ => {
                    RetireResult result;
                    try {
                        result = Retirer.Retire(path, zipName);
                    } catch (Exception e) {
                        result = new RetireResult { Success = false, Path = path, Message = "'" + System.IO.Path.GetFileName(path) + "' was not retired: " + e.Message };
                    } finally {
                        Interlocked.Decrement(ref this.pending);
                    }
                    try { done(result); } catch (Exception e) { System.Diagnostics.Debug.WriteLine("RetireQueue callback: " + e.Message); }
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                return this.last;
            }
        }

        /// <summary>Waits up to <paramref name="timeout"/> for queued jobs (e.g. before the screensaver exits).</summary>
        public bool WaitAll(TimeSpan timeout) {
            Task t;
            lock (this.gate) t = this.last;
            return t.Wait(timeout);
        }
    }
}
