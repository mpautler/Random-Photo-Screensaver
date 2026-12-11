namespace RPS.Tests.EndToEnd;

/// <summary>
/// #18: adding network folders in the settings window, and how saved network folders show in the folder tree.
/// Uses made-up server names (.invalid never resolves), so no real share is touched.
/// </summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class NetworkFolderTests
{
    const string Nas = @"\\rps-test-nas.invalid";

    /// <summary>Waits for the background check to report back (networkFolderChecked), then returns the result line.</summary>
    static string WaitForResult(ConfigWindow window, int seconds = 25) => window.Eval<string>($@"new Promise(function(resolve) {{
        var end = Date.now() + {seconds * 1000};
        (function poll() {{
            if (!$('#networkFolderResult').hasClass('checking') || Date.now() > end) resolve($('#networkFolderResult').text());
            else setTimeout(poll, 100);
        }})();
    }})");

    static string[] Folders(ConfigWindow window) => window.Eval<string>("$('#folders').val()").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void SavedNetworkFolders_ShareOneNetworkBranch_AndAreKept()
    {
        using var data = new TestDataFolder();
        data.SetSetting("folders", string.Join("\r\n", data.Photos, Nas + @"\photos\a", Nas + @"\photos\b", @"\\rps-test-other.invalid\pics"));
        using (var window = ConfigWindow.Open(data))
        {
            Assert.Equal(1, window.Eval<int>("$.ui.fancytree.getTree('#foldersFancyTree').rootNode.children.filter(function(n) { return n.title == 'Network'; }).length"));
            Assert.Equal(2, window.Eval<int>("$.ui.fancytree.getTree('#foldersFancyTree').rootNode.children.filter(function(n) { return n.title == 'Network'; })[0].children.filter(function(n) { return n.title != 'dummy'; }).length"));
            // Untick and tick a network folder in the tree, as a user does: the list is rebuilt from the tree
            window.Eval<string>(@"var n = getFancytreeNodeFromFullPath('\\\\rps-test-other.invalid\\pics'); n.setSelected(false); n.setSelected(true);
                updateFoldersFromTree($.ui.fancytree.getTree('#foldersFancyTree')); 'ok'");
            var shown = Folders(window).Select(f => f.TrimEnd('\\')).ToArray();
            Assert.Contains(@"\\rps-test-other.invalid\pics", shown);
            Assert.Contains(Nas + @"\photos\a", shown);
            window.CloseWithEscape();
        }
        var folders = data.ReadSettings()["folders"]!.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Select(f => f.TrimEnd('\\')).ToArray();
        Assert.Contains(Nas + @"\photos\a", folders);
        Assert.Contains(Nas + @"\photos\b", folders);
        Assert.Contains(@"\\rps-test-other.invalid\pics", folders);
    }

    [Fact]
    public void AddingAFolderThatIsFound_TicksIt_AndSavesIt()
    {
        using var data = new TestDataFolder();
        string extra = Path.Combine(data.Folder, "more photos");
        Directory.CreateDirectory(extra);
        using (var window = ConfigWindow.Open(data))
        {
            window.Eval<string>($"$('#networkFolderPath').val({Newtonsoft.Json.JsonConvert.SerializeObject(extra.Replace('\\', '/') + "/")}); $('#addNetworkFolder').click(); 'ok'");
            Assert.Equal($"Added {extra}.", WaitForResult(window));
            Assert.Contains(Folders(window), f => string.Equals(f.TrimEnd('\\'), extra, StringComparison.OrdinalIgnoreCase));
            Assert.Equal("", window.Eval<string>("$('#networkFolderPath').val()"));
            window.CloseWithEscape();
        }
        Assert.Contains(data.ReadSettings()["folders"]!.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries),
                        f => string.Equals(f.TrimEnd('\\'), extra, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AServerThatIsNotThere_IsReported_AndCanBeAddedAnyway()
    {
        using var data = new TestDataFolder();
        using var window = ConfigWindow.Open(data);
        window.Eval<string>($"$('#networkFolderPath').val('smb://rps-test-nas.invalid/photos/'); $('#addNetworkFolder').click(); 'ok'");
        // Cleaned up straight away, and the window stays usable while it checks
        Assert.Equal(Nas + @"\photos", window.Eval<string>("$('#networkFolderPath').val()"));
        string result = WaitForResult(window);
        Assert.Contains("rps-test-nas.invalid", result);
        Assert.DoesNotContain(Folders(window), f => f.StartsWith(Nas, StringComparison.OrdinalIgnoreCase));
        Assert.True(window.Eval<bool>("$('#networkFolderResult .addAnyway').length === 1"), "no 'Add it anyway': " + result);

        window.Eval<string>("$('#networkFolderResult .addAnyway').click(); 'ok'");
        Assert.Contains(Folders(window), f => f.TrimEnd('\\').Equals(Nas + @"\photos", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(Folders(window), f => f.TrimEnd('\\').Equals(data.Photos, StringComparison.OrdinalIgnoreCase)); // the tree lowercases names
    }

    [Fact]
    public void SomethingThatIsNotAPath_IsRefused_AtOnce()
    {
        using var data = new TestDataFolder();
        using var window = ConfigWindow.Open(data);
        string result = window.Eval<string>("$('#networkFolderPath').val('photos'); $('#addNetworkFolder').click(); $('#networkFolderResult').text()");
        Assert.Contains(@"\\computer\share", result);
        Assert.Equal(new[] { data.Photos }, Folders(window));
    }
}
