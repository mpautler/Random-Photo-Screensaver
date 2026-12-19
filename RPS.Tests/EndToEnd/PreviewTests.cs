using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace RPS.Tests.EndToEnd;

/// <summary>
/// RPS5.exe /p in a window that stands in for the preview box in Screen Saver Settings: shows a photo or the logo without
/// starting the screensaver, leaves the databases alone, closes with the box and doesn't get in the way of the settings.
/// </summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class PreviewTests
{
    /// <summary>The preview box, on its own UI thread.</summary>
    sealed class Box : IDisposable
    {
        readonly Form form = new() { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(40, 40, 304, 224), BackColor = Color.Lime, ShowInTaskbar = false, TopMost = true };
        readonly Thread thread;
        bool closed;
        public IntPtr Handle { get; private set; }

        public Box()
        {
            using var shown = new ManualResetEventSlim();
            thread = new Thread(() =>
            {
                form.Shown += (_, _) => { Handle = form.Handle; shown.Set(); };
                Application.Run(form);
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(shown.Wait(10000), "no preview box");
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            form.Invoke(form.Close);
            thread.Join(10000);
        }

        public void Dispose() => Close();

        /// <summary>The window RPS put in the box.</summary>
        public IntPtr Child => GetWindow(Handle, 5 /* GW_CHILD */);

        /// <summary>What the child window paints.</summary>
        public Bitmap? Picture()
        {
            IntPtr child = Child;
            if (child == IntPtr.Zero || !GetClientRect(child, out RECT r) || r.Right < 1 || r.Bottom < 1) return null;
            var image = new Bitmap(r.Right, r.Bottom, PixelFormat.Format32bppRgb);
            using var g = Graphics.FromImage(image);
            IntPtr dc = g.GetHdc();
            try { PrintWindow(child, dc, 1 /* PW_CLIENTONLY */); }
            finally { g.ReleaseHdc(dc); }
            return image;
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint command);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr dc, uint flags);

    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    static Process StartPreview(TestDataFolder data, IntPtr box)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "RPS5.exe"), "/p " + box) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        start.Environment["RPS_DATA_FOLDER"] = data.Folder;
        return Process.Start(start)!;
    }

    static void Stop(Process process)
    {
        if (!process.HasExited) process.Kill(true);
        process.WaitForExit(10000);
    }

    static void WaitFor(Box box, Func<Bitmap, bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            using (var picture = box.Picture())
                if (picture != null && condition(picture)) return;
            Thread.Sleep(100);
        }
        Assert.Fail("The preview didn't show " + what);
    }

    static bool IsRed(Color c) => c.R > 200 && c.G < 60 && c.B < 60;

    static void SaveRedPhoto(TestDataFolder data)
    {
        using var photo = new Bitmap(800, 400);
        using (var g = Graphics.FromImage(photo)) g.Clear(Color.Red);
        photo.Save(Path.Combine(data.Photos, "photo1.jpg"), ImageFormat.Jpeg);
    }

    static string[] Files(TestDataFolder data) =>
        Directory.GetFiles(data.Folder, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => f + " " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))).ToArray();

    [Fact]
    public void ShowsAPhoto_WithoutStartingTheScreensaver_AndClosesWithTheBox()
    {
        using var data = new TestDataFolder();
        data.SeedIndex(3); // photos 2 and 3 don't exist
        SaveRedPhoto(data);
        var before = Files(data);
        using var box = new Box();
        using var process = StartPreview(data, box.Handle);
        try
        {
            WaitFor(box, p => IsRed(p.GetPixel(p.Width / 2, p.Height / 2)), "the photo");
            using (var picture = box.Picture()!)
            {
                Assert.Equal(new Size(304, 224), picture.Size);
                Assert.Equal(Color.Black.ToArgb(), picture.GetPixel(152, 10).ToArgb()); // 2:1 photo, black above it
            }
            Thread.Sleep(2000); // a screensaver would have started its browser and scanned the folder by now
            Assert.False(process.HasExited);
            Assert.Equal(before, Files(data)); // no WebView2 data, databases and settings untouched
            box.Close();
            Assert.True(process.WaitForExit(5000), "the preview kept running without its box");
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            Stop(process);
        }
    }

    [Fact]
    public void ShowsTheLogo_WhenThereAreNoPhotos()
    {
        using var data = new TestDataFolder();
        using var box = new Box();
        using var process = StartPreview(data, box.Handle);
        try
        {
            WaitFor(box, p =>
            {
                int lit = 0;
                for (int y = 0; y < p.Height; y += 2) for (int x = 0; x < p.Width; x += 2) if (p.GetPixel(x, y).GetBrightness() > 0.2) lit++;
                return lit > 200;
            }, "the logo");
            Assert.False(File.Exists(data.StoreFile));
        }
        finally
        {
            Stop(process);
        }
    }

    [Fact]
    public void ClosingItsWindow_EndsIt()
    {
        // What Screen Saver Settings does when it closes; its box goes away only after that
        using var data = new TestDataFolder();
        data.SeedIndex(1);
        SaveRedPhoto(data);
        using var box = new Box();
        using var process = StartPreview(data, box.Handle);
        try
        {
            WaitFor(box, p => IsRed(p.GetPixel(p.Width / 2, p.Height / 2)), "the photo");
            PostMessage(box.Child, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
            Assert.True(process.WaitForExit(5000), "the preview kept running without its window");
        }
        finally
        {
            Stop(process);
        }
    }

    [Fact]
    public void WithoutABox_ItExits()
    {
        using var data = new TestDataFolder();
        using var process = StartPreview(data, new IntPtr(0x7ffffff0));
        try { Assert.True(process.WaitForExit(20000), "the preview runs without a box"); }
        finally { Stop(process); }
    }

    [Fact]
    public void TheSettings_OpenedNextToAPreview_AreNotReadOnly()
    {
        using var data = new TestDataFolder();
        data.SeedIndex(3);
        SaveRedPhoto(data);
        using var box = new Box();
        using var process = StartPreview(data, box.Handle);
        try
        {
            WaitFor(box, p => IsRed(p.GetPixel(p.Width / 2, p.Height / 2)), "the photo");
            using var window = ConfigWindow.Open(data);
            Assert.False(process.HasExited);
            // Refused before: "Another copy of Random Photo Screensaver is running"
            string message = window.Eval<string>("window.confirm = function() { return true; }; $('#resetIndex').click(); $('#resetIndexResult').text()");
            Assert.Contains("was emptied", message);
            Assert.Equal(0, data.IndexCounts().photos);
        }
        finally
        {
            Stop(process);
        }
    }
}
