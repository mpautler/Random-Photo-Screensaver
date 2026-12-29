using System.Diagnostics;
using System.Drawing;
using System.Text;
using Newtonsoft.Json.Linq;
using RPS.Tests.Immich;

namespace RPS.Tests.EndToEnd;

/// <summary>The real program with its photos from a (pretend) Immich server: the Photos tab and the slideshow.</summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class ImmichTests
{
    static void Connect(TestDataFolder data, FakeImmich server)
    {
        data.SetSetting("photoSource", "immich");
        new ImmichConnection(server.Url, FakeImmich.Key).Save(Path.Combine(data.Folder, ImmichConnection.FileName));
    }

    static bool WaitUntil(Func<bool> condition, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition()) { if (watch.Elapsed.TotalSeconds > seconds) return false; Thread.Sleep(100); }
        return true;
    }

    [Fact]
    public void Settings_ConnectChooseAndCount_ThenKeepTheFilter_ButNeverTheKey()
    {
        using var server = new FakeImmich();
        for (int i = 0; i < 9; i++) server.Add($"/library/{i}.jpg", a => { a.Country = i < 4 ? "Italy" : "France"; a.Rating = i; });
        server.AddTag("Travel/Italy");
        using var data = new TestDataFolder();
        using (var window = ConfigWindow.Open(data))
        {
            // Folders at first, as for everyone who had RPS before
            Assert.True(window.Eval<bool>("$('#foldersSection').is(':visible') && !$('#immichSection').is(':visible')"));
            window.Eval<string>("$('#photoSourceImmich').click(); 'ok'");
            window.WaitFor("$('#immichSection').is(':visible') && !$('#foldersSection').is(':visible')");
            // Searching the settings shows matching blocks, but not those of the other source
            window.Eval<string>("$('#search').val('a').trigger('keyup'); $('#search').val('').trigger('keyup'); 'ok'");
            Assert.False(window.Eval<bool>("$('#foldersSection').is(':visible')"));

            window.Eval<string>("$('#immichServer').val('" + server.Url + "'); $('#immichKey').val('nope').trigger('keyup').trigger('change'); $('#immichConnect').click(); 'ok'");
            window.WaitFor("$('#immichResult').text().indexOf('accept the API key') >= 0");
            Assert.Equal(0, window.Eval<int>("$('#immichPermissions .granted, #immichPermissions .missing').length")); // not known

            // A key that lacks some: they are marked, also when it can't be used at all
            string Missing() => window.Eval<string>("$('#immichPermissions .missing').map(function() { return $(this).data('permission'); }).get().join()");
            void Connect() => window.Eval<string>("$('#immichResult').text(''); $('#immichKey').val('" + FakeImmich.Key + "').trigger('keyup').trigger('change'); $('#immichConnect').click(); 'ok'");
            server.Permissions.Remove("asset.view");
            server.Permissions.Remove("face.read");
            Connect();
            window.WaitFor("$('#immichResult').text().indexOf('tick asset.view for it') >= 0");
            Assert.Equal("asset.view,face.read", Missing());
            Assert.Equal(9, window.Eval<int>("$('#immichPermissions .granted').length"));
            server.Permissions.Add("asset.view");
            Connect();
            window.WaitFor("$('#immichResult').text().indexOf('lacks 1 permission') >= 0");
            Assert.Equal("face.read", Missing());
            server.Permissions.Add("face.read");
            Connect();
            window.WaitFor("$('#immichResult').text().indexOf('Connected to Immich 4.0.1') >= 0");
            Assert.Equal("", Missing());
            Assert.False(window.Eval<bool>("$('#immichPermissions').prop('open')")); // all OK: folded away
            Assert.Equal("", window.Eval<string>("$('#immichKey').val()"));
            window.WaitFor("$('#immichCount').text().indexOf('all 9 photos') >= 0");

            // Names from Immich are shown as text, not as HTML
            window.Eval<string>("$('[data-picker=albums] .multiSelectButton').click(); 'ok'");
            window.WaitFor("$('[data-picker=albums] .multiSelectList').text().indexOf('Holiday <b>2020</b>') >= 0");

            window.Eval<string>("$('[data-picker=places] .multiSelectButton').click(); 'ok'");
            window.WaitFor("$('[data-picker=places] .immichOption').length == 2");
            window.Eval<string>("$('[data-picker=places] label:contains(Italy) input').click(); 'ok'");
            window.WaitFor("$('#immichCount').text().indexOf('Shows 4 of 9') >= 0");
            Assert.True(window.Eval<bool>("$('#immichUseFilter').prop('checked')"));
            window.Eval<string>("$('[data-field=rating]').val('2').trigger('change'); 'ok'");
            window.WaitFor("$('#immichCount').text().indexOf('Shows 2 of 9') >= 0");
            // Folders: one per line; the second box leaves out
            window.Eval<string>("$('[data-lines=notFolders]').val('/library/2.jpg\\n\\n/library/7').trigger('input'); 'ok'");
            window.WaitFor("$('#immichCount').text().indexOf('Shows 1 of 9') >= 0");
            window.CloseWithEscape();
        }

        var settings = data.ReadSettings();
        Assert.Equal("immich", settings["photoSource"]);
        var filter = JObject.Parse(settings["immichFilter"]!);
        Assert.Equal("Italy", (string?)filter["countries"]![0]);
        Assert.Equal(2, (int)filter["rating"]!);
        Assert.False(settings.ContainsKey("immichKey"));
        Assert.False(settings.ContainsKey("immichServer"));
        foreach (string file in Directory.GetFiles(data.Folder)) // settings, logs, the connection: nowhere in plain text
            Assert.DoesNotContain(FakeImmich.Key, Encoding.Latin1.GetString(File.ReadAllBytes(file)));

        using (var window = ConfigWindow.Open(data))
        {
            window.WaitFor("$('#immichCount').text().indexOf('Shows 1 of 9') >= 0");
            Assert.Equal("/library/2.jpg|/library/7", window.Eval<string>("$('[data-lines=notFolders]').val().split('\\n').join('|')"));
            Assert.Equal("Italy", window.Eval<string>("$('[data-picker=places] .multiSelectButton .text').text()"));
            Assert.Equal(server.Url, window.Eval<string>("$('#immichServer').val()"));
            Assert.Equal("", window.Eval<string>("$('#immichKey').val()"));
        }
        Assert.Empty(server.Forbidden());
    }

    [Fact]
    public void Slideshow_ShowsRatesAndRetires_AndGoesOnWithoutTheServer()
    {
        using var server = new FakeImmich();
        var colours = new[] { Color.Red, Color.Green, Color.Blue, Color.Orange, Color.Purple, Color.Teal };
        for (int i = 0; i < 6; i++) server.Add($"/library/2020/A & <i>B</i> {i}.jpg", a => a.Colour = colours[i]);
        server.Add("/library/2020/filtered out.jpg", a => a.Favorite = true);
        using var data = new TestDataFolder();
        Connect(data, server);
        data.SetSetting("immichUseFilter", "1");
        data.SetSetting("immichFilter", "{\"folder\":\"A &\"}");
        data.SetSetting("deleteKey", "1");
        data.SetSetting("deleteKeyConfirmation", "0");
        data.SetSetting("showFilenameM1", "1");
        data.SetSetting("timeout", "3600");
        const string shown = "(function() { var i = document.querySelector('#rolodex .card:last-child img') || document.querySelector('#rolodex img'); return decodeURIComponent(i.src); })()";
        using (var window = ConfigWindow.OpenSlideshow(data))
        {
            Assert.True(WaitUntil(() => server.Requests.Count(r => r == "POST /api/search/metadata") >= 2), "index not read");
            string first = window.Eval<string>(shown);
            Assert.Contains(server.Assets, a => first.Contains(a.Id) && a.OriginalPath.Contains("A &")); // a downloaded copy, named by id
            // The name on the slide is text, not HTML
            Assert.Contains("<i>B</i>", window.Eval<string>("$('#filename').text()"));

            // Ctrl+4 rates the photo in Immich
            window.Press(0x34, true);
            Assert.True(WaitUntil(() => server.Assets.Any(a => a.Rating == 4)), "not rated");

            // Delete tags it, on every monitor as none was chosen
            int screens = System.Windows.Forms.Screen.AllScreens.Length;
            window.Press(0x2E);
            Assert.True(WaitUntil(() => server.Assets.Count(a => a.Tags.Count == 1) == screens), "not tagged");
            FakeAsset[] retired = server.Assets.Where(a => a.Tags.Count == 1).ToArray();
            Assert.All(retired, a => Assert.Equal(ImmichTags.Retire, server.Tags[a.Tags.Single()]));

            // Right arrow: never the retired one or one outside the filter, and different ones
            var seen = new HashSet<string>();
            for (int i = 0; i < 12; i++)
            {
                window.Press(0x27);
                Thread.Sleep(700);
                seen.Add(window.Eval<string>(shown));
            }
            Assert.True(seen.Count >= Math.Min(4, 6 - screens - 1), "seen " + seen.Count);
            Assert.DoesNotContain(seen, s => retired.Any(a => s.Contains(a.Id)) || s.Contains(server.Assets[6].Id));

            server.Dispose();
            var offline = new HashSet<string>();
            for (int i = 0; i < 6; i++)
            {
                window.Press(0x27);
                Thread.Sleep(700);
                offline.Add(window.Eval<string>(shown));
            }
            Assert.True(offline.Count >= 2, "stopped without the server");
            window.CloseWithEscape();
        }
        Assert.Empty(server.Forbidden());
        // The history is remembered apart from that of the folders
        var settings = data.ReadSettings();
        Assert.Contains(settings, s => s.Key.StartsWith("immichHistoryM"));
        Assert.DoesNotContain(settings, s => s.Key.StartsWith("historyM"));
        Assert.False(File.Exists(data.StoreFile), "the index of the folders was made");
    }

    [Fact]
    public void Preview_ShowsAPhotoFromImmich()
    {
        // PreviewPhoto itself, since /p needs Windows' dialog (see PreviewTests)
        using var server = new FakeImmich();
        var photo = server.Add("/library/a.jpg", a => a.Colour = Color.Red);
        string folder = Path.Combine(Path.GetTempPath(), "rps-immich-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string store = Path.Combine(folder, "store.sqlite");
            using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + store + ";Pooling=False"))
            {
                c.Open();
                new Microsoft.Data.Sqlite.SqliteCommand("CREATE TABLE FileNodes (id INTEGER PRIMARY KEY, path TEXT); INSERT INTO FileNodes VALUES (1, '" + ImmichPath.For(photo.Id, photo.OriginalPath) + "')", c).ExecuteNonQuery();
            }
            new ImmichConnection(server.Url, FakeImmich.Key).Save(Path.Combine(folder, "c.dat"));
            using var source = new ImmichSource(Path.Combine(folder, "c.dat"), Path.Combine(folder, "cache"));
            using Bitmap? picture = PreviewPhoto.LoadImmich(store, source, new Size(100, 100), false);
            Assert.NotNull(picture);
            Assert.True(picture!.GetPixel(picture.Width / 2, picture.Height / 2).R > 200);
        }
        finally { Directory.Delete(folder, true); }
    }
}
