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
}
