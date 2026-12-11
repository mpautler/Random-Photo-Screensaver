using System.Diagnostics;

namespace RPS.Tests.EndToEnd;

/// <summary>
/// "Reset photo index" (#16): the settings window's button and RPS5.exe /r empty the photo index, its metadata and the
/// "every photo once" round, and keep every setting. Runs the real program on a throwaway data folder.
/// </summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class IndexResetTests
{
    static int RunReset(TestDataFolder data, string args = "/r /q")
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "RPS5.exe");
        var start = new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        start.Environment["RPS_DATA_FOLDER"] = data.Folder;
        using var process = Process.Start(start)!;
        Assert.True(process.WaitForExit(60000), "RPS5 " + args + " did not exit");
        return process.ExitCode;
    }

    static void SeedSettings(TestDataFolder data)
    {
        data.SetSetting("timeout", "17");
        data.SetSetting("quickMetadataItemCamera", "true");
        data.SetSetting("historyM0", "[1,2,3]");
    }

    [Fact]
    public void CommandLine_EmptiesTheIndex_AndKeepsTheSettings()
    {
        using var data = new TestDataFolder();
        data.SeedIndex(25);
        SeedSettings(data);
        var before = data.ReadSettings();
        Assert.Equal((25L, 25L, 25L, 25L), data.IndexCounts());

        Assert.Equal(0, RunReset(data));

        var (photos, metadata, shown, lastId) = data.IndexCounts();
        Assert.Equal(0, photos);
        Assert.Equal(0, metadata);
        Assert.Equal(0, shown);
        Assert.Equal(25, lastId); // ids aren't reused, so remembered history can't point at a different photo
        Assert.Equal(before, data.ReadSettings());
    }

    [Fact]
    public void Button_InTheSettingsWindow_EmptiesTheIndex_AndKeepsTheSettings()
    {
        using var data = new TestDataFolder();
        data.SeedIndex(10);
        SeedSettings(data);
        using (var window = ConfigWindow.Open(data))
        {
            Assert.Equal("Photo index", window.Eval<string>("$('#resetIndex').closest('.set').find('h3').text()"));
            string message = window.Eval<string>("window.confirm = function() { return true; }; $('#resetIndex').click(); $('#resetIndexResult').text()");
            Assert.Contains("was emptied", message);
            Assert.Equal((0L, 0L, 0L), Drop(data.IndexCounts()));
            window.CloseWithEscape();
        }
        Assert.Equal((0L, 0L, 0L), Drop(data.IndexCounts()));
        var settings = data.ReadSettings();
        Assert.Equal("17", settings["timeout"]);
        Assert.Equal("true", settings["quickMetadataItemCamera"]);
    }

    [Fact]
    public void Button_Cancelled_ChangesNothing()
    {
        using var data = new TestDataFolder();
        data.SeedIndex(5);
        using var window = ConfigWindow.Open(data);
        window.Eval<string>("window.confirm = function() { return false; }; $('#resetIndex').click(); 'ok'");
        Assert.False(window.Eval<bool>("$('#resetIndexResult').is(':visible')"));
        Assert.Equal((5L, 5L, 5L), Drop(data.IndexCounts()));
    }

    [Fact]
    public void CommandLine_IsRefused_WhileTheProgramIsRunning()
    {
        using var data = new TestDataFolder();
        data.SeedIndex(5);
        using var window = ConfigWindow.Open(data);
        Assert.Equal(1, RunReset(data));
        Assert.Equal((5L, 5L, 5L), Drop(data.IndexCounts()));
    }

    static (long, long, long) Drop((long photos, long metadata, long shown, long lastId) c) => (c.photos, c.metadata, c.shown);
}
