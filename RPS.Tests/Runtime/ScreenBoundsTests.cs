using System.Drawing;
using System.Windows.Forms;
using RPS;

namespace RPS.Tests.Runtime;

/// <summary>
/// Screensaver windows are created at the main display's scale. On a screen with another scale (150% beside 100%)
/// WinForms resized them by the difference (ScaleContainerForDpi), so they were bigger than their screen and the photo
/// was off centre and cut off. They must keep covering exactly their screen.
/// </summary>
public class ScreenBoundsTests
{
    // Inside the real screen: Windows limits a window to about the size of the screens it is on
    static readonly Rectangle ScreenRect = new Rectangle(Screen.PrimaryScreen!.Bounds.X + 40, Screen.PrimaryScreen.Bounds.Y + 30, 640, 360);

    static void OnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "timed out");
        if (error != null) throw new Exception("failed on the UI thread", error);
    }

    static void AssertKeepsScreen(Form form)
    {
        Assert.Equal(ScreenRect, form.Bounds);
        // What WinForms does on a DPI change from 96 to 144: scale the window by 1.5 to the suggested rectangle
        form.Scale(new SizeF(1.5f, 1.5f));
        Assert.Equal(ScreenRect, form.Bounds);
        form.Bounds = new Rectangle(ScreenRect.X, ScreenRect.Y, 960, 540);
        Assert.Equal(ScreenRect, form.Bounds);
        form.Size = new Size(100, 100);
        Assert.Equal(ScreenRect, form.Bounds);
    }

    [Fact]
    public void BlackScreen_KeepsCoveringItsScreen()
    {
        OnSta(() =>
        {
            using var form = new BlackScreen(ScreenRect, 2, null!);
            _ = form.Handle;
            AssertKeepsScreen(form);
        });
    }

    [Fact]
    public void Monitor_KeepsCoveringItsScreen()
    {
        OnSta(() =>
        {
            using var form = new RPS.Monitor(ScreenRect, 0, 2, null!);
            _ = form.Handle;
            AssertKeepsScreen(form);
        });
    }
}
