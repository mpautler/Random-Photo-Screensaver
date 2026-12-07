using System.Reflection;
using RPS;

namespace RPS.Tests.Runtime;

/// <summary>Monitors tab, "Show on this monitor": photos, a black screen or nothing on each screen.</summary>
public class MonitorDisplayTests
{
    [Theory]
    [InlineData("photos", "photos")]
    [InlineData("black", "black")]
    [InlineData("desktop", "desktop")]
    [InlineData(" Black ", "black")]
    [InlineData(null, "photos")]
    [InlineData("", "photos")]
    [InlineData("something else", "photos")]
    public void Normalize_UnknownOrMissingShowsPhotos(string? value, string expected)
    {
        Assert.Equal(expected, MonitorDisplay.Normalize(value));
    }

    [Fact]
    public void Plan_KeepsEachScreensChoice()
    {
        Assert.Equal(new[] { "black", "photos", "desktop" }, MonitorDisplay.Plan(new[] { "black", "photos", "desktop" }));
        Assert.Equal(new[] { "photos", "photos" }, MonitorDisplay.Plan(new string?[] { null, null }));
    }

    [Theory]
    [InlineData("black", "black")]
    [InlineData("desktop", "black")]
    [InlineData("desktop", "desktop")]
    public void Plan_FirstScreenShowsPhotosWhenNoneIsSetTo(string first, string second)
    {
        Assert.Equal(new[] { "photos", second }, MonitorDisplay.Plan(new[] { first, second }));
    }

    [Fact]
    public void Plan_NoScreens()
    {
        Assert.Empty(MonitorDisplay.Plan(Array.Empty<string?>()));
    }

    [Fact]
    public void MonitorDefaults_ShowPhotos()
    {
        var settings = new Dictionary<string, object> { ["displayM1"] = "desktop" };
        typeof(Config).GetMethod("addMonitorDefaults", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { settings, 2 });
        Assert.Equal("desktop", settings["displayM1"]);
        Assert.Equal("photos", settings["displayM2"]);
    }

    [Fact]
    public void SettingsPage_HasTheChoiceForEachMonitor_PhotosByDefault()
    {
        string html = File.ReadAllText(FindConfigHtml());
        Assert.Contains("name=\"displayM1\" value=\"photos\" checked", html);
        Assert.Contains("name=\"displayM1\" value=\"black\"", html);
        Assert.Contains("name=\"displayM1\" value=\"desktop\"", html);
        // Inside #M1, which config.js copies for every monitor
        int m1 = html.IndexOf("<div id=\"M1\"", StringComparison.Ordinal);
        int end = html.IndexOf("<div class=\"clear\">", m1, StringComparison.Ordinal);
        Assert.InRange(html.IndexOf("name=\"displayM1\"", StringComparison.Ordinal), m1, end);
    }

    private static string FindConfigHtml()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "RPS 5", "data", "config.html");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("RPS 5/data/config.html not found above " + AppContext.BaseDirectory);
    }
}
