using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RPS.Tests.EndToEnd;

/// <summary>
/// "WebView2 Initialization Error ... Operation aborted (0x80004004 (E_ABORT))" when RPS was closed (a moving mouse, a
/// key) while WebView2 was still starting. It has to exit without a word.
/// </summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")]
public class CloseWhileStartingTests
{
    delegate bool EnumProc(IntPtr hwnd, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    const uint WM_CLOSE = 0x0010, WM_KEYDOWN = 0x0100;
    const int Escape = 0x1B;

    static List<(IntPtr hwnd, string title)> Windows(Process p)
    {
        var found = new List<(IntPtr, string)>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint pid);
            if (pid != p.Id || !IsWindowVisible(h)) return true;
            var text = new StringBuilder(256);
            GetWindowText(h, text, 256);
            if (text.Length > 0) found.Add((h, text.ToString()));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [Theory]
    [InlineData("/s")]
    [InlineData("/c")]
    public void ClosedWhileStarting_ExitsWithoutAnError(string mode)
    {
        // WebView2 takes a different time to start on every computer, so close at several moments
        foreach (int delay in new[] { 0, 100, 200, 400, 700 })
        {
            using var data = new TestDataFolder();
            data.SetSetting("mouseSensitivity", "none");
            data.SetSetting("wallpaperChange", "never");
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "RPS5.exe"), mode) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
            start.Environment["RPS_DATA_FOLDER"] = data.Folder;
            using var process = Process.Start(start)!;
            try
            {
                var watch = Stopwatch.StartNew();
                List<(IntPtr hwnd, string title)> windows;
                while ((windows = Windows(process)).Count == 0)
                {
                    Assert.False(process.HasExited, "RPS5 exited before it showed a window");
                    Assert.True(watch.Elapsed.TotalSeconds < 30, "no window");
                    Thread.Sleep(10);
                }
                Thread.Sleep(delay);
                // As a user does: Escape ends the slideshow on all monitors, the X closes the settings
                if (mode == "/s") PostMessage(windows[0].hwnd, WM_KEYDOWN, Escape, IntPtr.Zero);
                else PostMessage(windows[0].hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                watch.Restart();
                while (!process.WaitForExit(100))
                {
                    string? error = Windows(process).Select(w => w.title).FirstOrDefault(t => t.Contains("Error"));
                    Assert.True(error == null, $"closed after {delay} ms: showed '{error}'");
                    Assert.True(watch.Elapsed.TotalSeconds < 20, $"closed after {delay} ms: still running, windows: " + string.Join(", ", Windows(process).Select(w => w.title)));
                }
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                    process.WaitForExit(10000);
                }
                Thread.Sleep(1000); // WebView2's browser processes hold the data folder a little longer
            }
        }
    }
}
