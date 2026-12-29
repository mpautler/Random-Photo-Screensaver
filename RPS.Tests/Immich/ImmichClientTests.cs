using System.Net;
using System.Text;

namespace RPS.Tests.Immich;

/// <summary>The connection to Immich: addresses, the API key, errors, the picture cache and the stored key.</summary>
public class ImmichClientTests
{
    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    static string TempFolder() => Path.Combine(Path.GetTempPath(), "rps-immich-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("https://photos.example.com/", "https://photos.example.com")]
    [InlineData("photos.example.com", "https://photos.example.com")]
    [InlineData(" http://192.168.1.10:2283/api/ ", "http://192.168.1.10:2283")]
    [InlineData("https://photos.example.com/photos", "https://photos.example.com")]
    [InlineData("https://example.com/immich/api", "https://example.com/immich")]
    public void Address_IsTidied(string typed, string expected) => Assert.Equal(expected, ImmichClient.NormalizeServer(typed));

    [Theory]
    [InlineData("")]
    [InlineData("ftp://example.com")]
    [InlineData("https://user:secret@example.com")]
    [InlineData("https://")]
    [InlineData("file:///c:/x")]
    public void Address_ThatIsNoWebAddress_IsRefused(string typed) => Assert.Throws<ArgumentException>(() => ImmichClient.NormalizeServer(typed));

    [Fact]
    public async Task Connecting_GivesVersionAndPermissions()
    {
        using var server = new FakeImmich();
        var (connection, version, permissions) = await ImmichSource.TestAsync(server.Url, " " + FakeImmich.Key + " ", Cancel);
        Assert.Equal(server.Url, connection.Server);
        Assert.Equal(FakeImmich.Key, connection.Key);
        Assert.Equal("4.0.1", version);
        Assert.Empty(ImmichSource.MissingPermissions(permissions));
        Assert.DoesNotContain(FakeImmich.Key, connection.ToString());
        Assert.Contains("GET /api/server/ping", server.KeylessRequests); // the key isn't sent before Immich answered
    }

    [Fact]
    public async Task Connecting_WithAWrongKey_OrTooFewPermissions_SaysSo()
    {
        using var server = new FakeImmich();
        var e = await Assert.ThrowsAsync<ImmichException>(() => ImmichSource.TestAsync(server.Url, "wrong", Cancel));
        Assert.Equal(HttpStatusCode.Unauthorized, e.Status);
        Assert.DoesNotContain("wrong", e.Message);

        server.Permissions.Remove("asset.view");
        e = await Assert.ThrowsAsync<ImmichException>(() => ImmichSource.TestAsync(server.Url, FakeImmich.Key, Cancel));
        Assert.Contains("asset.view", e.Message);
        Assert.DoesNotContain("asset.read", e.Message); // it has that one
        Assert.Contains("asset.read", e.Granted!);
        Assert.Null((await Assert.ThrowsAsync<ImmichException>(() => ImmichSource.TestAsync(server.Url, "wrong", Cancel))).Granted);
        Assert.Contains("tag.asset", ImmichSource.MissingPermissions(new[] { "asset.read", "asset.view" }));
        Assert.Empty(ImmichSource.MissingPermissions(new[] { "all" }));
    }

    [Fact]
    public void TheSettingsPage_ListsTheSamePermissions_InTheSameOrder()
    {
        string page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "config.html"), System.Text.Encoding.Latin1);
        Assert.Equal(ImmichSource.Permissions, System.Text.RegularExpressions.Regex.Matches(page, "data-permission=\"([^\"]+)\"").Select(m => m.Groups[1].Value));
    }

    [Fact]
    public async Task ARedirectToAnotherServer_IsNotFollowed_SoTheKeyStaysHere()
    {
        using var server = new FakeImmich();
        using var other = new FakeImmich();
        server.Redirect = ("/api/tags", other.Url + "/api/tags");
        using var client = new ImmichClient(server.Url, FakeImmich.Key);
        var e = await Assert.ThrowsAsync<ImmichException>(() => client.TagsAsync(Cancel));
        Assert.Contains(other.Url, e.Message);
        Assert.Empty(other.Requests);
    }

    [Fact]
    public async Task Problems_AreToldApart()
    {
        using var server = new FakeImmich();
        using var client = new ImmichClient(server.Url, FakeImmich.Key);
        server.FailWith = 502;
        Assert.True((await Assert.ThrowsAsync<ImmichException>(() => client.TagsAsync(Cancel))).Unreachable);
        server.FailWith = 200; // a web page where Immich should be
        Assert.False((await Assert.ThrowsAsync<ImmichException>(() => client.TagsAsync(Cancel))).Unreachable);
        server.Dispose();
        Assert.True((await Assert.ThrowsAsync<ImmichException>(() => client.TagsAsync(Cancel))).Unreachable);
    }

    [Fact]
    public async Task Tagging_Untagging_AndRating_TouchOnlyThat()
    {
        using var server = new FakeImmich();
        var photo = server.Add("/library/a.jpg");
        using var client = new ImmichClient(server.Url, FakeImmich.Key);
        string tag = await client.EnsureTagAsync(ImmichTags.Retire, Cancel);
        Assert.Equal(tag, await client.EnsureTagAsync(ImmichTags.Retire, Cancel));
        await client.TagAsync(tag, photo.Id, Cancel);
        await client.TagAsync(tag, photo.Id, Cancel); // twice is fine
        Assert.Contains(tag, photo.Tags);
        await client.UntagAsync(tag, photo.Id, Cancel);
        await client.UntagAsync(tag, photo.Id, Cancel);
        Assert.Empty(photo.Tags);
        await Assert.ThrowsAsync<ImmichException>(() => client.TagAsync(tag, Guid.NewGuid().ToString(), Cancel));
        await client.RateAsync(photo.Id, 4, Cancel);
        Assert.Equal(4, photo.Rating);
        await client.RateAsync(photo.Id, 0, Cancel);
        Assert.Null(photo.Rating);
        Assert.Empty(server.Forbidden());
    }

    [Fact]
    public async Task Video_ComesInParts()
    {
        using var server = new FakeImmich();
        var video = server.Add("/library/a.mp4", a => a.Type = "VIDEO");
        using var client = new ImmichClient(server.Url, FakeImmich.Key);
        ImmichRange part = await client.VideoAsync(video.Id, 1000, 1999, Cancel);
        Assert.Equal(206, part.Status);
        Assert.Equal(server.Video[1000..2000], part.Bytes);
        Assert.Equal("bytes 1000-1999/5000", part.ContentRange);
    }

    [Fact]
    public async Task Pictures_AreKept_AndShownWhileTheServerIsOff()
    {
        string folder = TempFolder();
        try
        {
            using var server = new FakeImmich();
            var seen = server.Add("/library/a.heic");
            var unseen = server.Add("/library/b.jpg");
            new ImmichConnection(server.Url, FakeImmich.Key).Save(Path.Combine(folder, "c.dat"));
            using var source = new ImmichSource(Path.Combine(folder, "c.dat"), Path.Combine(folder, "cache"));
            string path = ImmichPath.For(seen.Id, seen.OriginalPath);
            string file = await source.GetImageAsync(path, false, Cancel);
            Assert.EndsWith(".jpg", file);
            int before = server.Requests.Count;
            Assert.Equal(file, await source.GetImageAsync(path, false, Cancel));
            Assert.Equal(before, server.Requests.Count); // not downloaded again

            server.Dispose();
            var e = await Assert.ThrowsAsync<ImmichException>(() => source.GetImageAsync(ImmichPath.For(unseen.Id, unseen.OriginalPath), false, Cancel));
            Assert.True(e.Unreachable);
            Assert.True(source.Offline);
            Assert.Equal(file, await source.GetImageAsync(path, true, Cancel)); // the preview rather than nothing

            Assert.Equal(1, source.Media.Prune(0));
            Assert.Empty(source.Media.CachedIds());
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task APhotoGoneFromImmich_IsReportedAsGone_NotAsAServerProblem()
    {
        string folder = TempFolder();
        try
        {
            using var server = new FakeImmich();
            new ImmichConnection(server.Url, FakeImmich.Key).Save(Path.Combine(folder, "c.dat"));
            using var source = new ImmichSource(Path.Combine(folder, "c.dat"), Path.Combine(folder, "cache"));
            var e = await Assert.ThrowsAsync<ImmichException>(() => source.GetImageAsync(ImmichPath.For(Guid.NewGuid().ToString(), "/a.jpg"), false, Cancel));
            Assert.Equal(HttpStatusCode.BadRequest, e.Status);
            Assert.False(source.Offline);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void TheKey_IsEncryptedOnDisk()
    {
        string folder = TempFolder(), file = Path.Combine(folder, "c.dat");
        try
        {
            Assert.Null(ImmichConnection.Load(file));
            new ImmichConnection("https://photos.example.com", "very-secret-key").Save(file);
            string raw = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            Assert.DoesNotContain("very-secret-key", raw);
            Assert.DoesNotContain("photos.example.com", raw);
            Assert.Equal(new ImmichConnection("https://photos.example.com", "very-secret-key"), ImmichConnection.Load(file));
            File.WriteAllBytes(file, new byte[] { 1, 2, 3 });
            Assert.Null(ImmichConnection.Load(file));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Paths_CarryTheId_AndShowImmichsOwnPath()
    {
        string id = Guid.NewGuid().ToString(), path = ImmichPath.For(id, "/library/2024/IMG 1.jpg");
        Assert.True(ImmichPath.Is(path));
        Assert.Equal(id, ImmichPath.IdOf(path));
        Assert.Equal("/library/2024/IMG 1.jpg", ImmichPath.Display(path));
        Assert.False(ImmichPath.Is(@"C:\photos\a.jpg"));
        Assert.False(ImmichPath.Is("immich:/not-an-id/a.jpg"));
        Assert.Equal(@"C:\photos\a.jpg", ImmichPath.Display(@"C:\photos\a.jpg"));
    }
}
