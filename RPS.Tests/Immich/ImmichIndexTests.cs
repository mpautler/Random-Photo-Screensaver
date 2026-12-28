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

    [Theory]
    [InlineData("", "/Phones/Tom/|/phones/sue/", 5)]
    [InlineData("/Phones/", "/Phones/Tom/|/Phones/Sue/", 3)]
    [InlineData("/Phones/|/Camera/", "/Tom/", 7)] // Sue 2, Anna 3, Camera 2; Camera/Tom is in both: left out
    [InlineData("/Phones/Tom/|/Phones/Sue/", "", 5)]
    [InlineData("/Camera/", "/Phones/", 2)] // folders apart from each other
    [InlineData("", "/library/", 0)]
    public async Task Folders_ChosenAndLeftOut_ShowAndCountTheSamePhotos(string only, string not, int expected)
    {
        for (int i = 0; i < 3; i++) server.Add($"/library/Phones/Tom/{i}.jpg");
        for (int i = 0; i < 2; i++) server.Add($"/library/Phones/Sue/20{i}/a.jpg");
        for (int i = 0; i < 3; i++) server.Add($"/library/Phones/Anna/{i}.jpg");
        for (int i = 0; i < 2; i++) server.Add($"/library/Camera/{i}.jpg");
        if (not == "/Tom/") server.Add("/library/Camera/Tom/x.jpg");
        string[] Lines(string s) => s.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var filter = new ImmichFilter { Folders = Lines(only), NotFolders = Lines(not) };
        await Update(new ImmichFilter { Favorite = true }); // the index exists; now the filter changes
        await Update(filter);
        db.setFilterSQL(FileDatabase.ImmichMatchSQL);
        Assert.Equal(expected, db.nrImagesFilter());
        Assert.Equal(expected, await ImmichIndexer.CountAsync(source.Client!, filter, null, Cancel));
    }

    [Theory]
    [InlineData(false)] // the filter is there before the index: the first photos come from it too
    [InlineData(true)]
    public async Task OnThisDay_ShowsEarlierYears_OrTheOtherChoicesWhenThereAreNone(bool indexed)
    {
        DateTime noon = DateTime.Today.AddHours(12).ToUniversalTime();
        server.Add("/library/today.jpg", a => a.TakenUtc = noon);
        for (int i = 0; i < 3; i++) server.Add($"/library/other{i}.jpg", a => { a.TakenUtc = noon.AddDays(-100); a.Favorite = i > 0; });
        var filter = new ImmichFilter { DateMode = "day", Favorite = true };
        if (indexed) await Update();
        await Update(filter);
        db.setFilterSQL(FileDatabase.ImmichMatchSQL);
        Assert.Equal(2, db.nrImagesFilter()); // no such day: the favorites

        var memory = server.Add("/library/memory.jpg", a => { a.TakenUtc = noon.AddYears(-2).AddDays(1); a.Favorite = true; a.UpdatedUtc = DateTime.UtcNow; });
        server.Add("/library/too far.jpg", a => { a.TakenUtc = noon.AddYears(-2).AddDays(4); a.Favorite = true; a.UpdatedUtc = DateTime.UtcNow; });
        await Update(filter);
        Assert.Equal(1, db.nrImagesFilter());
        Assert.Equal(memory.Id, ImmichPath.IdOf((string)db.getRandomImage(0)["path"]));
    }

    [Fact]
    public async Task AFilterOnToday_IsAppliedAgain_AfterMidnight()
    {
        server.Add("/library/a.jpg", a => a.TakenUtc = DateTime.Today.AddYears(-1).AddHours(12).ToUniversalTime());
        await Update();
        var day = typeof(FileDatabase).GetField("filterDay", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        db.setFilterSQL(MetadataDates.WithOnThisDay("", 2));
        day.SetValue(db, DateTime.Today.AddDays(-1));
        Assert.Equal(1, db.nrImagesFilter());
        Assert.Equal(DateTime.Today, day.GetValue(db));
        // Other filters stay as they are
        db.setFilterSQL("size > 0");
        day.SetValue(db, DateTime.Today.AddDays(-1));
        Assert.Equal(1, db.nrImagesFilter());
        Assert.NotEqual(DateTime.Today, day.GetValue(db));
    }

    [Fact]
    public async Task FolderList_CountsSubfolders()
    {
        server.Add("/library/Phones/Tom/1.jpg");
        server.Add("/library/Phones/Sue/1.jpg");
        server.Add("/library/Phones/Sue/2020/1.jpg");
        Assert.Empty(FileDatabase.ImmichFoldersFromFile(Path.Combine(folder, "none.sqlite")));
        await Update();
        Assert.Equal(new[] { "/library/ 3", "/library/Phones/ 3", "/library/Phones/Sue/ 2", "/library/Phones/Sue/2020/ 1", "/library/Phones/Tom/ 1" },
            FileDatabase.ImmichFoldersFromFile(FileDatabase.StorePath(true)).Select(f => f.Key + " " + f.Value));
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
    public async Task PeoplePlacesAndFavorites_AreKept_WithoutHiddenOrUnnamedPeople()
    {
        server.Add("/library/a.jpg", a => { a.People.AddRange(new[] { "Emma", "", "-Stranger", "Jack" }); a.City = "St. Louis"; a.State = "Missouri"; a.Favorite = true; });
        server.Add("/library/b.jpg");
        await Update();
        string[] items = { "people", "cityState", "favorite" };
        Dictionary<string, string> Shown(int i) => QuickMetadataItems.Values(new MetadataTemplate(db.getMetadataById(db.getIdFromImmichId(server.Assets[i].Id))).metadata, items, null);
        Assert.Equal(new Dictionary<string, string> { ["people"] = "Emma, Jack", ["cityState"] = "St. Louis, Missouri", ["favorite"] = "\u2665" }, Shown(0));
        Assert.Empty(Shown(1));
    }

    [Fact]
    public async Task AnIndexFromBeforeTheNames_IsReadInFullOnce()
    {
        server.Add("/library/a.jpg", a => a.People.Add("Emma"));
        server.Add("/library/newer.jpg", a => a.UpdatedUtc = DateTime.UtcNow.AddHours(-1)); // the newest change is always read again
        await Update();
        long id = db.getIdFromImmichId(server.Assets[0].Id);
        db.updateMetadataText(id, "Model\tX");
        await Update(); // nothing changed in Immich: not read again
        Assert.DoesNotContain("Emma", db.getMetadataById(id));
        db.setImmichState("details", "");
        await Update();
        Assert.Contains("PersonInImage\tEmma", db.getMetadataById(id));
        Assert.Equal(id, db.getIdFromImmichId(server.Assets[0].Id));
    }

    [Fact]
    public async Task PathAndFilename_IsByFolderAndName_NotByImmichsId()
    {
        var names = new[] { "/library/b/1.jpg", "/library/a/2.jpg", "/library/a/1.jpg", "/library/c/0.jpg" };
        foreach (string name in names) server.Add(name);
        await Update(new ImmichFilter());
        void InOrder()
        {
            DataRow? row = db.getFirstImage("path", new SortOrder("asc"));
            foreach (string name in names.OrderBy(n => n, StringComparer.Ordinal))
            {
                Assert.Equal(server.Assets.Single(a => a.OriginalPath == name).Id, ImmichPath.IdOf((string)row!["path"]));
                row = db.getImageById(Convert.ToInt64(row["id"]), 1, "path", new SortOrder("asc"));
            }
        }
        InOrder();
        db.setFilterSQL("size > 0"); // the filtered list has its own index
        InOrder();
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
