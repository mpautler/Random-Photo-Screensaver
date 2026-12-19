namespace RPS.Tests.EndToEnd;

/// <summary>"Exit on mouse movement: Custom" on the Keyboard and mouse tab, in the real settings window.</summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class MouseSettingsTests
{
    [Fact]
    public void Custom_IsSaved_WithItsLevel_AndShowsTheDistance()
    {
        using var data = new TestDataFolder();
        using (var window = ConfigWindow.Open(data))
        {
            // Default: Normal, with the level dimmed
            Assert.Equal("medium", window.Eval<string>("$('input[name=mouseSensitivity]:checked').val()"));
            Assert.True(window.Eval<bool>("$('#mouseSensitivityCustom').hasClass('disabled')"));

            window.Eval<string>("$('#msCustom').prop('checked', true).change(); $('#mouseSensitivityLevel').val('8').change(); 'ok'");
            Assert.False(window.Eval<bool>("$('#mouseSensitivityCustom').hasClass('disabled')"));
            Assert.Equal("about 78 mm (296 pixels at 100% scaling) within half a second", window.Eval<string>("$('#mouseSensitivityDistance').text()"));
            window.CloseWithEscape();
        }
        var settings = data.ReadSettings();
        Assert.Equal("custom", settings["mouseSensitivity"]);
        Assert.Equal("8", settings["mouseSensitivityLevel"]);

        using (var window = ConfigWindow.Open(data))
        {
            Assert.Equal("custom", window.Eval<string>("$('input[name=mouseSensitivity]:checked').val()"));
            Assert.Equal("8", window.Eval<string>("$('#mouseSensitivityLevel').val()"));
            Assert.Contains("296 pixels",window.Eval<string>("$('#mouseSensitivityDistance').text()"));
        }
    }

    [Fact]
    public void TheDistance_MatchesTheScreensaver_ForEveryLevel()
    {
        using var data = new TestDataFolder();
        using var window = ConfigWindow.Open(data);
        for (int level = RPS.MouseExitDetector.MinLevel; level <= RPS.MouseExitDetector.MaxLevel; level++)
            Assert.Equal(RPS.MouseExitDetector.DistanceForLevel(level), window.Eval<double>($"mouseExitDistance({level})"));
    }
}
