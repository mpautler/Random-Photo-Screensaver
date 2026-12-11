using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using RPS;

namespace RPS.Tests.Runtime;

/// <summary>
/// The Delete key's "Move to the Recycle Bin" (#19): no dialogs, no retry loop on a folder without permission, and no
/// silent permanent delete where there is no Recycle Bin. (Nothing here moves a file into the real Recycle Bin.)
/// </summary>
public sealed class RecyclerTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "rps-recycle-" + Guid.NewGuid().ToString("N"));

    public RecyclerTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch (Exception) { }
    }

    string Photo(string name = "p.jpg")
    {
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, new byte[100]);
        return path;
    }

    [Theory]
    [InlineData(@"\\server\share\photos\a.jpg", false)]
    [InlineData(@"\\?\UNC\server\share\a.jpg", false)]
    [InlineData("", false)]
    public void NetworkPaths_HaveNoRecycleBin(string path, bool expected)
    {
        Assert.Equal(expected, Recycler.HasRecycleBin(path));
    }

    [Fact]
    public void LocalFixedDrive_HasARecycleBin()
    {
        Assert.True(Recycler.HasRecycleBin(Photo()));
    }

    [Fact]
    public void NoPermission_IsReportedAtOnce_WithoutRetrying_AndTheFileIsKept()
    {
        string photo = Photo();
        var me = WindowsIdentity.GetCurrent().User!;
        var folder = new DirectoryInfo(dir);
        var file = new FileInfo(photo);
        var denyFolder = new FileSystemAccessRule(me, FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.CreateFiles, AccessControlType.Deny);
        var denyFile = new FileSystemAccessRule(me, FileSystemRights.Delete, AccessControlType.Deny);
        var folderAcl = folder.GetAccessControl(); folderAcl.AddAccessRule(denyFolder); folder.SetAccessControl(folderAcl);
        var fileAcl = file.GetAccessControl(); fileAcl.AddAccessRule(denyFile); file.SetAccessControl(fileAcl);
        try
        {
            var watch = Stopwatch.StartNew();
            var result = Recycler.Delete(photo, permanent: false, attempts: 5, retryDelay: TimeSpan.FromSeconds(2));
            watch.Stop();
            Assert.False(result.Success);
            Assert.Contains("was not deleted", result.Message);
            Assert.Contains("No permission", result.Message);
            Assert.True(File.Exists(photo));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), "retried: " + watch.Elapsed); // one attempt, no waits

            var permanent = Recycler.Delete(photo, permanent: true, attempts: 5, retryDelay: TimeSpan.FromSeconds(2));
            Assert.False(permanent.Success);
            Assert.Contains("No permission", permanent.Message);
            Assert.True(File.Exists(photo));
        }
        finally
        {
            fileAcl = file.GetAccessControl(); fileAcl.RemoveAccessRule(denyFile); file.SetAccessControl(fileAcl);
            folderAcl = folder.GetAccessControl(); folderAcl.RemoveAccessRule(denyFolder); folder.SetAccessControl(folderAcl);
        }
    }

    [Fact]
    public void AFileInUse_IsTriedAgain_AndReportedIfStillInUse()
    {
        string photo = Photo();
        using (new FileStream(photo, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var watch = Stopwatch.StartNew();
            var result = Recycler.Delete(photo, permanent: false, attempts: 3, retryDelay: TimeSpan.FromMilliseconds(100));
            Assert.False(result.Success);
            Assert.Contains("in use", result.Message);
            Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(200), "not retried");
        }
        Assert.True(File.Exists(photo));
    }

    [Fact]
    public void AFileInUse_IsDeletedOnceItIsClosed()
    {
        string photo = Photo();
        var handle = new FileStream(photo, FileMode.Open, FileAccess.Read, FileShare.None);
        var closer = Task.Run(async () => { await Task.Delay(300); handle.Dispose(); });
        var result = Recycler.Delete(photo, permanent: true, attempts: 10, retryDelay: TimeSpan.FromMilliseconds(100));
        closer.Wait();
        Assert.True(result.Success, result.Message);
        Assert.True(result.Permanent);
        Assert.False(File.Exists(photo));
    }

    [Fact]
    public void PermanentDelete_SaysSo_AndHandlesReadOnlyFiles()
    {
        string photo = Photo("read-only.jpg");
        File.SetAttributes(photo, FileAttributes.ReadOnly);
        var result = Recycler.Delete(photo, permanent: true);
        Assert.True(result.Success, result.Message);
        Assert.Contains("permanently", result.Message);
        Assert.False(File.Exists(photo));
    }

    [Fact]
    public void AMissingFile_IsReported()
    {
        var result = Recycler.Delete(Path.Combine(dir, "gone.jpg"), permanent: false);
        Assert.False(result.Success);
        Assert.Contains("already gone", result.Message);
    }
}
