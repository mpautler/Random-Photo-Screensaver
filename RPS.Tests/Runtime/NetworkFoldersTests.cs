using RPS;

namespace RPS.Tests.Runtime;

/// <summary>#18: what is typed in "Add a network folder", and the check of the folder.</summary>
public class NetworkFoldersTests
{
    [Theory]
    [InlineData(@"\\nas\photos", @"\\nas\photos")]
    [InlineData(@"\\nas\photos\", @"\\nas\photos")]
    [InlineData(@"  ""\\nas\photos\2024""  ", @"\\nas\photos\2024")]
    [InlineData(@"//nas/photos/2024/", @"\\nas\photos\2024")]
    [InlineData(@"nas\photos", @"\\nas\photos")]
    [InlineData(@"smb://nas/photos", @"\\nas\photos")]
    [InlineData(@"file://nas/photos", @"\\nas\photos")]
    [InlineData(@"\\192.168.1.20\photos\\holiday", @"\\192.168.1.20\photos\holiday")]
    [InlineData(@"\\nas\My Photos", @"\\nas\My Photos")]
    [InlineData(@"C:\Users\Public\Pictures\", @"C:\Users\Public\Pictures")]
    [InlineData(@"C:/Users/Public", @"C:\Users\Public")]
    [InlineData(@"D:\", @"D:\")]
    public void Normalize_AcceptsTheUsualWaysOfWritingIt(string input, string expected)
    {
        Assert.Equal(expected, NetworkFolders.Normalize(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData(@"\\nas")]            // no share
    [InlineData("photos")]
    [InlineData(@"\\my nas\photos")]  // computer names have no spaces
    [InlineData(@"\\nas\pho*tos")]
    public void Normalize_RefusesWhatIsNotAFolder(string? input)
    {
        Assert.Null(NetworkFolders.Normalize(input!));
    }

    [Fact]
    public void Check_FindsAFolder()
    {
        string dir = Directory.CreateTempSubdirectory("rps-net-").FullName;
        try {
            var r = NetworkFolders.Check(dir + @"\");
            Assert.Equal(NetworkFolderStatus.Found, r.status);
            Assert.Equal(dir, r.path);
        } finally {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Check_SaysWhenTheFolderIsMissing()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rps-net-missing-" + Guid.NewGuid().ToString("N"));
        var r = NetworkFolders.Check(dir);
        Assert.Equal(NetworkFolderStatus.NotFound, r.status);
        Assert.Contains("no folder", r.message);
    }

    [Fact]
    public void Check_RefusesSomethingThatIsNotAPath()
    {
        var r = NetworkFolders.Check("photos");
        Assert.Equal(NetworkFolderStatus.Invalid, r.status);
        Assert.Contains(@"\\computer\share", r.message);
    }

    /// <summary>A server that doesn't exist: reported, and within the time allowed (never hangs the window).</summary>
    [Fact]
    public void Check_AServerThatIsNotThere_IsUnreachable_InTime()
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var r = NetworkFolders.Check(@"\\rps-test-no-such-server.invalid\photos", TimeSpan.FromSeconds(3));
        timer.Stop();
        Assert.Equal(NetworkFolderStatus.Unreachable, r.status);
        Assert.Contains("rps-test-no-such-server.invalid", r.message);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(6), $"took {timer.Elapsed}");
    }

    [Fact]
    public void GetDirectories_GivesUp_OnAServerThatIsNotThere()
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var dirs = NetworkFolders.GetDirectories(@"\\rps-test-no-such-server.invalid\photos", TimeSpan.FromSeconds(2));
        Assert.True(dirs == null || dirs.Length == 0);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"took {timer.Elapsed}");
    }
}
