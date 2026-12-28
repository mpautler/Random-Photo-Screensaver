using RPS;

namespace RPS.Tests.Runtime;

/// <summary>Which item is in which corner of the slides (setting "onScreen").</summary>
public class OnScreenLayoutTests
{
    /// <summary>"corner: item item / item" per corner; "/" starts a new line.</summary>
    static string Show(OnScreenLayout layout) => string.Join("; ", OnScreenLayout.Corners.Select(c =>
        c + ": " + string.Join(" ", layout.Entries.Where(e => e.At == c).Select((e, i) => (i > 0 && !e.Join ? "/ " : "") + e.Id))));

    static string Upgraded(params (string key, object value)[] saved)
    {
        var settings = saved.ToDictionary(s => s.key, s => (object?)s.value);
        QuickMetadataItems.UpgradeSettings(settings);
        Assert.True(OnScreenLayout.UpgradeSettings(settings));
        Assert.False(OnScreenLayout.UpgradeSettings(settings)); // only once
        foreach (var (key, value) in saved) Assert.Equal(value, settings[key]); // an earlier version still finds them
        return Show(OnScreenLayout.Parse((string)settings["onScreen"]!));
    }

    [Fact]
    public void Default_IsTheScreenAsItWas()
    {
        const string before = "topLeft: filename; topRight: clock; bottomLeft: status; bottomRight: dateTaken shutter aperture iso focalLength";
        Assert.Equal(before, Upgraded());
        Assert.Equal(before, Show(OnScreenLayout.Parse(null)));
        Assert.Equal(before, Show(OnScreenLayout.Parse("not json")));
        Assert.Equal(before, Show(OnScreenLayout.Parse("{}")));
    }

    [Fact]
    public void OldSettings_CarryOver()
    {
        Assert.Equal("topLeft: filename; topRight: clock; bottomLeft: status; bottomRight: location camera shutter iso focalLength",
            Upgraded(("quickMetadataMode", "items"), ("quickMetadataItemDateTaken", "0"), ("quickMetadataItemAperture", false), ("quickMetadataItemCamera", "1"), ("quickMetadataItemLocation", "True")));
        Assert.Equal("topLeft: filename; topRight: clock; bottomLeft: status; bottomRight: template", Upgraded(("quickMetadataMode", "template"), ("quickMetadata", "<#{Model}#>")));
        Assert.Equal("topLeft: filename; topRight: clock; bottomLeft: status; bottomRight: template", Upgraded(("quickMetadata", "<#{Model}#>"))); // from before there were items
    }

    [Fact]
    public void Parse_KeepsOrderAndLines_AndLeavesOutWhatItDoesNotKnow()
    {
        var layout = OnScreenLayout.Parse("""
            [{"id":"clock","at":"bottomRight"},{"id":"people","at":"topLeft","join":false},{"id":"yearsAgo","at":"topLeft","join":true},{"id":"nonsense","at":"topLeft"},
             {"id":"iso","at":"middle"},{"id":"people","at":"topRight"},{"id":"filename","at":"topLeft","join":"yes"},5,{"id":7},null]
            """);
        // The status line always keeps a place: it is switched per monitor
        Assert.Equal("topLeft: people yearsAgo / filename; topRight: ; bottomLeft: status; bottomRight: clock", Show(layout));
        Assert.Equal(new[] { "people", "yearsAgo" }, layout.Details);
        Assert.Equal(Show(layout), Show(OnScreenLayout.Parse(layout.ToJson())));
    }
}
