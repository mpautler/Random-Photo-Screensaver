#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RPS {
    /// <summary>
    /// What the screensaver shows on each screen (Monitors tab, "displayM1", "displayM2", ...): photos, a black screen,
    /// or nothing, so the desktop stays visible there.
    /// </summary>
    public static class MonitorDisplay {
        public const string Photos = "photos";
        public const string Black = "black";
        public const string Desktop = "desktop";

        /// <summary>The setting's value for a screen; anything unknown or missing shows photos.</summary>
        public static string Normalize(string? value) {
            switch ((value ?? "").Trim().ToLowerInvariant()) {
                case Black: return Black;
                case Desktop: return Desktop;
                default: return Photos;
            }
        }

        /// <summary>
        /// The display of each screen from the saved settings (index 0 is Windows' first screen). At least one screen
        /// shows photos: when none is set to, the first screen does.
        /// </summary>
        public static string[] Plan(IReadOnlyList<string?> settings) {
            var plan = new string[settings.Count];
            bool anyPhotos = false;
            for (int i = 0; i < settings.Count; i++) {
                plan[i] = Normalize(settings[i]);
                anyPhotos |= plan[i] == Photos;
            }
            if (!anyPhotos && plan.Length > 0) plan[0] = Photos;
            return plan;
        }
    }

    /// <summary>
    /// A black window covering a screen that is set to show no photos. Keys go to the screensaver like those on a monitor
    /// page; mouse moves and clicks reach it through the application's mouse message filter (this is RPS's own window).
    /// </summary>
    public sealed class BlackScreen : Form {
        readonly Screensaver screensaver;

        public BlackScreen(Rectangle bounds, int screenNumber, Screensaver screensaver) {
            this.screensaver = screensaver;
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.Manual;
            this.ShowInTaskbar = false;
            this.BackColor = Color.Black;
            this.Bounds = bounds;
            this.Text = "Screen " + screenNumber + " " + AppSettings.Name;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
            this.screensaver.KeyDownFromPage(keyData);
            return true;
        }
    }
}
