using System.Drawing;
using Newtonsoft.Json.Linq;
using RPS.Tests.Immich;

namespace RPS.Tests.EndToEnd;

/// <summary>Collages, and zoom and pan that follows faces, in the real program.</summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class CollageTests
{
    static void Connect(TestDataFolder data, FakeImmich server)
    {
        data.SetSetting("photoSource", "immich");
        new ImmichConnection(server.Url, FakeImmich.Key).Save(Path.Combine(data.Folder, ImmichConnection.FileName));
    }

    [Fact]
    public void Collage_FillsUp_HighlightsAfterAKey_AndLosesARetiredPhoto()
    {
        using var server = new FakeImmich();
        // Random order avoids the photos shown lately on any monitor, at most half of all: enough for several monitors
        for (int i = 0; i < 50; i++) server.Add($"/library/{i}.jpg", a => a.Colour = Color.FromArgb(5 * i, 100, 200 - 4 * i));
        using var data = new TestDataFolder();
        Connect(data, server);
        data.SetSetting("slideStyle", "collage");
        foreach (var (setting, layout, _) in CollagePlan.Layouts) data.SetSetting(setting, layout == "table" ? "1" : "0");
        data.SetSetting("timeout", "3600");
        data.SetSetting("variableTimeout", "0");
        data.SetSetting("deleteKey", "1");
        data.SetSetting("deleteKeyConfirmation", "0");
        using var window = ConfigWindow.OpenSlideshow(data);
        // Although each photo should stay for an hour, the places fill up
        window.WaitFor("$('.collage-table .print').length == 6", 40);
        Assert.Equal(1, window.Eval<int>("$('#rolodex .card').length"));
        Assert.Equal(6, window.Eval<int>("new Set($('.print img').get().map(i => i.src)).size"));
        window.WaitFor("$('.print').get().every(p => { var b = p.getBoundingClientRect(); return b.left >= 0 && b.top >= 0 && b.right <= innerWidth && b.bottom <= innerHeight; })");
        Assert.False(window.Eval<bool>("$('.collage').hasClass('chosen')"));

        window.Press(0x27);
        window.WaitFor("$('.collage').hasClass('chosen')");
        // The new one took the place of another
        window.WaitFor("$('.collage-table .print').length == 6");
        string newest = window.Eval<string>("$('.print.newest img')[0].src");
        window.Press(0x2E);
        window.WaitFor("$('.print img').get().every(i => i.src != " + Newtonsoft.Json.JsonConvert.SerializeObject(newest) + ")");
        Assert.Contains(server.Assets, a => a.Tags.Count == 1 && newest.Contains(a.Id));
        Assert.Empty(server.Forbidden());
    }

    [Fact]
    public void ZoomAndPan_MovesTowardsFaces()
    {
        using var server = new FakeImmich();
        for (int i = 0; i < 3; i++) server.Add($"/library/{i}.jpg", a => a.Faces.Add((40, 40, 100, 120, "Anna")));
        using var data = new TestDataFolder();
        Connect(data, server);
        var effects = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "js", "effects.json")));
        foreach (var e in effects.Descendants().OfType<JObject>().Where(o => o["selected"] != null)) e["selected"] = (string?)e["key"] == "panzoom";
        data.SetSetting("effects", effects.ToString());
        data.SetSetting("timeout", "3600");
        using var window = ConfigWindow.OpenSlideshow(data);
        window.WaitFor("$('.front.wholeScreen').length > 0 && $('.front.wholeScreen').last()[0].getAnimations().length == 1");
        string frames = window.Eval<string>("$('.front').last()[0].getAnimations()[0].effect.getKeyframes().map(k => k.transform).join('|')");
        Assert.Equal(2, frames.Split("translate(").Length - 1);
        // The face on the screen at both ends
        Assert.True(window.Eval<bool>(@"(function() {
            var img = $('.front').last()[0], a = img.getAnimations()[0], good = true;
            a.pause();
            [0, a.effect.getTiming().duration - 1].forEach(function(t) {
                a.currentTime = t;
                var b = img.getBoundingClientRect(), r = img.naturalWidth / img.naturalHeight, w = Math.min(b.width, b.height * r), h = w / r;
                var left = b.left + (b.width - w) / 2 + w * 40 / 640, top = b.top + (b.height - h) / 2 + h * 40 / 480;
                if (left < 0 || top < 0 || left + w * 60 / 640 > innerWidth || top + h * 80 / 480 > innerHeight) good = false;
            });
            return good;
        })()"));
    }

    [Fact]
    public void Settings_ChooseCollageLayouts()
    {
        using var data = new TestDataFolder();
        using (var window = ConfigWindow.Open(data))
        {
            Assert.True(window.Eval<bool>("$('#slideStyleSingle').prop('checked') && $('#collageTable').prop('disabled') && !$('#useTransitions').prop('disabled')"));
            window.Eval<string>("$('#slideStyleCollage').click(); 'ok'");
            window.WaitFor("!$('#collageTable').prop('disabled') && $('#useTransitions').prop('disabled')");
            window.Eval<string>("$('#collageTable').click(); 'ok'");
            window.CloseWithEscape();
        }
        var settings = data.ReadSettings();
        Assert.Equal("collage", settings["slideStyle"]);
        using (var window = ConfigWindow.Open(data))
            Assert.True(window.Eval<bool>("$('#slideStyleCollage').prop('checked') && !$('#collageTable').prop('checked') && $('#collagePile').prop('checked')"));
    }
}
