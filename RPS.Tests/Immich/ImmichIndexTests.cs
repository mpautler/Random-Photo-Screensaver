using System.Data;

namespace RPS.Tests.Immich;

/// <summary>Tests that set RPS_DATA_FOLDER for this process: nothing else may run meanwhile.</summary>
[CollectionDefinition("DataFolder", DisableParallelization = true)]
public class DataFolderCollection { }

/// <summary>The photo index kept the same as Immich.</summary>
[Collection("DataFolder")]
public sealed class ImmichIndexTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "rps-immich-" + Guid.NewGuid().ToString("N"));
    readonly string? before = Environment.GetEnvironmentVariable("RPS_DATA_FOLDER");
    readonly FakeImmich server = new();
    readonly ImmichSource source;
    readonly FileDatabase db;

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ImmichIndexTests()
    {
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("RPS_DATA_FOLDER", folder);
        new ImmichConnection(server.Url, FakeImmich.Key).Save(Path.Combine(folder, "c.dat"));
        source = new ImmichSource(Path.Combine(folder, "c.dat"), Path.Combine(folder, "cache"));
        db = new FileDatabase(false, true);
    }

    public void Dispose()
    {
        db.CloseConnections();
        source.Dispose();
        server.Dispose();
        Environment.SetEnvironmentVariable("RPS_DATA_FOLDER", before);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    Task Update(ImmichFilter? filter = null) => new ImmichIndexer(source, db, null).RunAsync(filter, Cancel);

    HashSet<string> Indexed() => db.immichIds().Keys.ToHashSet();

    [Fact]
    public async Task FirstTime_ReadsEverythingShownInImmich()
    {
        server.PageSize = 7;
        for (int i = 0; i < 30; i++) server.Add($"/library/{i}.jpg");
        server.Add("/library/off.jpg", a => a.Offline = true);
        server.Add("/library/trash.jpg", a => a.Trashed = true);
        server.Add("/library/live.mp4", a => a.Visibility = "hidden");
        string retire = server.AddTag(ImmichTags.Retire);
        server.Add("/library/retired.jpg", a => a.Tags.Add(retire));
        await Update();
        Assert.Equal(server.Assets.Take(30).Select(a => a.Id).ToHashSet(), Indexed());
        Assert.Equal(30, db.nrImagesInDB());

        DataRow row = db.getImageById(db.getIdFromImmichId(server.Assets[3].Id), 0);
        Assert.Equal(ImmichPath.For(server.Assets[3].Id, "/library/3.jpg"), row["path"]);
        Assert.Equal("/library/", row["parentpath"]);
        Assert.Contains("ImageSize\t640x480", db.getMetadataById(Convert.ToInt64(row["id"])));
        Assert.True(File.Exists(Path.Combine(folder, "immich-store.sqlite")));
        Assert.False(File.Exists(Path.Combine(folder, "store.sqlite")), "the index of the folders isn't touched");
        Assert.Empty(server.Forbidden());
    }

    [Fact]
    public async Task Later_OnlyChangesAreRead_AndPhotosKeepTheirIndexId()
    {
        for (int i = 0; i < 20; i++) server.Add($"/library/{i}.jpg");
        await Update();
        long id = db.getIdFromImmichId(server.Assets[5].Id);

        server.Assets[5].OriginalPath = "/library/renamed.jpg";
        server.Assets[6].Trashed = true;
        server.Assets[7].Visibility = "archive";
        foreach (int i in new[] { 5, 6, 7 }) server.Assets[i].UpdatedUtc = DateTime.UtcNow;
        var added = server.Add("/library/new.jpg", a => a.UpdatedUtc = DateTime.UtcNow);
        string retire = server.AddTag(ImmichTags.Retire);
        server.Assets[8].Tags.Add(retire); // tagging may not change "updated"
        await Update();

        Assert.Equal(id, db.getIdFromImmichId(server.Assets[5].Id));
        Assert.EndsWith("renamed.jpg", (string)db.getImageById(id, 0)["path"]);
        var ids = Indexed();
        Assert.Contains(added.Id, ids);
        foreach (int i in new[] { 6, 7, 8 }) Assert.DoesNotContain(server.Assets[i].Id, ids);

        // The tag was taken off again: back, although "updated" didn't change (the numbers differ, so all is read)
        server.Assets[8].Tags.Clear();
        await Update();
        Assert.Contains(server.Assets[8].Id, Indexed());
    }

    [Fact]
    public async Task ServerOff_OrSuddenlyEmpty_KeepsTheIndex()
    {
        for (int i = 0; i < 5; i++) server.Add($"/library/{i}.jpg");
        await Update();
        foreach (var a in server.Assets) a.Offline = true; // the drive isn't mounted; "updated" unchanged
        await Update();
        Assert.Equal(5, db.nrImagesInDB());
        server.FailWith = 503;
        Assert.True((await Assert.ThrowsAsync<ImmichException>(() => Update())).Unreachable);
        Assert.Equal(5, db.nrImagesInDB());
        Assert.True(source.Offline);
    }

    [Fact]
    public async Task AFilter_ShowsOnlyMatchingPhotos_AlsoWithTheServerOff()
    {
        for (int i = 0; i < 12; i++) server.Add($"/library/{i}.jpg", a => a.Country = i % 3 == 0 ? "Italy" : "France");
        var filter = new ImmichFilter { Countries = new[] { "Italy" } };
        await Update(filter);
        db.setFilterSQL(FileDatabase.ImmichMatchSQL);
        Assert.Equal(12, db.nrImagesInDB());
        Assert.Equal(4, db.nrImagesFilter());
        await Update(new ImmichFilter { Countries = new[] { "France" }, Rating = 0 });
        Assert.Equal(8, db.nrImagesFilter());

        server.Dispose();
        var seen = new HashSet<string>();
        for (int i = 0; i < 100; i++) seen.Add((string)db.getRandomImage(0)["path"]);
        Assert.Equal(8, seen.Count);
        Assert.All(seen, p => Assert.Contains(server.Assets, a => a.Id == ImmichPath.IdOf(p) && a.Country == "France"));
    }

    [Fact]
    public async Task APhotoRemovedFromTheIndex_IsAlsoGoneFromTheFilteredList()
    {
        for (int i = 0; i < 4; i++) server.Add($"/library/{i}.jpg", a => a.Favorite = true);
        await Update(new ImmichFilter { Favorite = true });
        db.setFilterSQL(FileDatabase.ImmichMatchSQL);
        long id = db.getIdFromImmichId(server.Assets[0].Id);
        Assert.True(db.imageExists(id));
        db.deleteFromDB(id);
        Assert.False(db.imageExists(id));
        Assert.Equal(3, db.nrImagesFilter());
    }

    [Fact]
    public async Task ARating_ShowsInTheMetadata()
    {
        server.Add("/library/a.jpg", a => a.Rating = 2);
        await Update();
        long id = db.getIdFromImmichId(server.Assets[0].Id);
        Assert.Contains("Rating\t2", db.getMetadataById(id));
        db.updateMetadataText(id, ImmichAsset.WithRating(db.getMetadataById(id), 5));
        Assert.Contains("Rating\t5", db.getMetadataById(id));
        Assert.DoesNotContain("Rating\t2", db.getMetadataById(id));
    }
}
