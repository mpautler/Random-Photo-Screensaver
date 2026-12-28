using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RPS.Tests.Immich;

public sealed class FakeAsset
{
    public string Id = Guid.NewGuid().ToString();
    public string OriginalPath = "/library/photo.jpg";
    public string Type = "IMAGE";
    public string Visibility = "timeline";
    public bool Offline, Trashed, Favorite;
    public string? LibraryId = "11111111-1111-4111-8111-111111111111";
    public string? LiveVideoId;
    public DateTime TakenUtc = new(2020, 6, 15, 12, 0, 0, DateTimeKind.Utc);
    public DateTime UpdatedUtc = DateTime.UtcNow.AddDays(-1);
    public long Size = 1000;
    public int? Rating;
    public string? Country, State, City, Camera;
    /// <summary>Names of the people in the photo; "-" before the name: hidden in Immich, "": not named.</summary>
    public List<string> People = new();
    /// <summary>Faces in pixels of the 640 x 480 photo, with a name as in <see cref="People"/>.</summary>
    public List<(int x1, int y1, int x2, int y2, string name)> Faces = new();
    public Color Colour = Color.SteelBlue;
    public HashSet<string> Tags = new();
}

/// <summary>
/// Enough of an Immich server for the tests, on localhost and in memory: searching with the "filter" of Immich 3.2+,
/// tags, ratings, previews and video ranges. It refuses anything else, so a call RPS shouldn't make fails the test, and
/// it writes down every request.
/// </summary>
public sealed class FakeImmich : IDisposable
{
    public const string Key = "test-key";
    readonly HttpListener listener = new();
    readonly object gate = new();

    public string Url { get; }
    public List<FakeAsset> Assets { get; } = new();
    public Dictionary<string, string> Tags { get; } = new(); // id, name
    public List<string> Permissions { get; } = new() { "asset.read", "asset.view", "asset.download", "asset.statistics", "asset.update", "album.read", "person.read", "tag.read", "tag.create", "tag.asset", "face.read" };
    public ConcurrentQueue<string> Requests { get; } = new();
    public ConcurrentQueue<string> KeylessRequests { get; } = new();
    public byte[] Video { get; } = Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray();
    public int PageSize = 1000;
    /// <summary>Answer every request with this status (as if the server, or the proxy before it, has a problem).</summary>
    public int? FailWith;
    /// <summary>Send GET requests for this path on to another address.</summary>
    public (string path, string to)? Redirect;

    public FakeImmich()
    {
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        int port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        Url = "http://localhost:" + port;
        listener.Prefixes.Add(Url + "/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }
                _ = Task.Run(() => Handle(context));
            }
        });
    }

    public FakeAsset Add(FakeAsset asset)
    {
        lock (gate) Assets.Add(asset);
        return asset;
    }

    public FakeAsset Add(string path, Action<FakeAsset>? change = null)
    {
        var a = new FakeAsset { OriginalPath = path };
        change?.Invoke(a);
        return Add(a);
    }

    public string TagId(string name) => Tags.First(t => t.Value == name).Key;

    public string AddTag(string name)
    {
        lock (gate)
        {
            string id = Guid.NewGuid().ToString();
            Tags[id] = name;
            return id;
        }
    }

    public void Dispose() => listener.Close();

    void Handle(HttpListenerContext context)
    {
        HttpListenerRequest request = context.Request;
        string path = request.Url!.AbsolutePath, call = request.HttpMethod + " " + path;
        Requests.Enqueue(call);
        try
        {
            if (FailWith != null) { Text(context, FailWith.Value, "<html>gateway</html>", "text/html"); return; }
            if (Redirect != null && path == Redirect.Value.path) { context.Response.StatusCode = 302; context.Response.RedirectLocation = Redirect.Value.to; return; }
            if (!path.StartsWith("/api/")) { Text(context, 200, "<html>web page</html>", "text/html"); return; }
            path = path.Substring(4);
            string? key = request.Headers["x-api-key"];
            if (key == null) KeylessRequests.Enqueue(call);
            if (path is "/server/ping") { Json(context, new { res = "pong" }); return; }
            if (path is "/server/version") { Json(context, new { major = 4, minor = 0, patch = 1 }); return; }
            if (key != Key) { Json(context, new { message = "Invalid API key" }, 401); return; }
            JsonNode? body = request.HasEntityBody ? JsonNode.Parse(new StreamReader(request.InputStream, Encoding.UTF8).ReadToEnd()) : null;
            lock (gate) Answer(context, request, path, body);
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException) { }
        catch (Exception e) { try { Json(context, new { message = e.ToString() }, 500); } catch (Exception) { } }
        finally { try { context.Response.Close(); } catch (Exception) { } }
    }

    void Answer(HttpListenerContext context, HttpListenerRequest request, string path, JsonNode? body)
    {
        string[] parts = path.Trim('/').Split('/');
        switch (request.HttpMethod + " " + parts[0])
        {
            case "GET api-keys": Json(context, new { permissions = Permissions }); return;
            case "GET people": Json(context, new { people = new[] { new { id = "22222222-2222-4222-8222-222222222222", name = "Anna" }, new { id = "33333333-3333-4333-8333-333333333333", name = "" } }, hasNextPage = false }); return;
            case "GET faces":
                if (!Permissions.Contains("face.read")) { Json(context, new { message = "Missing required permission: face.read" }, 403); return; }
                Json(context, Assets.First(a => a.Id == request.QueryString["id"]).Faces.Select(f => new
                {
                    id = Guid.NewGuid(), imageWidth = 640, imageHeight = 480, boundingBoxX1 = f.x1, boundingBoxY1 = f.y1, boundingBoxX2 = f.x2, boundingBoxY2 = f.y2,
                    person = f.name == "" ? null : new { id = "p-" + f.name, name = f.name.TrimStart('-'), isHidden = f.name.StartsWith('-') },
                }));
                return;
            case "GET albums": Json(context, new[] { new { id = "44444444-4444-4444-8444-444444444444", albumName = "Holiday <b>2020</b>", assetCount = 2 } }); return;
            case "GET tags": Json(context, Tags.Select(t => new { id = t.Key, name = t.Value.Split('/').Last(), value = t.Value })); return;
            case "GET timeline": Json(context, Assets.Where(Shown).GroupBy(a => a.TakenUtc.ToString("yyyy-MM-01", CultureInfo.InvariantCulture)).Select(g => new { timeBucket = g.Key, count = g.Count() })); return;
            case "PUT tags" when parts.Length == 1:
                Json(context, body!["tags"]!.AsArray().Select(n =>
                {
                    string name = n!.GetValue<string>();
                    string id = Tags.FirstOrDefault(t => t.Value == name).Key ?? AddTag(name);
                    return new { id, name = name.Split('/').Last(), value = name };
                }).ToList());
                return;
            case "PUT tags" or "DELETE tags" when parts.Length == 3 && parts[2] == "assets":
                Json(context, body!["ids"]!.AsArray().Select(n =>
                {
                    var asset = Assets.FirstOrDefault(a => a.Id == n!.GetValue<string>());
                    if (asset == null) return (object)new { id = n!.GetValue<string>(), success = false, error = "no_permission" };
                    bool ok = request.HttpMethod == "PUT" ? asset.Tags.Add(parts[1]) : asset.Tags.Remove(parts[1]);
                    return ok ? new { id = asset.Id, success = true } : new { id = asset.Id, success = false, error = request.HttpMethod == "PUT" ? "duplicate" : "not_found" };
                }).ToList());
                return;
            case "GET search" when parts[1] == "suggestions":
                Json(context, request.QueryString["type"] switch
                {
                    "country" => Assets.Select(a => a.Country).Where(c => c != null).Distinct(),
                    "camera-model" => Assets.Select(a => a.Camera).Where(c => c != null).Distinct(),
                    _ => Array.Empty<string>(),
                });
                return;
            case "POST search": Search(context, parts[1], body!); return;
            case "GET assets": case "PATCH assets": Asset(context, request, parts, body); return;
        }
        Json(context, new { message = "Not faked: " + request.HttpMethod + " " + path }, 404);
    }

    static bool Shown(FakeAsset a) => a.Visibility == "timeline" && !a.Offline && !a.Trashed;

    void Search(HttpListenerContext context, string kind, JsonNode body)
    {
        var filter = body["filter"]!.AsObject();
        var found = Assets.Where(a => Matches(a, filter)).ToList();
        if (kind == "statistics") { Json(context, new { total = found.Count }); return; }
        int size = Math.Min(body["size"]!.GetValue<int>(), PageSize);
        if (kind == "random") { Json(context, found.OrderBy(_ => Random.Shared.Next()).Take(size).Select(a => Dto(a, body?["withPeople"]?.GetValue<bool>() == true))); return; }
        int from = int.Parse(body["cursor"]?.GetValue<string>() ?? "0");
        Json(context, new { assets = new { items = found.Skip(from).Take(size).Select(a => Dto(a, body?["withPeople"]?.GetValue<bool>() == true)), nextCursor = from + size < found.Count ? (from + size).ToString() : null } });
    }

    bool Matches(FakeAsset a, JsonObject filter)
    {
        foreach (var (field, node) in filter)
        {
            if (field == "or")
            {
                if (!node!.AsArray().Any(branch => Matches(a, branch!.AsObject()))) return false;
                continue;
            }
            foreach (var (op, value) in node!.AsObject())
            {
                bool ok = (field, op) switch
                {
                    ("visibility", "eq") => a.Visibility == value!.GetValue<string>(),
                    ("isOffline", "eq") => a.Offline == value!.GetValue<bool>(),
                    ("trashedAt", "eq") when value == null => !a.Trashed,
                    ("type", "eq") => a.Type == value!.GetValue<string>(),
                    ("isFavorite", "eq") => a.Favorite == value!.GetValue<bool>(),
                    ("rating", "gte") => a.Rating >= value!.GetValue<int>(),
                    ("country", "in") => a.Country != null && value!.AsArray().Any(v => v!.GetValue<string>() == a.Country),
                    ("model", "in") => a.Camera != null && value!.AsArray().Any(v => v!.GetValue<string>() == a.Camera),
                    ("originalPath", "like") => a.OriginalPath.Contains(value!.GetValue<string>().Replace("\\_", "_").Replace("\\%", "%"), StringComparison.OrdinalIgnoreCase),
                    ("tagIds", "any") => value!.AsArray().Any(v => a.Tags.Contains(v!.GetValue<string>())),
                    ("tagIds", "none") => !value!.AsArray().Any(v => a.Tags.Contains(v!.GetValue<string>())),
                    ("takenAt", "gte") => a.TakenUtc >= Date(value),
                    ("takenAt", "lt") => a.TakenUtc < Date(value),
                    ("updatedAt", "gte") => a.UpdatedUtc >= Date(value),
                    _ => throw new NotSupportedException("filter " + field + " " + op),
                };
                if (!ok) return false;
            }
        }
        return true;
    }

    static DateTime Date(JsonNode? value) => DateTimeOffset.Parse(value!.GetValue<string>(), CultureInfo.InvariantCulture).UtcDateTime;
    static string Date(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    static object Dto(FakeAsset a, bool people = true) => new
    {
        id = a.Id, type = a.Type, originalPath = a.OriginalPath, originalFileName = Path.GetFileName(a.OriginalPath), visibility = a.Visibility,
        isOffline = a.Offline, isTrashed = a.Trashed, isArchived = a.Visibility == "archive", isFavorite = a.Favorite, libraryId = a.LibraryId, livePhotoVideoId = a.LiveVideoId,
        fileCreatedAt = Date(a.TakenUtc), fileModifiedAt = Date(a.TakenUtc), localDateTime = Date(a.TakenUtc), updatedAt = Date(a.UpdatedUtc), width = 640, height = 480,
        duration = a.Type == "VIDEO" ? "12345" : null,
        exifInfo = new { fileSizeInByte = a.Size, rating = a.Rating, country = a.Country, state = a.State, city = a.City, model = a.Camera },
        people = people ? a.People.Select(n => new { id = "p-" + n, name = n.TrimStart('-'), isHidden = n.StartsWith('-') }).ToArray() : null,
    };

    void Asset(HttpListenerContext context, HttpListenerRequest request, string[] parts, JsonNode? body)
    {
        var asset = Assets.FirstOrDefault(a => a.Id == parts[1]);
        if (asset == null) { Json(context, new { message = "Not found or no asset.read access" }, 400); return; }
        if (request.HttpMethod == "PATCH")
        {
            asset.Rating = body!["rating"]?.GetValue<int>();
            asset.UpdatedUtc = DateTime.UtcNow;
            Json(context, Dto(asset));
        }
        else if (parts.Length == 2) Json(context, Dto(asset));
        else if (parts[2] == "thumbnail")
        {
            using var image = new Bitmap(320, 240);
            using (var g = Graphics.FromImage(image)) g.Clear(asset.Colour);
            using var jpeg = new MemoryStream();
            image.Save(jpeg, ImageFormat.Jpeg);
            Bytes(context, 200, jpeg.ToArray(), "image/jpeg");
        }
        else if (parts[2] == "video")
        {
            string[] range = request.Headers["Range"]!.Replace("bytes=", "").Split('-');
            int from = int.Parse(range[0]), to = Math.Min(int.Parse(range[1]), Video.Length - 1);
            context.Response.Headers["Content-Range"] = $"bytes {from}-{to}/{Video.Length}";
            Bytes(context, 206, Video[from..(to + 1)], "video/mp4");
        }
        else Json(context, new { message = "Not faked" }, 404);
    }

    static void Json(HttpListenerContext context, object value, int status = 200) => Text(context, status, JsonSerializer.Serialize(value), "application/json");
    static void Text(HttpListenerContext context, int status, string text, string type) => Bytes(context, status, Encoding.UTF8.GetBytes(text), type);

    static void Bytes(HttpListenerContext context, int status, byte[] bytes, string type)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = type;
        context.Response.ContentLength64 = bytes.Length;
        context.Response.OutputStream.Write(bytes);
    }

    /// <summary>Requests that change or remove something, other than tag links and ratings.</summary>
    public IEnumerable<string> Forbidden() => Requests.Where(r => !r.StartsWith("GET ") && !r.StartsWith("POST /api/search/") && !r.StartsWith("PUT /api/tags")
        && !r.StartsWith("PATCH /api/assets/") && !(r.StartsWith("DELETE /api/tags/") && r.EndsWith("/assets")));
}
