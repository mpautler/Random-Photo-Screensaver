using System.Drawing;
using RPS;

namespace RPS.Tests.Runtime;

/// <summary>"Exit on mouse movement: Custom": distance moved within half a second, in device-independent pixels.</summary>
public class MouseExitDetectorTests
{
    /// <summary>Moves the pointer in steps of (dx, dy) every <paramref name="everyMs"/>; the time of the first exit, or null.</summary>
    static long? Move(MouseExitDetector d, int steps, int dx, int dy, int everyMs, Point? start = null, long startMs = 1000)
    {
        var p = start ?? new Point(500, 500);
        long t = startMs;
        if (d.Moved(p, t)) return t;
        for (int i = 0; i < steps; i++)
        {
            p.Offset(dx, dy);
            t += everyMs;
            if (d.Moved(p, t)) return t;
        }
        return null;
    }

    [Theory]
    [InlineData(1, 20)]
    [InlineData(5, 93)]
    [InlineData(10, 640)]
    public void Levels_GoFromANudgeToMostOfAScreen(int level, double pixels)
    {
        Assert.Equal(pixels, MouseExitDetector.DistanceForLevel(level));
    }

    [Fact]
    public void Levels_AlwaysNeedMoreMovement()
    {
        for (int level = MouseExitDetector.MinLevel; level < MouseExitDetector.MaxLevel; level++)
            Assert.True(MouseExitDetector.DistanceForLevel(level + 1) > MouseExitDetector.DistanceForLevel(level), "level " + level);
    }

    [Theory]
    [InlineData("7", 7)]
    [InlineData(" 3 ", 3)]
    [InlineData("0", 1)]
    [InlineData("25", 10)]
    [InlineData("", MouseExitDetector.DefaultLevel)]
    [InlineData(null, MouseExitDetector.DefaultLevel)]
    [InlineData("abc", MouseExitDetector.DefaultLevel)]
    public void ParseLevel_ClampsAndDefaults(string? stored, int level)
    {
        Assert.Equal(level, MouseExitDetector.ParseLevel(stored!));
    }

    [Fact]
    public void ADeliberateMove_Exits()
    {
        var d = new MouseExitDetector(5); // 93 px
        // 10 px every 16 ms: 160 ms for 100 px
        Assert.NotNull(Move(d, 20, 10, 0, 16));
    }

    [Fact]
    public void ASlowDrift_DoesNotExit()
    {
        var d = new MouseExitDetector(5); // 93 px within 500 ms
        // 5 px every 100 ms: only 25 px in any half second, 500 px in total
        Assert.Null(Move(d, 100, 5, 0, 100));
    }

    [Fact]
    public void ABump_BackAndForth_DoesNotExit()
    {
        var d = new MouseExitDetector(5);
        var p = new Point(500, 500);
        long t = 0;
        for (int i = 0; i < 60; i++)
        {
            t += 16;
            p.Offset(i % 2 == 0 ? 40 : -40, 0); // jitters 40 px either side, many times a second
            Assert.False(d.Moved(p, t), "exited at " + t);
        }
    }

    [Fact]
    public void Diagonal_UsesTheRealDistance()
    {
        var d = new MouseExitDetector(5); // 93 px
        // 60 px right and 60 px down: under 93 on each axis, 85 px along the diagonal: stays
        Assert.Null(Move(d, 6, 10, 10, 16));
        d.Reset();
        // 70 and 70: 99 px: exits
        Assert.NotNull(Move(d, 7, 10, 10, 16, startMs: 5000));
    }

    [Fact]
    public void HowOftenMovesAreReported_DoesNotMatter()
    {
        // The same 100 px in 200 ms, reported 8 times or 200 times
        Assert.NotNull(Move(new MouseExitDetector(5), 8, 13, 0, 25));
        Assert.NotNull(Move(new MouseExitDetector(5), 200, 1, 0, 1));
        // and reported twice per position (the window and the page both report it)
        var d = new MouseExitDetector(5);
        var p = new Point(0, 0);
        bool exited = false;
        for (int i = 0; i < 20 && !exited; i++) { p.Offset(6, 0); exited = d.Moved(p, i * 16) | d.Moved(p, i * 16 + 1); }
        Assert.True(exited);
    }

    [Fact]
    public void DisplayScaling_IsTakenIntoAccount()
    {
        // 120 physical pixels: past 93 at 100%, 80 device-independent pixels at 150%
        Assert.NotNull(Move(new MouseExitDetector(5, _ => 1.0), 12, 10, 0, 16));
        Assert.Null(Move(new MouseExitDetector(5, _ => 1.5), 12, 10, 0, 16));
    }

    [Fact]
    public void Reset_ForgetsEarlierMoves()
    {
        var d = new MouseExitDetector(5);
        Assert.False(d.Moved(new Point(0, 0), 0));
        d.Reset();
        Assert.False(d.Moved(new Point(200, 0), 10)); // would have exited without the reset
    }

    [Fact]
    public void AnInvalidScale_CountsAs100Percent()
    {
        var d = new MouseExitDetector(1, _ => double.NaN); // 20 px
        Assert.False(d.Moved(new Point(0, 0), 0));
        Assert.True(d.Moved(new Point(25, 0), 16));
    }
}
