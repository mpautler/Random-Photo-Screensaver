using System.IO.Compression;

namespace RPS.Tests.Immich;

/// <summary>RPS Retire: tagged photos go into the zip in their folder, and only when it is certain which file is meant.</summary>
public sealed class RetireRunnerTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "rps-retire-" + Guid.NewGuid().ToString("N"));
    readonly FakeImmich server = new();
    readonly ImmichClient client;
    readonly string retire;

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public RetireRunnerTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "2024"));
        client = new ImmichClient(server.Url, FakeImmich.Key);
        retire = server.AddTag(ImmichTags.Retire);
    }

    public void Dispose()
    {
        client.Dispose();
        server.Dispose();
        foreach (string f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    string Local(string name) => Path.Combine(root, "2024", name);
    const string ZipName = "_retired2026.zip";
    string Zip => Local(ZipName);

    /// <summary>A photo in Immich and its file.</summary>
    FakeAsset Photo(string name, bool tagged = true, string? text = null)
    {
        File.WriteAllText(Local(name), text ?? "content of " + name);
        var asset = server.Add("/mnt/photos/2024/" + name, a => a.Size = new FileInfo(Local(name)).Length);
        if (tagged) asset.Tags.Add(retire);
        return asset;
    }

    Task<IReadOnlyList<RetireReport>> Run(bool apply = true, int year = 2026, string? zipName = null) =>
        new RetireRunner(client, new PathMapper(new[] { new PathMapping("/mnt/photos/", root) }), zipName, apply, year).RunAsync(null, int.MaxValue, Cancel);

    string[] Zipped(string name = ZipName)
    {
        using var zip = ZipFile.OpenRead(Local(name));
        return zip.Entries.Select(e => e.FullName).Order().ToArray();
    }

    void AssertRetired(FakeAsset asset) => Assert.Equal(new[] { server.TagId(ImmichTags.Retired) }, asset.Tags);

    [Fact]
    public async Task WithoutApply_NothingChanges()
    {
        var photo = Photo("a.jpg");
        var r = Assert.Single(await Run(false));
        Assert.Equal(RetireOutcome.Listed, r.Outcome);
        Assert.True(File.Exists(Local("a.jpg")));
        Assert.False(File.Exists(Zip));
        Assert.Equal(new[] { retire }, photo.Tags);
        Assert.DoesNotContain(server.Requests, q => q.StartsWith("PUT") || q.StartsWith("DELETE"));
    }

    [Fact]
    public async Task TaggedPhotos_GoIntoTheZip_OthersStay()
    {
        var a = Photo("a.jpg");
        Photo("b.jpg", tagged: false);
        var c = Photo("c.jpg");
        Assert.All(await Run(), r => Assert.Equal(RetireOutcome.Retired, r.Outcome));
        Assert.Equal(new[] { "a.jpg", "c.jpg" }, Zipped());
        Assert.Equal(new[] { ZipName, "b.jpg" }, Directory.GetFiles(Local("")).Select(Path.GetFileName).Order());
        AssertRetired(a);
        AssertRetired(c);
        Assert.Empty(server.Forbidden());
        Assert.Empty(await Run());
    }

    [Fact]
    public async Task ADifferentFile_AMissingOne_AnUnmappedOne_AndAnUpload_AreLeftAlone()
    {
        var changed = Photo("changed.jpg");
        changed.Size++;
        var unknown = Photo("unknown.jpg");
        unknown.Size = 0;
        var missing = Photo("missing.jpg");
        File.Delete(Local("missing.jpg"));
        var upload = Photo("upload.jpg");
        upload.LibraryId = null;
        var elsewhere = server.Add("/other/x.jpg", x => x.Tags.Add(retire));
        var reports = await Run();
        Assert.Equal(5, reports.Count);
        Assert.All(reports, r => Assert.Equal(RetireOutcome.Skipped, r.Outcome));
        Assert.False(File.Exists(Zip));
        foreach (string f in new[] { "changed.jpg", "unknown.jpg", "upload.jpg" }) Assert.True(File.Exists(Local(f)));
        Assert.All(new[] { changed, unknown, missing, upload, elsewhere }, x => Assert.Equal(new[] { retire }, x.Tags));
    }

    [Fact]
    public async Task ARunThatStoppedBeforeTheTag_IsFinishedByTheNext()
    {
        var photo = Photo("a.jpg");
        Assert.True(Retirer.Retire(Local("a.jpg"), ZipName, Cancel).SourceRemoved);
        Assert.Equal(RetireOutcome.Retired, Assert.Single(await Run()).Outcome);
        Assert.Equal(new[] { "a.jpg" }, Zipped());
        AssertRetired(photo);
    }

    [Fact]
    public async Task AnOriginalThatCantBeRemoved_IsNotAddedToTheZipAgainAndAgain()
    {
        var photo = Photo("a.jpg");
        File.SetAttributes(Local("a.jpg"), FileAttributes.ReadOnly);
        for (int i = 0; i < 3; i++) Assert.Equal(RetireOutcome.Failed, Assert.Single(await Run()).Outcome);
        Assert.Equal(new[] { "a.jpg" }, Zipped());
        Assert.Contains(retire, photo.Tags);
        File.SetAttributes(Local("a.jpg"), FileAttributes.Normal);
        Assert.Equal(RetireOutcome.Retired, Assert.Single(await Run()).Outcome);
        Assert.False(File.Exists(Local("a.jpg")));
        Assert.Equal(new[] { "a.jpg" }, Zipped());
        AssertRetired(photo);
    }

    [Fact]
    public async Task EveryYear_HasItsOwnZip()
    {
        Photo("old.jpg");
        await Run(year: 2026);
        Photo("new.jpg");
        await Run(year: 2027, zipName: "_retired.zip"); // as an earlier setup saved it
        Assert.Equal(new[] { "old.jpg" }, Zipped("_retired2026.zip"));
        Assert.Equal(new[] { "new.jpg" }, Zipped("_retired2027.zip"));
        Assert.Equal(2, Directory.GetFiles(Local("")).Length);
    }

    [Theory]
    [InlineData("_retired2026.zip")]
    [InlineData("_retired.zip")] // from before the year was in the name
    public async Task WhatAnEarlierYearStarted_IsFinishedWithoutASecondCopy(string earlier)
    {
        var untagged = Photo("untagged.jpg");
        Assert.True(Retirer.Retire(Local("untagged.jpg"), earlier, Cancel).SourceRemoved);
        var stuck = Photo("stuck.jpg");
        File.SetAttributes(Local("stuck.jpg"), FileAttributes.ReadOnly);
        Assert.False(Retirer.Retire(Local("stuck.jpg"), earlier, Cancel).SourceRemoved);
        File.SetAttributes(Local("stuck.jpg"), FileAttributes.Normal);

        Assert.All(await Run(year: 2027), r => Assert.Equal(RetireOutcome.Retired, r.Outcome));
        Assert.Equal(new[] { earlier }, Directory.GetFiles(Local("")).Select(Path.GetFileName));
        Assert.Equal(new[] { "stuck.jpg", "untagged.jpg" }, Zipped(earlier));
        AssertRetired(untagged);
        AssertRetired(stuck);
    }

    [Theory]
    [InlineData(null, "_retired2027.zip")]
    [InlineData("_retired.zip", "_retired2027.zip")]
    [InlineData("_retired{Year}.zip", "_retired2027.zip")]
    [InlineData("old {year}", "old 2027.zip")]
    [InlineData("archive.zip", "archive.zip")] // a name that was chosen stays
    public void ZipNames(string? saved, string expected) => Assert.Equal(expected, YearlyZip.Name(saved, 2027));

    [Fact]
    public async Task AFileInUse_IsNotTouched()
    {
        var photo = Photo("a.jpg");
        using (new FileStream(Local("a.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(RetireOutcome.Failed, Assert.Single(await Run()).Outcome);
        }
        Assert.False(File.Exists(Zip));
        Assert.Equal(new[] { retire }, photo.Tags);
    }

    [Fact]
    public async Task ALivePhoto_GoesWithItsVideo_ButImmichsOwnCopyIsLeft()
    {
        var pair = Photo("live.heic");
        pair.LiveVideoId = Photo("live.mov", tagged: false).Id;
        var embedded = Photo("motion.jpg");
        embedded.LiveVideoId = server.Add("/data/encoded-video/x/motion.mp4", v => { v.Visibility = "hidden"; v.LibraryId = null; }).Id;
        Assert.All(await Run(), r => Assert.Equal(RetireOutcome.Retired, r.Outcome));
        Assert.Equal(new[] { "live.heic", "live.mov", "motion.jpg" }, Zipped());
    }

    [Fact]
    public async Task Sidecars_GoAlong_UnlessAnotherFileUsesThem()
    {
        Photo("a.jpg");
        File.WriteAllText(Local("a.jpg.xmp"), "x");
        File.WriteAllText(Local("a.xmp"), "x");
        Photo("b.jpg");
        File.WriteAllText(Local("b.cr2"), "raw");
        File.WriteAllText(Local("b.xmp"), "of the raw file, maybe");
        var runner = new RetireRunner(client, new PathMapper(new[] { new PathMapping("/mnt/photos", root) }), null, true, 2026);
        await runner.RunAsync(null, int.MaxValue, Cancel);
        Assert.Equal(new[] { "a.jpg", "b.jpg" }, Zipped());
        runner.SweepSidecars(runner.Moved, Cancel);
        Assert.Equal(new[] { "a.jpg", "a.jpg.xmp", "a.xmp", "b.jpg" }, Zipped());
        Assert.True(File.Exists(Local("b.xmp")));

        // Immich writes it once more after the tags changed; and a photo put back keeps its own
        File.WriteAllText(Local("a.jpg.xmp"), "y");
        runner.SweepSidecars(runner.Moved, Cancel);
        Assert.False(File.Exists(Local("a.jpg.xmp")));
        File.WriteAllText(Local("a.jpg"), "restored");
        File.WriteAllText(Local("a.jpg.xmp"), "z");
        Assert.Empty(runner.SweepSidecars(runner.Moved, Cancel));
        Assert.True(File.Exists(Local("a.jpg.xmp")));
    }

    [Theory]
    [InlineData("/mnt/photos/2024/a b.jpg", @"D:\p\2024\a b.jpg")]
    [InlineData("/mnt/photos/special/x.jpg", @"E:\s\x.jpg")] // the longer mapping
    [InlineData("/mnt/photos2/x.jpg", null)]
    [InlineData("/MNT/photos/x.jpg", null)] // Linux paths are case sensitive
    [InlineData("/mnt/photos", null)]
    [InlineData("/mnt/photos/../secret.txt", null)]
    [InlineData("/mnt/photos/a.jpg.", null)] // Windows would open a.jpg
    [InlineData("/mnt/photos/a.jpg ", null)]
    [InlineData("/mnt/photos/a.jpg:x", null)]
    [InlineData("/mnt/photos/a?.jpg", null)]
    [InlineData("/mnt/photos//a.jpg", null)]
    public void Paths_AreMapped_OrRefused(string immich, string? expected) =>
        Assert.Equal(expected, new PathMapper(new[] { new PathMapping("/mnt/photos", @"D:\p\"), new PathMapping("/mnt/photos/special/", @"E:\s") }).Map(immich));
}
