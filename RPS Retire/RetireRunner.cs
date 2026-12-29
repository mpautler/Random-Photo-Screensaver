#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace RPS {
    /// <summary>A folder as Immich sees it ("/mnt/photos") and the same folder as this computer sees it ("\\nas\photos").</summary>
    public sealed record PathMapping(string Immich, string Local);

    /// <summary>Translates Immich's paths of original files into paths on this computer.</summary>
    public sealed class PathMapper {
        readonly List<PathMapping> mappings;

        public PathMapper(IEnumerable<PathMapping> mappings) {
            // The longest match counts, so a folder within a mapped one can be somewhere else
            this.mappings = mappings.Select(m => new PathMapping(Slashes(m.Immich.Trim()).TrimEnd('/'), m.Local.Trim().TrimEnd('\\', '/')))
                .Where(m => m.Local.Length > 0).OrderByDescending(m => m.Immich.Length).ToList();
        }

        static string Slashes(string p) => p.Replace('\\', '/');

        /// <summary>
        /// The file on this computer, or null if no mapping covers it or the name can't exist on Windows. Windows
        /// changes some names without a word ("a." is "a", "x:y" a stream of x), which could lead to another file.
        /// </summary>
        public string? Map(string immichPath) {
            string path = Slashes(immichPath);
            foreach (PathMapping m in this.mappings) {
                if (path.Length <= m.Immich.Length + 1 || path[m.Immich.Length] != '/' || !path.StartsWith(m.Immich, StringComparison.Ordinal)) continue;
                string[] parts = path.Substring(m.Immich.Length + 1).Split('/');
                if (parts.Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return null;
                return m.Local + "\\" + string.Join("\\", parts);
            }
            return null;
        }
    }

    public enum RetireOutcome { Listed, Retired, Skipped, Failed }

    public sealed record RetireReport(RetireOutcome Outcome, string Path, string Message);

    /// <summary>
    /// Moves the originals of the photos tagged RPS/Retire in Immich into a zip in their own folder and changes the
    /// tag to RPS/Retired. Only files it is sure about are touched: covered by a mapping, there, and exactly as large as
    /// Immich says. A photo that can't be done keeps its tag, so the next run tries again. Without
    /// <c>apply</c> it only reports what it would do.
    /// </summary>
    public sealed class RetireRunner {
        readonly ImmichClient client;
        readonly PathMapper mapper;
        readonly string zipName;
        readonly IReadOnlyList<string> recentZips;
        readonly bool apply;
        string retiredTag = "", retireTag = "";

        public RetireRunner(ImmichClient client, PathMapper mapper, string? zipName, bool apply, int? year = null) {
            this.client = client;
            this.mapper = mapper;
            // Once for the whole run, also if it goes on past midnight on New Year's Eve
            int y = year ?? DateTime.Now.Year;
            this.zipName = YearlyZip.Name(zipName, y);
            this.recentZips = YearlyZip.Recent(zipName, y);
            this.apply = apply;
        }

        /// <summary>
        /// Handles every tagged photo, at most <paramref name="limit"/>. Throws ImmichException if the server can't be
        /// used, also halfway: what was done until then is complete.
        /// </summary>
        public async Task<IReadOnlyList<RetireReport>> RunAsync(Action<RetireReport>? report = null, int limit = int.MaxValue, CancellationToken cancel = default) {
            var reports = new List<RetireReport>();
            var tag = (await this.client.TagsAsync(cancel).ConfigureAwait(false)).FirstOrDefault(t => t.Name.Equals(ImmichTags.Retire, StringComparison.OrdinalIgnoreCase));
            if (tag == null) return reports; // nothing was ever retired
            this.retireTag = tag.Id;

            // The whole list before anything changes: the pages would shift otherwise
            var assets = new List<ImmichAsset>();
            var filter = new JsonObject { ["tagIds"] = new JsonObject { ["any"] = new JsonArray(tag.Id) } };
            string? cursor = null;
            do {
                ImmichPage page = await this.client.SearchAsync(filter, true, cursor, cancel).ConfigureAwait(false);
                assets.AddRange(page.Assets);
                cursor = page.NextCursor;
            } while (cursor != null && assets.Count < limit);

            foreach (ImmichAsset asset in assets.Take(limit)) {
                cancel.ThrowIfCancellationRequested();
                RetireReport r = await this.One(asset, cancel).ConfigureAwait(false);
                reports.Add(r);
                report?.Invoke(r);
            }
            return reports;
        }

        async Task<RetireReport> One(ImmichAsset asset, CancellationToken cancel) {
            string shown = asset.OriginalPath;
            if (asset.LibraryId == null) {
                return new RetireReport(RetireOutcome.Skipped, shown, "uploaded into Immich itself, not in an external library: Immich manages this file, delete it there");
            }
            string? path = this.mapper.Map(asset.OriginalPath);
            if (path == null) return new RetireReport(RetireOutcome.Skipped, shown, "no folder on this computer is set for this path");
            shown = path;

            // The video of a live photo goes along if it is a file next to it. If it stayed behind, Immich would show
            // it as a video of its own. (For phones that put the video inside the photo, Immich has a copy elsewhere.)
            var files = new List<(string path, long size)>();
            if (asset.LiveVideoId != null) {
                ImmichAsset? video = null;
                try {
                    video = await this.client.AssetAsync(asset.LiveVideoId, cancel).ConfigureAwait(false);
                } catch (ImmichException e) when (!e.Unreachable && e.Status is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.BadRequest) { }
                string? videoPath = video?.LibraryId == null ? null : this.mapper.Map(video.OriginalPath);
                if (videoPath != null && string.Equals(Path.GetDirectoryName(videoPath), Path.GetDirectoryName(path), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Path.GetFileNameWithoutExtension(videoPath), Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase)) files.Add((videoPath, video!.Size));
            }
            files.Add((path, asset.Size));

            // Check all of them first: a photo and its video go together or not at all
            var todo = new List<string>();
            string already = this.zipName;
            foreach (var (file, size) in files) {
                string? problem = this.Check(file, size, out string? doneIn);
                if (problem != null) return new RetireReport(RetireOutcome.Skipped, shown, (file == path ? "" : Path.GetFileName(file) + ": ") + problem);
                if (doneIn == null) todo.Add(file);
                else already = doneIn;
            }
            string names = string.Join(", ", todo.Select(Path.GetFileName));
            if (!this.apply) {
                return new RetireReport(RetireOutcome.Listed, shown, todo.Count == 0 ? "already in " + already + "; would only change the tag" : "would move " + names + " into " + this.zipName);
            }

            // Both tags must work before a file is touched
            if (this.retiredTag.Length == 0) this.retiredTag = await this.client.EnsureTagAsync(ImmichTags.Retired, cancel).ConfigureAwait(false);
            await this.client.TagAsync(this.retiredTag, asset.Id, cancel).ConfigureAwait(false);

            foreach (string file in todo) {
                string? same = this.ZipWithSame(file);
                if (same != null) {
                    // An earlier run put it in the zip but couldn't remove the original (in use, or read-only)
                    try {
                        File.Delete(file);
                        continue;
                    } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                        return new RetireReport(RetireOutcome.Failed, shown, "'" + Path.GetFileName(file) + "' is in " + same + " but the original can't be removed: " + e.Message);
                    }
                }
                RetireResult result = Retirer.Retire(file, this.zipName, cancel);
                if (result.Success && result.SourceRemoved) continue;
                if (result.Success) return new RetireReport(RetireOutcome.Failed, shown, result.Message);
                // Nothing went into the zip yet: as if the photo had not been tried
                if (file == todo[0]) await this.client.UntagAsync(this.retiredTag, asset.Id, CancellationToken.None).ConfigureAwait(false);
                return new RetireReport(RetireOutcome.Failed, shown, result.Message);
            }
            this.Moved.AddRange(files.Select(f => f.path));
            await this.client.UntagAsync(this.retireTag, asset.Id, CancellationToken.None).ConfigureAwait(false);
            return new RetireReport(RetireOutcome.Retired, shown, todo.Count == 0 ? "already in " + already + "; changed the tag" : "moved " + names + " into " + this.zipName);
        }

        /// <summary>
        /// Null if the file can be moved, or if it is in the zip already (<paramref name="doneIn"/>, its name: an earlier run
        /// stopped before it could change the tag); else what is wrong.
        /// </summary>
        string? Check(string file, long size, out string? doneIn) {
            doneIn = null;
            string? folder = Path.GetDirectoryName(file);
            if (folder == null || !Directory.Exists(folder)) return "the folder can't be reached";
            var info = new FileInfo(file);
            if (!info.Exists) {
                if (size > 0) doneIn = this.recentZips.FirstOrDefault(z => InZip(Path.Combine(folder, z), info.Name, size));
                return doneIn != null ? null : "the file isn't there";
            }
            if (size <= 0) return "Immich doesn't know the size of the file, so it can't be checked";
            if (info.Length != size) return "the file isn't the one Immich knows (" + info.Length + " bytes instead of " + size + "); Immich looks again after the tag changed, so the next run may do it";
            return this.apply ? Retirer.CheckFolderAccess(folder) : null;
        }

        static bool InZip(string zip, string name, long size) {
            if (!File.Exists(zip)) return false;
            try {
                using ZipArchive archive = ZipFile.OpenRead(zip);
                return Entries(archive, name, size).Any();
            } catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) {
                return false;
            }
        }

        static IEnumerable<ZipArchiveEntry> Entries(ZipArchive archive, string name, long size) {
            string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
            // "name (2).jpg": the zip already had another file of that name
            return archive.Entries.Where(e => e.Length == size && (e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase)
                || e.FullName.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(")" + ext, StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>The zip that has this very file, byte for byte, or null.</summary>
        string? ZipWithSame(string file) => this.recentZips.FirstOrDefault(z => SameInZip(file, Path.Combine(Path.GetDirectoryName(file)!, z)));

        static bool SameInZip(string file, string zip) {
            if (!File.Exists(zip)) return false;
            try {
                using ZipArchive archive = ZipFile.OpenRead(zip);
                byte[]? hash = null;
                foreach (ZipArchiveEntry entry in Entries(archive, Path.GetFileName(file), new FileInfo(file).Length)) {
                    if (hash == null) using (FileStream original = File.OpenRead(file)) hash = SHA256.HashData(original);
                    using Stream copy = entry.Open();
                    if (SHA256.HashData(copy).AsSpan().SequenceEqual(hash)) return true;
                }
            } catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { }
            return false;
        }

        /// <summary>Files moved into a zip by this run, or found to be there already.</summary>
        public List<string> Moved { get; } = new List<string>();

        /// <summary>
        /// Moves the .xmp files that belong to files moved earlier into the zip too. Done last, and again in later runs:
        /// with write access to the library, Immich writes "photo.jpg.xmp" after every change of a photo's tags, a
        /// little later and also when the photo itself has just gone. "photo.xmp" is only moved if no other file has
        /// the same name (photo.jpg next to photo.cr2).
        /// </summary>
        public IReadOnlyList<RetireReport> SweepSidecars(IEnumerable<string> moved, CancellationToken cancel = default) {
            var reports = new List<RetireReport>();
            foreach (string path in moved.Distinct(StringComparer.OrdinalIgnoreCase)) {
                string? folder = Path.GetDirectoryName(path);
                // The photo is there: it was taken out of the zip again, and keeps its sidecar
                if (folder == null || !Directory.Exists(folder) || File.Exists(path)) continue;
                var sidecars = new List<string> { path + ".xmp" };
                string plain = Path.ChangeExtension(path, ".xmp"), stem = Path.GetFileNameWithoutExtension(path);
                if (!Directory.EnumerateFiles(folder).Any(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase)
                    && !Path.GetExtension(f).Equals(".xmp", StringComparison.OrdinalIgnoreCase))) sidecars.Add(plain);
                foreach (string sidecar in sidecars.Where(File.Exists)) {
                    cancel.ThrowIfCancellationRequested();
                    RetireResult r = Retirer.Retire(sidecar, this.zipName, cancel);
                    reports.Add(new RetireReport(r.Success && r.SourceRemoved ? RetireOutcome.Retired : RetireOutcome.Failed, sidecar, r.Message));
                }
            }
            return reports;
        }
    }
}
