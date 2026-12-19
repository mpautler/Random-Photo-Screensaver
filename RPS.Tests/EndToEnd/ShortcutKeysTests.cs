namespace RPS.Tests.EndToEnd;

/// <summary>The Shortcut keys tab, and K (in the slideshow) opening it.</summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class ShortcutKeysTests
{
    [Fact]
    public void ThePage_OpensTheShortcutKeysTab_WhenTheProgramAsks_AndListsK()
    {
        using var data = new TestDataFolder();
        using var window = ConfigWindow.Open(data);
        Assert.Equal("tabFolders", window.Eval<string>("$('#tabs li.current').data('tab')"));
        // What Config.showTab runs for K
        Assert.Equal("tabShortcuts", window.Eval<string>("openTab('shortcuts')"));
        Assert.True(window.Eval<bool>("$('#tabShortcuts').is(':visible')"));
        Assert.Equal("Show these shortcut keys (settings screen, Shortcut keys tab)",
                     window.Eval<string>("$('#shortcuts td').filter(function() { return $(this).text() === 'K'; }).nextAll().last().text()"));
    }

    [Fact]
    public void ThePage_HasNoBrokenCharacters()
    {
        using var data = new TestDataFolder();
        using var window = ConfigWindow.Open(data);
        Assert.Equal(0, window.Eval<int>("(document.documentElement.outerHTML.match(/\\uFFFD/g) || []).length"));
        Assert.Contains("1–9", window.Eval<string>("$('#shortcuts img[title]').first().attr('title')"));
        Assert.Contains("270°", window.Eval<string>("$('#shortcuts').text()"));
    }
}
