using System.Drawing;
using System.Drawing.Imaging;
using Microsoft.Data.Sqlite;
using RPS.Tests.EndToEnd;

namespace RPS.Tests.Runtime;

/// <summary>The photo in Screen Saver Settings' preview box (/p): picked from the photo index, which is only read.</summary>
[Collection("HeifCache")]
public sealed class PreviewPhotoTests : IDisposable
{
    static readonly Size Box = new(152, 112);
    readonly TestDataFolder data = new();
    readonly string originalCache = HeifImages.CacheFolder;

    public PreviewPhotoTests() => HeifImages.CacheFolder = Path.Combine(data.Folder, "heif");

    public void Dispose()
    {
        HeifImages.CacheFolder = originalCache;
        data.Dispose();
    }

    string Photo(int number) => Path.Combine(data.Photos, "photo" + number + ".jpg");

    Bitmap? Load() => PreviewPhoto.Load(data.StoreFile, data.MetaFile, Box);

    /// <summary>A JPEG with a red left half and a blue right half.</summary>
    static void SaveRedBlue(string path, int width, int height, int? orientation = null)
    {
        using var image = new Bitmap(width, height);
        using (var g = Graphics.FromImage(image))
        {
            g.FillRectangle(Brushes.Red, 0, 0, width / 2, height);
            g.FillRectangle(Brushes.Blue, width / 2, 0, width - width / 2, height);
        }
        if (orientation is int o)
        {
            var item = (PropertyItem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PropertyItem));
            (item.Id, item.Type, item.Len, item.Value) = (0x0112, 3, 2, BitConverter.GetBytes((ushort)o));
            image.SetPropertyItem(item);
        }
        image.Save(path, ImageFormat.Jpeg);
    }

    static void AssertRed(Color c) => Assert.True(c.R > 200 && c.B < 60, "not red: " + c);
    static void AssertBlue(Color c) => Assert.True(c.B > 200 && c.R < 60, "not blue: " + c);

    [Fact]
    public void APhoto_IsShrunkToFitTheBox()
    {
        data.SeedIndex(1);
        SaveRedBlue(Photo(1), 800, 400);
        using var photo = Load()!;
        Assert.Equal(new Size(152, 76), photo.Size);
        AssertRed(photo.GetPixel(20, 38));
        AssertBlue(photo.GetPixel(130, 38));
    }

    [Fact]
    public void APhonePhoto_IsShownUpright()
    {
        data.SeedIndex(1);
        SaveRedBlue(Photo(1), 800, 400, orientation: 6); // turn 90 degrees clockwise: the left side comes out on top
        using var photo = Load()!;
        Assert.Equal(new Size(56, 112), photo.Size);
        AssertRed(photo.GetPixel(28, 20));
        AssertBlue(photo.GetPixel(28, 95));
    }

    [Fact]
    public void AHeicPhoto_IsTurnedAsTheIndexSays()
    {
        data.SeedIndex(1);
        // Its JPEG copy is already in the cache, so the test doesn't need Windows' HEIC decoder
        File.WriteAllBytes(Photo(1), [0, 0, 0, 24, .. "ftypheic"u8, 0, 0, 0, 0, .. "mif1heic"u8]);
        Directory.CreateDirectory(HeifImages.CacheFolder);
        SaveRedBlue(HeifImages.CachedPath(Photo(1)), 800, 400);
        using (var c = new SqliteConnection("Data Source=" + data.MetaFile + ";Pooling=False"))
        {
            c.Open();
            using var command = new SqliteCommand("UPDATE Metadata SET `all` = @all", c);
            command.Parameters.AddWithValue("@all", "Model\tTest camera\r\nOrientation\tRotate 90 CW\r\nOrientation\t6\r\n");
            command.ExecuteNonQuery();
        }
        using var photo = Load()!;
        Assert.Equal(new Size(56, 112), photo.Size);
        AssertRed(photo.GetPixel(28, 20));
    }

    [Fact]
    public void MissingAndDamagedFiles_AreSkipped()
    {
        data.SeedIndex(5);
        File.WriteAllText(Photo(2), "not a photo");
        SaveRedBlue(Photo(4), 400, 200);
        for (int i = 0; i < 10; i++) // whatever the random order
        {
            using var photo = Load();
            Assert.NotNull(photo);
        }
    }

    [Fact]
    public void WithoutAnIndex_OrPhotos_ThereIsNone_AndNothingIsCreated()
    {
        Assert.Null(Load());
        Assert.False(File.Exists(data.StoreFile));
        Assert.False(File.Exists(data.MetaFile));
        data.SeedIndex(0);
        Assert.Null(Load());
        File.WriteAllText(data.StoreFile, "not a database, but long enough to look at it properly " + new string('x', 2000));
        Assert.Null(Load());
    }

    [Fact]
    public void TheLogo_AndName_AreDrawn()
    {
        using var image = new Bitmap(Box.Width, Box.Height);
        using (var g = Graphics.FromImage(image))
        {
            g.Clear(Color.Black);
            PreviewWindow.DrawLogo(g, Box);
        }
        int Lit(int top, int bottom)
        {
            int n = 0;
            for (int y = top; y < bottom; y++) for (int x = 0; x < Box.Width; x++) if (image.GetPixel(x, y).GetBrightness() > 0.2) n++;
            return n;
        }
        Assert.True(Lit(0, 62) > 200, "no logo");
        Assert.True(Lit(66, Box.Height) > 50, "no name");
    }

    [Theory]
    [InlineData(@"""C:\Program Files\abc\RPS5.exe"" /p 1234", true)]
    [InlineData(@"C:\abc\RPS5.exe /P:1234", true)]
    [InlineData(@"""C:\abc\RPS5.exe"" -p 1234", true)]
    [InlineData(@"""C:\Program Files /p \RPS5.exe"" /s", false)]
    [InlineData(@"""C:\Program Files\abc\RPS5.exe"" /c:5900646", false)]
    [InlineData(@"""C:\Program Files\abc\RPS5.exe"" /S", false)]
    [InlineData(@"""C:\Program Files\abc\RPS5.exe""", false)]
    [InlineData(null, false)]
    public void PreviewCommandLines(string? commandLine, bool preview) => Assert.Equal(preview, PreviewWindow.IsPreviewCommandLine(commandLine));
}
