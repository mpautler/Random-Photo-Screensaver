using System.Drawing;
using Newtonsoft.Json.Linq;
using RPS.Tests.Immich;

namespace RPS.Tests.EndToEnd;

/// <summary>The On screen tab and the corners of the slides, in the real program.</summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class OnScreenTests
{
    /// <summary>What a corner of the sample screen shows: lines separated by " / ".</summary>
    static string Sample(ConfigWindow window, string corner) => window.Eval<string>(
        "$('#onScreenSample [data-corner=" + corner + "] .sampleLine').map(function() { return $(this).text(); }).get().filter(function(t) { return t; }).join(' / ')");

    static void Place(ConfigWindow window, string item, string corner) =>
        window.Eval<string>("$('[data-item=" + item + "] select').val('" + corner + "').trigger('change'); 'ok'");

    [Fact]
    public void Settings_ArrangeTheCorners_AndKeepThem()
    {
        using var data = new TestDataFolder();
        data.SetSetting("quickMetadataMode", "items");
        data.SetSetting("quickMetadataItemCamera", "1");
        using (var window = ConfigWindow.Open(data))
        {
            window.Eval<string>("$('#tabs [data-tab=tabOnscreen]').click(); 'ok'");
            Assert.True(window.Eval<bool>("$('#onScreenSample').is(':visible')"));
            // As the slides were before
            Assert.Equal("20 Dec 2024, 6:38 AM | Canon EOS R6 | 1/160 s | f/2.8 | ISO 100 | 24 mm", Sample(window, "bottomRight"));
            Assert.Equal("", Sample(window, "topRight")); // no clock
            Assert.Equal("", window.Eval<string>("$('[data-item=clock] select').val()"));

            Place(window, "clock", "topLeft");
            Assert.True(window.Eval<bool>("$('#currentClockM1').prop('checked')"));
            Place(window, "filename", "");
            Assert.False(window.Eval<bool>("$('#showFilenameM1').prop('checked')"));
            Assert.Equal("14:23:05", Sample(window, "topLeft"));

            Place(window, "people", "topRight");
            Place(window, "yearsAgo", "topRight");
            Assert.Equal("Emma, Jack / 5 years ago", Sample(window, "topRight"));
            window.Eval<string>("$('[data-sample-item=yearsAgo]').click(); $('#onScreenEarlier').click(); 'ok'");
            Assert.Equal("5 years ago / Emma, Jack", Sample(window, "topRight"));
            window.Eval<string>("$('[data-sample-item=people]').click(); $('#onScreenJoin').click(); 'ok'");
            Assert.Equal("5 years ago | Emma, Jack", Sample(window, "topRight"));

            // Taking away the first of a line leaves the rest on one line
            Place(window, "dateTaken", "");
            Assert.Equal("Canon EOS R6 | 1/160 s | f/2.8 | ISO 100 | 24 mm", Sample(window, "bottomRight"));
            window.CloseWithEscape();
        }
        var settings = data.ReadSettings();
        Assert.Equal("current", settings["clockM1"]);
        var saved = JArray.Parse(settings["onScreen"]!);
        Assert.DoesNotContain(saved, e => (string?)e["id"] == "dateTaken");
        using (var window = ConfigWindow.Open(data))
        {
            Assert.Equal("5 years ago | Emma, Jack", Sample(window, "topRight"));
            Assert.Equal("14:23:05", Sample(window, "topLeft"));
            Assert.Equal("Canon EOS R6 | 1/160 s | f/2.8 | ISO 100 | 24 mm", Sample(window, "bottomRight"));
        }
    }

    [Fact]
    public void Slides_ShowTheItemsInTheirCorners_AndTheKeysSwitchThem()
    {
        using var server = new FakeImmich();
        server.Add("/library/2020/a.jpg", a => { a.Colour = Color.Teal; a.People.Add("Emma <b>"); a.City = "St. Louis"; a.State = "Missouri"; a.Camera = "X100"; });
        using var data = new TestDataFolder();
        data.SetSetting("photoSource", "immich");
        new ImmichConnection(server.Url, FakeImmich.Key).Save(Path.Combine(data.Folder, ImmichConnection.FileName));
        data.SetSetting("timeout", "3600");
        data.SetSetting("quickMetadataDateFormat", "date");
        data.SetSetting("onScreen", """
            [{"id":"people","at":"topRight"},{"id":"dateTaken","at":"topRight"},{"id":"title","at":"topRight","join":true},{"id":"cityState","at":"topRight","join":true},
             {"id":"filename","at":"bottomRight"},{"id":"lens","at":"topLeft"},{"id":"clock","at":"topLeft"},{"id":"status","at":"bottomLeft"},{"id":"camera","at":"bottomLeft"}]
            """);
        using var window = ConfigWindow.OpenSlideshow(data);
        string Corner(string id) => window.Eval<string>("$('#" + id + " .line:visible').map(function() { return $(this).children(':visible').text(); }).get().join(' / ')");
        void Becomes(string corner, string text) => window.WaitFor("$('#" + corner + " .line:visible').map(function() { return $(this).children(':visible').text(); }).get().join(' / ') == '" + text + "'");

        // No title and no lens: nothing left of them, not even a separator (the names come with the full index)
        window.WaitFor("$('#topRight').text().indexOf('2020') >= 0");
        window.Press(0x27);
        Becomes("topRight", "Emma <b> / 15 Jun 2020 | St. Louis, Missouri");
        Assert.EndsWith("a.jpg", Corner("bottomRight"));
        Assert.Equal("", Corner("topLeft"));
        Assert.EndsWith("X100", Corner("bottomLeft"));

        window.Press(0x4E); // N: photo details off, the filename stays
        Becomes("topRight", "");
        Assert.EndsWith("a.jpg", Corner("bottomRight"));
        window.Press(0x4E);
        Becomes("topRight", "Emma <b> / 15 Jun 2020 | St. Louis, Missouri");
        window.Press(0x46); // F: filename
        Becomes("bottomRight", "");
        window.Press(0x54); // T: clock
        window.WaitFor("$('#topLeft #clock').is(':visible') && $('#clock').text() != ''");
        window.CloseWithEscape();
    }
}
