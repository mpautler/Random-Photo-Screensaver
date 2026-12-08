using System.Reflection;
using System.Windows.Forms;

namespace RPS.Tests.Runtime;

/// <summary>
/// Key presses inside a WebView2 page are posted to C# (WebView2Helper.KeyForwardingScript) and must reach
/// Screensaver.PreviewKeyDown as the same WinForms key data the legacy WebBrowser control raised.
/// </summary>
public class PageInputTests
{
    [Theory]
    [InlineData("{\"type\":\"keydown\",\"keyCode\":27,\"ctrl\":false,\"shift\":false,\"alt\":false}", Keys.Escape)]
    [InlineData("{\"type\":\"keydown\",\"keyCode\":39,\"ctrl\":false,\"shift\":true,\"alt\":false}", Keys.Right | Keys.Shift)]
    [InlineData("{\"type\":\"keydown\",\"keyCode\":51,\"ctrl\":true,\"shift\":false,\"alt\":false}", Keys.D3 | Keys.Control)]
    [InlineData("{\"type\":\"keydown\",\"keyCode\":56,\"ctrl\":true,\"shift\":false,\"alt\":true}", Keys.D8 | Keys.Control | Keys.Alt)]
    [InlineData("{\"type\":\"keydown\",\"keyCode\":83}", Keys.S)]
    public void TryParseKeyDown_ReturnsKeyData(string json, Keys expected)
    {
        Assert.True(WebView2Helper.TryParseKeyDown(json, out Keys keyData));
        Assert.Equal(expected, keyData);

        // PreviewKeyDownEventArgs splits it back into KeyCode and modifiers, which PreviewKeyDown switches on
        var e = new PreviewKeyDownEventArgs(keyData);
        Assert.Equal(expected & Keys.KeyCode, e.KeyCode);
        Assert.Equal((expected & Keys.Control) != 0, e.Control);
    }

    [Theory]
    [InlineData("{\"type\":\"mousemove\"}")]
    [InlineData("{\"type\":\"keydown\"}")]
    [InlineData("\"just a string\"")]
    [InlineData("not json")]
    public void TryParseKeyDown_IgnoresOtherMessages(string json)
    {
        Assert.False(WebView2Helper.TryParseKeyDown(json, out _));
    }

    [Fact]
    public void MonitorInputForwarding_IncludesKeyForwarding()
    {
        var field = typeof(RPS.Monitor).GetField("InputForwardingScript", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(field);
        var script = (string)field!.GetValue(null)!;
        Assert.Contains(WebView2Helper.KeyForwardingScript, script);
        Assert.Contains("mousemove", script);
    }

    private static void AddMonitorDefaults(IDictionary<string, object> settings, int nrMonitors)
    {
        var method = typeof(RPS.Config).GetMethod("addMonitorDefaults", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        method!.Invoke(null, new object[] { settings, nrMonitors });
    }

    [Fact]
    public void AddMonitorDefaults_FillsMonitorsNeverSaved_WithSettingsPageDefaults()
    {
        // Settings saved on a single-monitor PC, now running on two monitors
        var settings = new Dictionary<string, object>
        {
            ["clockM1"] = "current",
            ["showFilenameM1"] = "false",
        };

        AddMonitorDefaults(settings, 2);

        // Saved values are kept
        Assert.Equal("current", settings["clockM1"]);
        Assert.Equal("false", settings["showFilenameM1"]);
        // Missing ones get config.html's defaults (#M1 in the page)
        Assert.Equal("true", settings["showQuickMetadataM1"]);
        Assert.Equal("none", settings["clockM2"]);
        Assert.Equal("HH:mm:ss", settings["clockFormatM2"]);
        Assert.Equal("true", settings["showFilenameM2"]);
        Assert.Equal("true", settings["showQuickMetadataM2"]);
        Assert.Equal("true", settings["showIndexProgressM2"]);
        Assert.False(settings.ContainsKey("clockM3"));
    }

    [Fact]
    public void MergePageDefaults_AddsOnlySettingsNeverSaved()
    {
        var settings = new Dictionary<string, object> { ["timeout"] = "25" };
        var method = typeof(RPS.Config).GetMethod("mergePageDefaults", BindingFlags.NonPublic | BindingFlags.Static)!;

        method.Invoke(null, new object[] { settings,
            @"[[""timeout"",""10"",""input""],[""newBox"",true,""checkbox""],[""order"",""random"",""radio""],[""metadata"",""a &amp; b"",""textarea""]]" });

        Assert.Equal("25", settings["timeout"]);
        Assert.Equal(true, settings["newBox"]);
        Assert.Equal("random", settings["order"]);
        Assert.Equal("a & b", settings["metadata"]);
    }

    [Fact]
    public void MonitorSettingDefaults_MatchSettingsPage()
    {
        string html = File.ReadAllText(FindConfigHtml());
        Assert.Matches("id=\"showFilenameM1\" checked", html);
        Assert.Matches("id=\"showQuickMetadataM1\" checked", html);
        Assert.Matches("id=\"showIndexProgressM1\" checked", html);
        Assert.Matches("name=\"clockM1\" value=\"none\" checked", html);
        Assert.Matches("<textarea id=\"clockFormatM1\" class=\"clockFormat\">HH:mm:ss</textarea>", html);
    }

    /// <summary>
    /// Settings changed on the page opened with S in a running screensaver reach it through the input handlers that
    /// initMonitors attaches. It must run once, also with one monitor (it used to be skipped there).
    /// </summary>
    [Fact]
    public void InitMonitors_ConnectsInputsOnce()
    {
        string js = File.ReadAllText(Path.Combine(Path.GetDirectoryName(FindConfigHtml())!, "js", "config.js"));
        int start = js.IndexOf("function initMonitors(count) {", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = js.IndexOf("\nwindow.onload", start, StringComparison.Ordinal);
        string body = js.Substring(start, end - start);
        Assert.Matches(@"^function initMonitors\(count\) \{\s*if \(monitorsInitialised\) return;\s*monitorsInitialised = true;", body);
        Assert.Contains("settingChanged(this);", body);
    }

    static string FunctionBody(string js, string signature)
    {
        int start = js.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " not found");
        int end = js.IndexOf("\n}", start, StringComparison.Ordinal);
        return js.Substring(start, end - start);
    }

    /// <summary>
    /// The saved filters are read when the settings are loaded, which is after the page has loaded: read in
    /// window.onload they came back empty, and closing the window then saved the empty list over them (the filter
    /// name, an ordinary setting, was kept).
    /// </summary>
    [Fact]
    public void Filters_LoadWithTheSettings_AndAreNotSavedUnlessLoaded()
    {
        string js = File.ReadAllText(Path.Combine(Path.GetDirectoryName(FindConfigHtml())!, "js", "config.js"));
        Assert.Contains("initFilters();", FunctionBody(js, "function persistantConfigLoaded() {"));
        Assert.Contains("if (typeof(window.external.jsGetFilters) === \"undefined\") initFilters();", FunctionBody(js, "window.onload = function() {"));
        string save = FunctionBody(js, "function getJsonFilters() {");
        Assert.Matches(@"^function getJsonFilters\(\) \{\s*if \(!filters\.loaded\) return null;", save);
        Assert.Contains("filters.loaded = true;", FunctionBody(js, "function initFilters() {"));
        // The match is read by the column's type, not by which list is visible (none is on another tab)
        Assert.DoesNotContain(":visible", FunctionBody(js, "FilterLine.prototype.getEditorValues = function(id) {"));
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
