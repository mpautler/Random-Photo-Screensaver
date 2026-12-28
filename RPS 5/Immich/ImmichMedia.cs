#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RPS {
    /// <summary>
    /// Pictures downloaded from Immich, kept in a folder of limited size in the user's profile. Photos seen recently
    /// don't have to be downloaded again, and while the server can't be reached the slideshow goes on with these.
    /// Videos aren't kept: they are played from the server as they are needed.
    /// </summary>
    public sealed class ImmichMedia {
        public const int DefaultLimitMB = 500;
        /// <summary>What the slides (WebView2) can show; anything else (HEIC, RAW, TIFF) is replaced by the preview.</summary>
        static readonly Dictionary<string, string> Shown = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "image/jpeg", ".jpg" }, { "image/jpg", ".jpg" }, { "image/webp", ".webp" }, { "image/png", ".png" }, { "image/gif", ".gif" }, { "image/avif", ".avif" }, { "image/bmp", ".bmp" },
        };

        readonly string folder;

        public ImmichMedia(string folder) { this.folder = folder; }

        /// <summary>
        /// The file with the picture, from the folder or else downloaded. <paramref name="full"/>: full size instead of
        /// Immich's preview (about 1440 pixels). GIFs are always the original, since a preview doesn't move.
        /// </summary>
        public async Task<string> GetAsync(ImmichClient? client, string id, string extension, bool full, CancellationToken cancel = default) {
            bool gif = extension.Equals(".gif", StringComparison.OrdinalIgnoreCase);
            string kind = full || gif ? "full" : "preview";
            string? file = this.Find(id, kind);
            if (file == null && client != null) {
                try {
                    file = await this.DownloadAsync(client, id, kind, gif ? "original" : full ? "fullsize" : "preview", cancel).ConfigureAwait(false);
                    // Full size isn't something the slides can show, or not allowed for this key
                    if (file == null && kind == "full") file = this.Find(id, "preview") ?? await this.DownloadAsync(client, id, "preview", "preview", cancel).ConfigureAwait(false);
                } catch (ImmichException e) when (kind == "full" && !e.Unreachable) {
                    file = this.Find(id, "preview") ?? await this.DownloadAsync(client, id, "preview", "preview", cancel).ConfigureAwait(false);
                } catch (ImmichException) when (this.Find(id, null) != null) { }
            }
            // The other size is better than nothing when the server is off
            file ??= this.Find(id, null);
            if (file == null) throw new ImmichException("Can't get the photo from Immich");
            try { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // for Prune: used now
            return file;
        }

        public string? Find(string id, string? kind) {
            foreach (string k in kind == null ? new[] { "full", "preview" } : new[] { kind }) {
                foreach (string ext in Shown.Values.Distinct()) {
                    string file = this.FileFor(id, k, ext);
                    if (File.Exists(file)) return file;
                }
            }
            return null;
        }

        string FileFor(string id, string kind, string ext) => Path.Combine(this.folder, id.Substring(0, 2), id + "-" + kind + ext);

        async Task<string?> DownloadAsync(ImmichClient client, string id, string kind, string size, CancellationToken cancel) {
            string part = Path.Combine(this.folder, id.Substring(0, 2), id + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part");
            Directory.CreateDirectory(Path.GetDirectoryName(part)!);
            try {
                string type;
                using (var stream = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, true)) {
                    type = await client.DownloadAsync(id, size, stream, cancel).ConfigureAwait(false);
                }
                if (!Shown.TryGetValue(type, out string? ext)) return null;
                string file = this.FileFor(id, kind, ext);
                try {
                    File.Move(part, file, true);
                } catch (IOException) when (File.Exists(file)) { } // another monitor got it at the same time and is showing it
                return file;
            } finally {
                try { File.Delete(part); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }

        /// <summary>Ids of the photos in the folder.</summary>
        public List<string> CachedIds() {
            if (!Directory.Exists(this.folder)) return new List<string>();
            return Directory.EnumerateFiles(this.folder, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                .Select(f => Path.GetFileName(f)).Where(n => n.Length > 36 && Guid.TryParseExact(n.Substring(0, 36), "D", out _)).Select(n => n.Substring(0, 36)).Distinct().ToList();
        }

        /// <summary>Removes the pictures not shown for longest until the folder is within the limit; returns how many.</summary>
        public int Prune(long limitBytes) {
            if (!Directory.Exists(this.folder)) return 0;
            int removed = 0;
            long total = 0;
            foreach (FileInfo file in new DirectoryInfo(this.folder).EnumerateFiles("*", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTimeUtc).ToList()) {
                bool leftOver = file.Extension == ".part" && DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromHours(1);
                total += file.Length;
                if (!leftOver && total <= limitBytes) continue;
                try { file.Delete(); removed++; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            return removed;
        }

        /// <summary>Removes one photo's pictures (retired).</summary>
        public void Remove(string id) {
            for (string? file = this.Find(id, null); file != null; file = this.Find(id, null)) {
                try { File.Delete(file); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return; }
            }
        }
    }
}
