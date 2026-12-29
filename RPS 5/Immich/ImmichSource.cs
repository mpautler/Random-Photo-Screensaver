#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace RPS {
    /// <summary>
    /// The Immich server as the photo source of this process: the connection, the downloaded pictures, and whether the
    /// server could be reached last time (so an unreachable one doesn't hold up every slide).
    /// </summary>
    public sealed class ImmichSource : IDisposable {
        /// <summary>Setting "photoSource": "folders" (default) or "immich".</summary>
        public const string Setting = "photoSource";
        public const string SettingValue = "immich";
        static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(60);

        public static string DefaultConnectionFile => Constants.getUserCacheFolder(ImmichConnection.FileName);

        readonly string connectionFile;
        volatile ImmichClient? client;
        long offlineUntilTicks;
        readonly ConcurrentDictionary<string, ImmichFaces?> faces = new ConcurrentDictionary<string, ImmichFaces?>();
        /// <summary>The key may not read faces, so don't ask for every photo.</summary>
        volatile bool facesRefused;

        public ImmichMedia Media { get; }
        /// <summary>The last problem with the server, for messages; null when it works.</summary>
        public string? Problem { get; private set; }

        public ImmichSource() : this(DefaultConnectionFile, Constants.getUserCacheFolder("immich-cache")) { }

        public ImmichSource(string connectionFile, string cacheFolder) {
            this.connectionFile = connectionFile;
            this.Media = new ImmichMedia(cacheFolder);
            this.Reload();
        }

        /// <summary>Reads the saved connection (again, after it was changed in the settings).</summary>
        public void Reload() {
            // The old client isn't disposed: a photo or video may still be loading with it
            ImmichConnection? connection = ImmichConnection.Load(this.connectionFile);
            ImmichClient? created = null;
            try { if (connection != null) created = new ImmichClient(connection.Server, connection.Key); } catch (ArgumentException) { }
            this.client = created;
            this.faces.Clear();
            this.facesRefused = false;
            this.Problem = created == null ? "Immich isn't connected yet" : null;
            Interlocked.Exchange(ref this.offlineUntilTicks, 0);
        }

        public ImmichClient? Client => this.client;
        public string? Server => this.client?.Server;
        /// <summary>The server didn't answer in the last minute.</summary>
        public bool Offline => DateTime.UtcNow.Ticks < Interlocked.Read(ref this.offlineUntilTicks);

        /// <summary>Notes how a request went.</summary>
        public void Note(ImmichException? problem) {
            this.Problem = problem?.Message;
            Interlocked.Exchange(ref this.offlineUntilTicks, problem != null && problem.Unreachable ? (DateTime.UtcNow + RetryAfter).Ticks : 0);
        }

        ImmichClient Require() => this.client ?? throw new ImmichException("Immich isn't connected yet");

        /// <summary>Runs a request and notes how it went.</summary>
        public async Task<T> TryAsync<T>(Func<ImmichClient, Task<T>> request) {
            ImmichClient c = this.Require();
            try {
                T result = await request(c).ConfigureAwait(false);
                this.Note(null);
                return result;
            } catch (ImmichException e) {
                this.Note(e);
                throw;
            }
        }

        /// <summary>The local file with the picture of an index path (see ImmichPath).</summary>
        public async Task<string> GetImageAsync(string path, bool full, CancellationToken cancel = default) {
            string id = ImmichPath.IdOf(path) ?? throw new ArgumentException("Not an Immich path", nameof(path));
            string extension = System.IO.Path.GetExtension(path);
            if (this.Offline || this.client == null) return await this.Media.GetAsync(null, id, extension, full, cancel).ConfigureAwait(false);
            string? before = this.Media.Find(id, null);
            try {
                string file = await this.Media.GetAsync(this.client, id, extension, full, cancel).ConfigureAwait(false);
                if (before == null) this.Note(null); // downloaded, so the server works
                return file;
            } catch (ImmichException) {
                // GetAsync's own message is general; ask the server what is wrong
                try {
                    await this.TryAsync(c => c.PermissionsAsync(cancel)).ConfigureAwait(false);
                } catch (ImmichException problem) {
                    throw new ImmichException(problem.Message, problem.Status, problem);
                }
                throw;
            }
        }

        /// <summary>
        /// The faces in the photo of an index path; null without any, or if Immich doesn't say (soon enough): the slide
        /// goes on without them.
        /// </summary>
        public async Task<ImmichFaces?> GetFacesAsync(string path) {
            string? id = ImmichPath.IdOf(path);
            if (id == null) return null;
            if (this.faces.TryGetValue(id, out ImmichFaces? known)) return known;
            ImmichClient? c = this.client;
            if (c == null || this.facesRefused || this.Offline) return null;
            try {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                ImmichFaces? found = await c.FacesAsync(id, limit.Token).ConfigureAwait(false);
                if (this.faces.Count > 5000) this.faces.Clear();
                this.faces[id] = found;
                return found;
            } catch (ImmichException e) {
                if (e.Status == HttpStatusCode.Forbidden) this.facesRefused = true;
                return null;
            } catch (OperationCanceledException) {
                return null;
            }
        }

        public Task<ImmichRange> GetVideoAsync(string id, long from, long to) => this.TryAsync(c => c.VideoAsync(id, from, to));

        /// <summary>
        /// Tags the photo to be retired; the RPS Retire utility moves the original into the zip later. Nothing is
        /// deleted in Immich or on disk by this.
        /// </summary>
        public async Task RetireAsync(string id, CancellationToken cancel = default) {
            await this.TryAsync(async c => {
                string tag = await c.EnsureTagAsync(ImmichTags.Retire, cancel).ConfigureAwait(false);
                await c.TagAsync(tag, id, cancel).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
            this.Media.Remove(id);
        }

        public Task RateAsync(string id, int stars, CancellationToken cancel = default) => this.TryAsync(async c => { await c.RateAsync(id, stars, cancel).ConfigureAwait(false); return true; });

        /// <summary>
        /// What RPS uses, in the order of the API key page in Immich (not alphabetical), so the two can be compared from
        /// top to bottom. The settings page (config.html) lists the same with what each is for.
        /// </summary>
        public static readonly IReadOnlyList<string> Permissions = new[] {
            "asset.read", "asset.update", "asset.statistics", "asset.view", "asset.download",
            "album.read",
            "face.read",
            "person.read",
            "tag.create", "tag.read", "tag.asset",
        };

        /// <summary>The permissions RPS uses that the key doesn't have. Empty when everything works.</summary>
        public static IReadOnlyList<string> MissingPermissions(IReadOnlyCollection<string> granted) =>
            granted.Contains("all") ? System.Array.Empty<string>() : Permissions.Where(p => !granted.Contains(p)).ToList();

        static readonly string[] Needed = { "asset.read", "asset.view" };

        /// <summary>Without these there is nothing to show.</summary>
        public static bool Usable(IReadOnlyCollection<string> granted) => !MissingPermissions(granted).Intersect(Needed).Any();

        /// <summary>
        /// Tries the address and key. The key is only sent once an Immich server has answered at the address. An
        /// address typed without http(s):// is tried with https first. Throws ImmichException or ArgumentException.
        /// </summary>
        public static async Task<(ImmichConnection connection, string version, IReadOnlyList<string> permissions)> TestAsync(string address, string key, CancellationToken cancel = default) {
            key = (key ?? "").Trim();
            string server = ImmichClient.NormalizeServer(address);
            if (key.Length == 0) throw new ArgumentException("Paste an API key from Immich (Account settings, API keys)");
            if (key.Any(ch => ch <= ' ' || ch > '~')) throw new ArgumentException("That isn't an API key: it has spaces or other characters a key doesn't have");
            var candidates = new List<string> { server };
            if (!address.Contains("://")) candidates.Add("http://" + server.Substring("https://".Length));
            foreach (string candidate in candidates) {
                using var c = new ImmichClient(candidate, key);
                if (!await c.PingAsync(cancel).ConfigureAwait(false)) continue;
                IReadOnlyList<string> permissions = await c.PermissionsAsync(cancel).ConfigureAwait(false);
                if (!Usable(permissions)) {
                    throw new ImmichException("This API key can't show photos yet. In Immich, tick " + string.Join(" and ", MissingPermissions(permissions).Intersect(Needed)) + " for it and save, then click Connect again.", HttpStatusCode.Forbidden) { Granted = permissions };
                }
                return (new ImmichConnection(candidate, key), await c.VersionAsync(cancel).ConfigureAwait(false), permissions);
            }
            throw new ImmichException("No Immich server answers at " + server);
        }

        public void Dispose() => this.client?.Dispose();
    }
}
