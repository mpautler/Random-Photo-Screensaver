namespace RPS.Tests.EndToEnd;

/// <summary>
/// The Photos tab (#17): folders and filters on one tab, with a summary of the photos in the index and how many the
/// filters show. Runs the real settings window on a throwaway data folder.
/// </summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class PhotosTabTests
{
    [Fact]
    public void FoldersAndFilters_AreOneTab_AndOldLinksStillWork()
    {
        using var data = new TestDataFolder();
        using var window = ConfigWindow.Open(data);
        Assert.Equal("Photos", window.Eval<string>("$('#tabs li.current').text().trim()"));
        Assert.Equal(0, window.Eval<int>("$('#tabs [data-tab=tabFilters]').length"));
        // Everything that was on the two tabs is on this one
        foreach (string id in new[] { "foldersFancyTree", "folders", "excludedSubfolders", "watchFolders", "useFilter", "quickFilters", "filterLines", "filterName", "filters" })
            Assert.True(window.Eval<bool>($"$('#tabFolders #{id}').length === 1"), id + " is not on the Photos tab");
        // The wallpaper tab's "Create filters here" (href #filters) opens the Photos tab
        Assert.Equal("tabFolders", window.Eval<string>("$('#tabs [data-tab=tabWallpaper]').click(); $('a.goToTab[href=\"#filters\"]').click(); $('#tabs li.current').data('tab')"));
        Assert.True(window.Eval<bool>("$('#filtersSection').is(':visible')"));
    }

    /// <summary>
    /// A saved folder inside a hidden folder (AppData is hidden on a default install) is shown in the tree and kept
    /// when the folder list is rebuilt from the tree; it used to drop out as soon as any box was ticked.
    /// </summary>
    [Fact]
    public void AFolderInsideAHiddenFolder_IsKept_WhenTheTreeChanges()
    {
        using var data = new TestDataFolder();
        string hidden = Path.Combine(data.Folder, "hidden parent");
        string inside = Path.Combine(hidden, "holiday photos");
        Directory.CreateDirectory(inside);
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);
        data.SetSetting("folders", data.Photos + "\r\n" + inside);
        using (var window = ConfigWindow.Open(data))
        {
            Assert.True(window.Eval<bool>(Js("getFancytreeNodeFromFullPath({0}) != null", inside)), "not in the tree");
            // Untick and tick the other folder, as a user does: the list is rebuilt from the tree
            window.Eval<string>(Js("var n = getFancytreeNodeFromFullPath({0}); n.setSelected(false); n.setSelected(true); updateFoldersFromTree($.ui.fancytree.getTree('#foldersFancyTree')); 'ok'", data.Photos));
            var folders = window.Eval<string>("$('#folders').val()").Split('\n').Select(f => f.Trim().TrimEnd('\\')).ToArray();
            Assert.Contains(folders, f => f.Equals(inside, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(folders, f => f.Equals(data.Photos, StringComparison.OrdinalIgnoreCase));
            window.CloseWithEscape();
        }
        Assert.Contains(data.ReadSettings()["folders"]!.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries),
                        f => f.TrimEnd('\\').Equals(inside, StringComparison.OrdinalIgnoreCase));
    }

    static string Js(string format, string path) => string.Format(format, Newtonsoft.Json.JsonConvert.SerializeObject(path));

    [Fact]
    public void Summary_SaysWhenTheIndexIsEmpty()
    {
        using var data = new TestDataFolder();
        using var window = ConfigWindow.Open(data);
        Assert.Contains("No photos in the index yet", window.Eval<string>("updatePhotosSummary(); $('#photosSummary').text()"));
    }

    [Fact]
    public void Summary_CountsThePhotos_AndWhatTheFiltersShow()
    {
        using var data = new TestDataFolder();
        data.SeedIndex(12);
        using var window = ConfigWindow.Open(data);
        Assert.Equal("12 photos and videos in the index; filters are off, so all of them are shown.",
                     window.Eval<string>("$('#useFilter').prop('checked', false); updatePhotosSummary(); $('#photosSummary').text()"));
        // A filter on the path: photo1.jpg and photo10-12.jpg
        string text = window.Eval<string>("$('#useFilter').prop('checked', true); $('#filter').val(\"`filename` LIKE 'photo1%'\"); updatePhotosSummary(); $('#photosSummary').text()");
        Assert.Equal("12 photos and videos in the index; the filters show 4.", text);
    }

    [Fact]
    public void OnThisDay_TurnsTheFiltersOn_AndIsSaved()
    {
        using var data = new TestDataFolder();
        data.SeedIndex(3);
        using (var window = ConfigWindow.Open(data))
        {
            Assert.Equal("2", window.Eval<string>("$('#quickFilterDays').val()"));
            window.Eval<string>("$('#quickFilterOnThisDay').prop('checked', true).trigger('change'); $('#quickFilterDays').val('5').trigger('change'); 'ok'");
            Assert.True(window.Eval<bool>("$('#useFilter').prop('checked')"));
            // The program can run the filter: it gives a number (which photos is in QuickFilterTests)
            Assert.Matches("the filters show \\d+\\.$", window.Eval<string>("updatePhotosSummary(); $('#photosSummary').text()"));
            window.CloseWithEscape();
        }
        var settings = data.ReadSettings();
        Assert.Equal(MetadataDates.WithOnThisDay("", 5), settings["filter"]);
        Assert.Equal("5", settings["quickFilterDays"]);
        using (var window = ConfigWindow.Open(data))
        {
            Assert.True(window.Eval<bool>("$('#quickFilterOnThisDay').prop('checked')"));
            window.Eval<string>("$('#quickFilterOnThisDay').prop('checked', false).trigger('change'); 'ok'");
            Assert.Equal("", window.Eval<string>("$('#filter').val()"));
            window.CloseWithEscape();
        }
    }
}
