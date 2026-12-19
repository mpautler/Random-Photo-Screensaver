using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace RPS {
    /// <summary>
    /// "Exit on mouse movement: Custom". Exits when the pointer moves at least a set distance within a short time
    /// (<see cref="Window"/>), measured in device-independent pixels (96 per inch at 100% scaling), so it behaves the
    /// same on every monitor, scaling, mouse and however often moves are reported. A bump or a slow drift stays below it;
    /// a deliberate move goes past it.
    ///
    /// The presets (Sensitive, Normal, Insensitive) keep their original check: the jump between two consecutive mouse
    /// messages (0, 10 and 50 pixels).
    /// </summary>
    public class MouseExitDetector {
        public const int MinLevel = 1;
        public const int MaxLevel = 10;
        public const int DefaultLevel = 5;

        /// <summary>How long moves are added up for.</summary>
        public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(500);

        /// <summary>
        /// Distance (device-independent pixels) to move within <see cref="Window"/> to exit, per level: 1 is a short
        /// nudge (20 px, about 5 mm), 10 most of a screen (640 px), doubling about every two levels.
        /// </summary>
        public static double DistanceForLevel(int level) {
            level = Math.Clamp(level, MinLevel, MaxLevel);
            return Math.Round(20 * Math.Pow(2, (level - MinLevel) * 5.0 / (MaxLevel - MinLevel)));
        }

        /// <summary>The level stored in the mouseSensitivityLevel setting; the default if missing or not a number.</summary>
        public static int ParseLevel(string value) {
            return int.TryParse(value?.Trim(), out int level) ? Math.Clamp(level, MinLevel, MaxLevel) : DefaultLevel;
        }

        readonly double distance;
        readonly Func<Point, double> scaleAt;
        readonly Queue<(long time, PointF point)> recent = new Queue<(long, PointF)>();

        /// <param name="level">1 (exits on a short nudge) to 10 (needs a long, quick move).</param>
        /// <param name="scaleAt">Display scaling at a screen point (1.0 at 100%, 1.5 at 150%); <see cref="MonitorScale"/>.</param>
        public MouseExitDetector(int level, Func<Point, double> scaleAt = null) {
            this.distance = DistanceForLevel(level);
            this.scaleAt = scaleAt ?? (p => 1.0);
        }

        public double Distance => this.distance;

        /// <summary>Forget earlier moves (the settings window was shown, the pointer was moved by RPS, ...).</summary>
        public void Reset() {
            this.recent.Clear();
        }

        /// <summary>
        /// A pointer position (physical screen pixels) at a time in milliseconds. True when, within the last
        /// <see cref="Window"/>, the pointer has been at least <see cref="Distance"/> away from where it is now.
        /// </summary>
        public bool Moved(Point position, long timeMs) {
            double scale = this.scaleAt(position);
            if (scale <= 0 || double.IsNaN(scale)) scale = 1;
            var p = new PointF((float)(position.X / scale), (float)(position.Y / scale));
            while (this.recent.Count > 0 && timeMs - this.recent.Peek().time > Window.TotalMilliseconds) this.recent.Dequeue();
            bool moved = false;
            foreach (var (_, q) in this.recent) {
                double dx = p.X - q.X, dy = p.Y - q.Y;
                if (dx * dx + dy * dy >= this.distance * this.distance) {
                    moved = true;
                    break;
                }
            }
            this.recent.Enqueue((timeMs, p));
            return moved;
        }

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        /// <summary>Display scaling of the monitor at a screen point (effective DPI / 96); 1 if it can't be read.</summary>
        public static double MonitorScale(Point p) {
            try {
                IntPtr monitor = MonitorFromPoint(new POINT { X = p.X, Y = p.Y }, 2 /* MONITOR_DEFAULTTONEAREST */);
                if (GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out uint dpiX, out _) == 0 && dpiX > 0) return dpiX / 96.0;
            } catch (Exception) {
                // shcore.dll missing (not on Windows 10/11): treat as 100%
            }
            return 1.0;
        }
    }
}
