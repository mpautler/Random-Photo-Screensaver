#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace RPS {
    /// <summary>A request to Immich failed; the message is written for the user.</summary>
    public sealed class ImmichException : Exception {
        public HttpStatusCode? Status { get; }
        /// <summary>The server didn't answer (off, wrong address, no network), as opposed to refusing the request.</summary>
        public bool Unreachable => this.Status == null || (int)this.Status >= 502 && (int)this.Status <= 504;

        /// <summary>What the key may do, if that is the problem.</summary>
        public IReadOnlyList<string>? Granted { get; init; }

        public ImmichException(string message, HttpStatusCode? status = null, Exception? inner = null) : base(message, inner) { this.Status = status; }
    }

    /// <summary>A person, album or tag to choose in the filters.</summary>
    public sealed record ImmichOption(string Id, string Name, long? Count = null);

    /// <summary>One page of search results; <see cref="NextCursor"/> is null on the last page.</summary>
    public sealed record ImmichPage(IReadOnlyList<ImmichAsset> Assets, string? NextCursor);

    /// <summary>Part of a video, as Immich returned it.</summary>
    public sealed record ImmichRange(byte[] Bytes, string ContentType, string? ContentRange, int Status);

    /// <summary>
    /// The Immich calls RPS uses (Immich 3.2 or later, for the search "filter"). There is deliberately no call that
    /// deletes anything: retiring a photo only tags it (see ImmichTags).
    /// The key goes in the x-api-key header. Redirects are followed by hand and only within the server, because
    /// HttpClient would send that header to whatever other host a redirect names.
    /// </summary>
    public sealed class ImmichClient : IDisposable {
        public const int PageSize = 1000;
        readonly HttpClient http;
        readonly Uri root;
        readonly string key;

        public string Server { get; }

        public ImmichClient(string server, string key, HttpMessageHandler? handler = null) {
            this.Server = NormalizeServer(server);
            this.root = new Uri(this.Server + "/api/");
            this.key = key;
            this.http = new HttpClient(handler ?? new SocketsHttpHandler {
                AllowAutoRedirect = false,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            }) { Timeout = Timeout.InfiniteTimeSpan };
        }

        public void Dispose() => this.http.Dispose();

        /// <summary>
        /// The address without a trailing slash or "/api". Throws ArgumentException if it isn't an http(s) address or
        /// holds a user name (those would end up in logs). An address without http:// or https:// gets https://.
        /// </summary>
        public static string NormalizeServer(string? server) {
            string s = (server ?? "").Trim();
            if (s.Length == 0) throw new ArgumentException("Enter the address of your Immich server");
            if (!s.Contains("://")) s = "https://" + s;
            if (!Uri.TryCreate(s, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || uri.Host.Length == 0 || uri.UserInfo.Length > 0) {
                throw new ArgumentException("That isn't a web address, for example https://photos.example.com or http://192.168.1.10:2283");
            }
            string path = uri.AbsolutePath.TrimEnd('/');
            if (path.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) path = path.Substring(0, path.Length - 4);
            // Address copied from the browser while looking at photos
            if (path.Equals("/photos", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/auth/", StringComparison.OrdinalIgnoreCase)) path = "";
            return uri.GetLeftPart(UriPartial.Authority) + path;
        }

        /// <summary>The photo's page in Immich, for the browser.</summary>
        public static string WebPage(string server, string id) => server + "/photos/" + id;

        // ---- server and key ----

        /// <summary>Whether an Immich server answers at the address. The key isn't sent.</summary>
        public async Task<bool> PingAsync(CancellationToken cancel = default) {
            try {
                using var json = await this.JsonAsync(HttpMethod.Get, "server/ping", null, cancel, 6, sendKey: false).ConfigureAwait(false);
                return json.RootElement.ValueKind == JsonValueKind.Object && Str(json.RootElement, "res") == "pong";
            } catch (ImmichException) {
                return false;
            }
        }

        public async Task<string> VersionAsync(CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Get, "server/version", null, cancel, 10, sendKey: false).ConfigureAwait(false);
            JsonElement v = json.RootElement;
            return Num(v, "major") + "." + Num(v, "minor") + "." + Num(v, "patch");
        }

        /// <summary>The permissions of the key ("all" for an unrestricted one).</summary>
        public async Task<IReadOnlyList<string>> PermissionsAsync(CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Get, "api-keys/me", null, cancel, 15).ConfigureAwait(false);
            return json.RootElement.TryGetProperty("permissions", out JsonElement p) && p.ValueKind == JsonValueKind.Array
                ? p.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new List<string>();
        }

        // ---- searching ----

        /// <summary>One page of photos matching the filter, with camera, place and other details if asked for.</summary>
        public Task<ImmichPage> SearchAsync(JsonObject filter, bool details, string? cursor, CancellationToken cancel = default) {
            var body = new JsonObject { ["size"] = PageSize, ["withExif"] = details, ["withPeople"] = details, ["filter"] = filter.DeepClone() };
            if (cursor != null) body["cursor"] = cursor;
            return this.PageAsync("search/metadata", body, cancel);
        }

        /// <summary>One page of photos that look like the text, best matches first.</summary>
        public Task<ImmichPage> SmartSearchAsync(string text, JsonObject filter, int size, string? cursor, CancellationToken cancel = default, bool details = false) {
            var body = new JsonObject { ["query"] = text.Trim(), ["size"] = Math.Clamp(size, 1, PageSize), ["withExif"] = details, ["withPeople"] = details, ["filter"] = filter.DeepClone() };
            if (cursor != null) body["cursor"] = cursor;
            return this.PageAsync("search/smart", body, cancel);
        }

        async Task<ImmichPage> PageAsync(string path, JsonObject body, CancellationToken cancel) {
            using var json = await this.JsonAsync(HttpMethod.Post, path, body, cancel, 90).ConfigureAwait(false);
            if (!json.RootElement.TryGetProperty("assets", out JsonElement assets)) throw new ImmichException("Immich sent an answer RPS doesn't understand");
            string? next = Str(assets, "nextCursor");
            return new ImmichPage(ParseAssets(assets, "items"), string.IsNullOrEmpty(next) ? null : next);
        }

        /// <summary>One photo or video by its id.</summary>
        public async Task<ImmichAsset> AssetAsync(string id, CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Get, "assets/" + Uri.EscapeDataString(id), null, cancel).ConfigureAwait(false);
            return ImmichAsset.Parse(json.RootElement) ?? throw new ImmichException("Immich sent an answer RPS doesn't understand");
        }

        /// <summary>
        /// The faces Immich found in the photo, except of people hidden in Immich. The places are measured on Immich's
        /// upright picture of it. Needs face.read.
        /// </summary>
        public async Task<ImmichFaces?> FacesAsync(string id, CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Get, "faces?id=" + Uri.EscapeDataString(id), null, cancel).ConfigureAwait(false);
            if (json.RootElement.ValueKind != JsonValueKind.Array) return null;
            double ratio = 0;
            var faces = new List<ImmichFace>();
            foreach (JsonElement f in json.RootElement.EnumerateArray()) {
                double width = Num(f, "imageWidth"), height = Num(f, "imageHeight");
                if (width <= 0 || height <= 0) continue;
                bool named = false;
                if (f.TryGetProperty("person", out JsonElement person) && person.ValueKind == JsonValueKind.Object) {
                    if (Bool(person, "isHidden")) continue;
                    named = !string.IsNullOrWhiteSpace(Str(person, "name"));
                }
                double Part(string side, double of) => Math.Clamp(Num(f, side) / of, 0, 1);
                var face = new ImmichFace(Part("boundingBoxX1", width), Part("boundingBoxY1", height), Part("boundingBoxX2", width), Part("boundingBoxY2", height), named);
                if (face.Width <= 0 || face.Height <= 0) continue;
                ratio = width / height;
                faces.Add(face);
            }
            return faces.Count == 0 ? null : new ImmichFaces(ratio, faces);
        }

        /// <summary>Random photos matching the filter, with details.</summary>
        public async Task<IReadOnlyList<ImmichAsset>> RandomAsync(JsonObject filter, int size, CancellationToken cancel = default) {
            var body = new JsonObject { ["size"] = Math.Clamp(size, 1, PageSize), ["withExif"] = true, ["withPeople"] = true, ["filter"] = filter.DeepClone() };
            using var json = await this.JsonAsync(HttpMethod.Post, "search/random", body, cancel, 60).ConfigureAwait(false);
            return json.RootElement.EnumerateArray().Select(ImmichAsset.Parse).Where(a => a != null).Select(a => a!).ToList();
        }

        public async Task<long> CountAsync(JsonObject filter, CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Post, "search/statistics", new JsonObject { ["filter"] = filter.DeepClone() }, cancel, 60).ConfigureAwait(false);
            return Num(json.RootElement, "total");
        }

        // ---- what can be filtered on ----

        /// <summary>People with a name (Immich also lists every face it found but nobody named).</summary>
        public async Task<IReadOnlyList<ImmichOption>> PeopleAsync(CancellationToken cancel = default) {
            var result = new List<ImmichOption>();
            // Named people come first, so stop at the first page without any
            for (int page = 1; page <= 50; page++) {
                using var json = await this.JsonAsync(HttpMethod.Get, "people?withHidden=false&size=1000&page=" + page, null, cancel).ConfigureAwait(false);
                int named = 0;
                if (json.RootElement.TryGetProperty("people", out JsonElement people)) foreach (JsonElement p in people.EnumerateArray()) {
                    string name = (Str(p, "name") ?? "").Trim();
                    if (name.Length == 0) continue;
                    named++;
                    result.Add(new ImmichOption(Str(p, "id") ?? "", name));
                }
                if (named == 0 || !Bool(json.RootElement, "hasNextPage")) break;
            }
            return result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public async Task<IReadOnlyList<ImmichOption>> AlbumsAsync(CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Get, "albums", null, cancel).ConfigureAwait(false);
            return json.RootElement.EnumerateArray().Select(a => new ImmichOption(Str(a, "id") ?? "", Str(a, "albumName") ?? "", Num(a, "assetCount")))
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Tags by their full name ("Travel/Italy").</summary>
        public async Task<IReadOnlyList<ImmichOption>> TagsAsync(CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Get, "tags", null, cancel).ConfigureAwait(false);
            return json.RootElement.EnumerateArray().Select(t => new ImmichOption(Str(t, "id") ?? "", Str(t, "value") ?? Str(t, "name") ?? ""))
                .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Values in use: "country", "state", "city" or "camera-model".</summary>
        public async Task<IReadOnlyList<string>> SuggestionsAsync(string type, CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Get, "search/suggestions?type=" + Uri.EscapeDataString(type), null, cancel).ConfigureAwait(false);
            return json.RootElement.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!)
                .Where(v => v.Trim().Length > 0).OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Number of photos per year, newest first.</summary>
        public async Task<IReadOnlyList<KeyValuePair<int, long>>> YearsAsync(CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Get, "timeline/buckets?visibility=timeline", null, cancel).ConfigureAwait(false);
            var years = new SortedDictionary<int, long>();
            foreach (JsonElement b in json.RootElement.EnumerateArray()) {
                string month = Str(b, "timeBucket") ?? "";
                if (month.Length >= 4 && int.TryParse(month.Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int year)) {
                    years[year] = (years.TryGetValue(year, out long n) ? n : 0) + Num(b, "count");
                }
            }
            return years.Reverse().ToList();
        }

        // ---- changes: a tag or a rating, never the photo itself ----

        /// <summary>The id of the tag, which is created if it doesn't exist.</summary>
        public async Task<string> EnsureTagAsync(string name, CancellationToken cancel = default) {
            using var json = await this.JsonAsync(HttpMethod.Put, "tags", new JsonObject { ["tags"] = new JsonArray(name) }, cancel).ConfigureAwait(false);
            foreach (JsonElement t in json.RootElement.EnumerateArray()) {
                if (string.Equals(Str(t, "value"), name, StringComparison.OrdinalIgnoreCase)) return Str(t, "id") ?? "";
            }
            throw new ImmichException("Immich didn't create the tag " + name);
        }

        public Task TagAsync(string tagId, string assetId, CancellationToken cancel = default) => this.TagChangeAsync(HttpMethod.Put, tagId, assetId, "duplicate", cancel);

        /// <summary>Takes the tag off the photo. (An HTTP DELETE, but of the link between the two only.)</summary>
        public Task UntagAsync(string tagId, string assetId, CancellationToken cancel = default) => this.TagChangeAsync(HttpMethod.Delete, tagId, assetId, "not_found", cancel);

        async Task TagChangeAsync(HttpMethod method, string tagId, string assetId, string alreadyDone, CancellationToken cancel) {
            using var json = await this.JsonAsync(method, "tags/" + Uri.EscapeDataString(tagId) + "/assets", new JsonObject { ["ids"] = new JsonArray(assetId) }, cancel).ConfigureAwait(false);
            // The call succeeds as a whole even when a photo was refused; the reason is in its entry
            foreach (JsonElement r in json.RootElement.EnumerateArray()) {
                if (Bool(r, "success")) continue;
                string error = Str(r, "error") ?? "unknown error";
                if (error != alreadyDone) throw new ImmichException("Immich didn't change the photo's tags (" + error.Replace('_', ' ') + ")");
            }
        }

        /// <summary>Sets the star rating, 1 to 5; 0 clears it.</summary>
        public async Task RateAsync(string assetId, int stars, CancellationToken cancel = default) {
            var body = new JsonObject { ["rating"] = stars <= 0 ? null : JsonValue.Create(Math.Min(stars, 5)) };
            using var json = await this.JsonAsync(HttpMethod.Patch, "assets/" + Uri.EscapeDataString(assetId), body, cancel).ConfigureAwait(false);
        }

        // ---- photos and videos ----

        /// <summary>
        /// Downloads the picture ("preview", "fullsize" or "original") into the stream and returns its content type.
        /// </summary>
        public async Task<string> DownloadAsync(string assetId, string size, Stream destination, CancellationToken cancel = default) {
            string id = Uri.EscapeDataString(assetId);
            string path = size == "original" ? "assets/" + id + "/original" : "assets/" + id + "/thumbnail?size=" + size;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(60));
            using HttpResponseMessage response = await this.SendAsync(HttpMethod.Get, path, null, null, true, limit.Token, cancel).ConfigureAwait(false);
            try {
                await response.Content.CopyToAsync(destination, limit.Token).ConfigureAwait(false);
            } catch (Exception e) when (e is HttpRequestException || e is IOException || e is OperationCanceledException && !cancel.IsCancellationRequested) {
                throw new ImmichException("The photo didn't arrive completely from Immich", null, e);
            }
            return response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        }

        /// <summary>Bytes from..to (inclusive) of a video; fewer if it ends before.</summary>
        public async Task<ImmichRange> VideoAsync(string assetId, long from, long to, CancellationToken cancel = default) {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(60));
            using HttpResponseMessage response = await this.SendAsync(HttpMethod.Get, "assets/" + Uri.EscapeDataString(assetId) + "/video/playback", null, new RangeHeaderValue(from, to), true, limit.Token, cancel).ConfigureAwait(false);
            // A server (or proxy) that ignores the range would send the whole video: too much for a 32-bit program
            if (response.StatusCode != HttpStatusCode.PartialContent && (response.Content.Headers.ContentLength ?? long.MaxValue) > to - from + 1) {
                throw new ImmichException("The server doesn't send videos in parts");
            }
            byte[] bytes;
            try {
                bytes = await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
            } catch (Exception e) when (e is HttpRequestException || e is IOException || e is OperationCanceledException && !cancel.IsCancellationRequested) {
                throw new ImmichException("The video stopped arriving from Immich", null, e);
            }
            return new ImmichRange(bytes, response.Content.Headers.ContentType?.MediaType ?? "video/mp4", response.Content.Headers.ContentRange?.ToString(), (int)response.StatusCode);
        }

        // ---- requests ----

        async Task<JsonDocument> JsonAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancel, int seconds = 30, bool sendKey = true) {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(seconds));
            using HttpResponseMessage response = await this.SendAsync(method, path, body, null, sendKey, limit.Token, cancel).ConfigureAwait(false);
            try {
                using Stream stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
                return await JsonDocument.ParseAsync(stream, default, limit.Token).ConfigureAwait(false);
            } catch (JsonException e) {
                throw new ImmichException("The answer didn't come from Immich; check the address", response.StatusCode, e);
            } catch (Exception e) when (e is HttpRequestException || e is IOException || e is OperationCanceledException && !cancel.IsCancellationRequested) {
                throw new ImmichException("Immich stopped answering", null, e);
            }
        }

        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, JsonObject? body, RangeHeaderValue? range, bool sendKey, CancellationToken limit, CancellationToken cancel) {
            Uri uri = new Uri(this.root, path);
            for (int hop = 0; ; hop++) {
                using var request = new HttpRequestMessage(method, uri);
                request.Headers.Accept.ParseAdd("*/*");
                if (sendKey) request.Headers.TryAddWithoutValidation("x-api-key", this.key);
                if (range != null) request.Headers.Range = range;
                if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                HttpResponseMessage response;
                try {
                    response = await this.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit).ConfigureAwait(false);
                } catch (Exception e) when (e is HttpRequestException || e is IOException) {
                    throw new ImmichException("Can't reach Immich: " + (e.InnerException ?? e).Message, null, e);
                } catch (OperationCanceledException e) when (!cancel.IsCancellationRequested) {
                    throw new ImmichException("Immich didn't answer in time", null, e);
                }
                if (response.IsSuccessStatusCode) return response;
                using (response) {
                    if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location != null) {
                        Uri target = new Uri(uri, response.Headers.Location);
                        if (hop < 3 && method == HttpMethod.Get && SameServer(target, this.root)) {
                            uri = target;
                            continue;
                        }
                        throw new ImmichException("The server sends requests on to " + target.GetLeftPart(UriPartial.Authority) + "; enter that address instead", response.StatusCode);
                    }
                    throw new ImmichException(await ErrorTextAsync(response, limit).ConfigureAwait(false), response.StatusCode);
                }
            }
        }

        static bool SameServer(Uri a, Uri b) => a.Scheme == b.Scheme && a.Port == b.Port && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase);

        static async Task<string> ErrorTextAsync(HttpResponseMessage response, CancellationToken limit) {
            string detail = "";
            try {
                // An error page of a proxy can be long; Immich's own errors are short JSON
                if ((response.Content.Headers.ContentLength ?? 0) < 20000) {
                    using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit).ConfigureAwait(false));
                    if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("message", out JsonElement m)) {
                        detail = m.ValueKind == JsonValueKind.Array ? string.Join("; ", m.EnumerateArray().Select(x => x.ToString())) : m.ToString();
                    }
                }
            } catch (Exception) { }
            switch (response.StatusCode) {
                case HttpStatusCode.Unauthorized: return "Immich didn't accept the API key";
                case HttpStatusCode.Forbidden: return "The API key isn't allowed to do this" + (detail.Length > 0 ? " (" + detail + ")" : "");
                case HttpStatusCode.NotFound: return "Immich doesn't have this (it may have been removed, or the server is older than 3.2)";
                default: return "Immich answered with error " + (int)response.StatusCode + (detail.Length > 0 ? ": " + detail : "");
            }
        }

        static List<ImmichAsset> ParseAssets(JsonElement parent, string name) {
            var list = new List<ImmichAsset>();
            if (parent.TryGetProperty(name, out JsonElement items) && items.ValueKind == JsonValueKind.Array) {
                foreach (JsonElement item in items.EnumerateArray()) {
                    ImmichAsset? asset = ImmichAsset.Parse(item);
                    if (asset != null) list.Add(asset);
                }
            }
            return list;
        }

        internal static string? Str(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;

        internal static long Num(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? (long)d : 0;

        internal static bool Bool(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
    }
}
