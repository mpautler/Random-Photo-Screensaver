using System.Runtime.InteropServices;

namespace RPS.Tests.EndToEnd;

/// <summary>
/// "WebView2 Initialization Error ... (0x8007139F)" when the settings window was opened and closed quickly from Screen
/// Saver Settings: another copy of RPS (the preview Windows left running) still had WebView2's data folder.
/// </summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class WebView2FolderInUseTests
{
    [Fact]
    public void TheSettingsWindow_WaitsForAnotherCopyToLetGoOfTheDataFolder_InsteadOfFailing()
    {
        using var data = new TestDataFolder();
        // Each window has its own debugging port, so WebView2 can't share the first one's browser: the second is refused
        // with 0x8007139F for as long as the first is open (before the fix it showed the error dialog and never loaded)
        var first = ConfigWindow.Open(data);
        var closeFirst = Task.Run(() => { Thread.Sleep(4000); first.Dispose(); });
        try
        {
            using var second = ConfigWindow.Open(data);
            Assert.True(closeFirst.IsCompleted, "the second window loaded while the first still had the data folder");
            Assert.Equal("tabFolders", second.Eval<string>("$('#tabs li.current').data('tab')"));
        }
        finally
        {
            closeFirst.Wait();
        }
    }

    [Fact]
    public void OnlyTheFolderInUseError_IsRetried()
    {
        Assert.True(WebView2Helper.IsFolderInUse(new COMException("in use", unchecked((int)0x8007139F))));
        Assert.True(WebView2Helper.IsFolderInUse(new InvalidOperationException("wrapped", new COMException("in use", unchecked((int)0x8007139F)))));
        Assert.False(WebView2Helper.IsFolderInUse(new COMException("no runtime", unchecked((int)0x80070002))));
        Assert.False(WebView2Helper.IsFolderInUse(new InvalidOperationException("other")));
    }
}
