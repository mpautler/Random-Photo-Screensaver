#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Data.Sqlite;

namespace RPS {
    /// <summary>
    /// /p: the little monitor in Windows' Screen Saver Settings. One random photo from the photo index, or the logo and
    /// name if there is none. Deliberately not the screensaver: no WebView2, ExifTool or folder scan, and the databases are
    /// only read. Windows starts and kills previews whenever it likes (also right before it opens the settings), and a full
    /// screensaver in here got in the way of the settings window.
    /// </summary>
    public sealed class PreviewWindow : Form {
        /// <summary>The box stays black this long while the photo loads; then the logo shows until it is there.</summary>
        const int LogoDelayMs = 1500;

        readonly IntPtr box;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 250 };
        readonly Stopwatch sinceStart = Stopwatch.StartNew();
        Bitmap? photo;
        bool showLogo;

        /// <summary>Runs the preview in this window until it goes away.</summary>
        internal static void Run(IntPtr box) {
            if (!IsWindow(box)) return;
            using (var window = new PreviewWindow(box)) {
                // The box can close while we start; then there is nothing to preview (and no window to leave on the desktop)
                if (!window.Attach()) return;
                window.Show();
                window.timer.Start();
                window.LoadPhoto();
                Application.Run();
            }
        }

        PreviewWindow(IntPtr box) {
            this.box = box;
            this.FormBorderStyle = FormBorderStyle.None;
            this.AutoScaleMode = AutoScaleMode.None;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.Manual;
            this.BackColor = Color.Black;
            this.DoubleBuffered = true;
            this.Text = AppSettings.Name;
            this.timer.Tick += this.OnTick;
        }

        /// <summary>Don't take the focus from the Screen Saver Settings dialog.</summary>
        protected override bool ShowWithoutActivation => true;

        bool Attach() {
            SetWindowLong(this.Handle, GWL_STYLE, (GetWindowLong(this.Handle, GWL_STYLE) & ~WS_POPUP) | WS_CHILD);
            SetParent(this.Handle, this.box);
            if (GetAncestor(this.Handle, GA_PARENT) != this.box || !GetClientRect(this.box, out RECT r)) return false;
            this.Bounds = new Rectangle(0, 0, r.Right, r.Bottom);
            return true;
        }

        void OnTick(object? sender, EventArgs e) {
            // Windows destroys our window along with the box
            if (!IsWindow(this.box) || !this.IsHandleCreated) {
                this.timer.Stop();
                Application.ExitThread();
                return;
            }
            if (this.photo == null && !this.showLogo && this.sinceStart.ElapsedMilliseconds >= LogoDelayMs) this.ShowLogo();
        }

        /// <summary>Screen Saver Settings closes the preview's window (WM_CLOSE) before its own: that ends the preview too.</summary>
        protected override void OnFormClosed(FormClosedEventArgs e) {
            base.OnFormClosed(e);
            Application.ExitThread();
        }

        void ShowLogo() {
            this.showLogo = true;
            this.Invalidate();
        }

        /// <summary>In the background: a photo on a sleeping drive or an offline network share can take a long time.</summary>
        void LoadPhoto() {
            Size size = this.ClientSize;
            var thread = new Thread(() => {
                Bitmap? loaded = null;
                try {
                    loaded = PreviewPhoto.Load(size);
                } catch (Exception e) {
                    Debug.WriteLine("[Preview] " + e.Message);
                }
                try {
                    this.BeginInvoke(new Action(() => {
                        this.photo = loaded;
                        if (loaded == null) this.ShowLogo();
                        else this.Invalidate();
                    }));
                } catch (InvalidOperationException) {
                    loaded?.Dispose(); // the box closed meanwhile
                }
            }) { IsBackground = true, Name = "Preview photo" };
            thread.Start();
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if (this.photo != null) {
                e.Graphics.DrawImage(this.photo, (this.ClientSize.Width - this.photo.Width) / 2, (this.ClientSize.Height - this.photo.Height) / 2,
                    this.photo.Width, this.photo.Height);
            } else if (this.showLogo) {
                DrawLogo(e.Graphics, this.ClientSize);
            }
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                this.timer.Dispose();
                this.photo?.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>The program's logo with its name below it.</summary>
        public static void DrawLogo(Graphics g, Size box) {
            int side = Math.Min(box.Width, box.Height) * 2 / 5;
            if (side < 1) return;
            int textHeight = Math.Max(1, box.Height / 4);
            int top = (box.Height - side - textHeight) / 2;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (var stream = typeof(PreviewWindow).Assembly.GetManifestResourceStream("rps5.ico")) {
                if (stream != null) {
                    using var icon = new Icon(stream, 256, 256);
                    using var logo = icon.ToBitmap();
                    g.DrawImage(logo, (box.Width - side) / 2, top, side, side);
                }
            }
            using var font = new Font("Segoe UI", Math.Max(6f, box.Height / 13f), GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, AppSettings.Name, font, new Rectangle(0, top + side, box.Width, textHeight), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        /// <summary>
        /// Whether a copy of RPS started with this command line is a preview: the first argument is /p or -p ("/p 1234",
        /// "/p:1234"). The program's own path can contain anything, so it is skipped.
        /// </summary>
        public static bool IsPreviewCommandLine(string? commandLine) {
            return commandLine != null && Regex.IsMatch(commandLine, "^\\s*(\"[^\"]*\"|\\S+)\\s+\"?[/-]p(?![a-z])", RegexOptions.IgnoreCase);
        }

        const int GWL_STYLE = -16;
        const int WS_CHILD = 0x40000000;
        const int WS_POPUP = unchecked((int)0x80000000);
        const uint GA_PARENT = 1;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
        [DllImport("user32.dll")]
        static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")]
        static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr hWnd, int index, int value);
    }

    /// <summary>Picks the preview's photo from the photo index, which is only read.</summary>
    public static class PreviewPhoto {
        /// <summary>Photos tried before giving up: videos, missing files and formats System.Drawing can't read are skipped.</summary>
        const int Candidates = 40;

        /// <summary>A random photo from the index, upright and shrunk to fit the box; null if there is none to show.</summary>
        public static Bitmap? Load(Size box) {
            string settings = Constants.selectProgramAppDataFolder(Constants.PersistantConfigFileName);
            if (Setting(settings, ImmichSource.Setting) == ImmichSource.SettingValue) {
                using var source = new ImmichSource();
                return LoadImmich(FileDatabase.StorePath(true), source, box, (Setting(settings, "immichUseFilter") ?? "").Equals("true", StringComparison.OrdinalIgnoreCase));
            }
            return Load(FileDatabase.StorePath(false), FileDatabase.MetaPath(false), box);
        }

        /// <summary>A photo from Immich: any from the index, or one downloaded earlier when the server is off.</summary>
        public static Bitmap? LoadImmich(string storePath, ImmichSource source, Size box, bool filtered) {
            if (box.Width < 1 || box.Height < 1) return null;
            int tries = 0;
            foreach (var (_, path) in RandomPhotos(storePath, filtered ? " WHERE " + FileDatabase.ImmichMatchSQL : "")) {
                if (!Wallpaper.canUseForWallpaper(path)) continue;
                try {
                    // The preview has no EXIF orientation: it is upright
                    return Shrink(source.GetImageAsync(path, false).GetAwaiter().GetResult(), box, null);
                } catch (Exception e) {
                    Debug.WriteLine("[Preview] '" + path + "' skipped: " + e.Message);
                    // Server off: the tries after the first only look among the downloaded pictures
                    if (!source.Offline && ++tries >= 3) return null;
                }
            }
            return null;
        }

        /// <summary>A saved setting; null if it isn't there or the settings can't be read.</summary>
        static string? Setting(string settingsPath, string key) {
            if (!File.Exists(settingsPath)) return null;
            try {
                using var c = OpenReadOnly(settingsPath);
                using var command = new SqliteCommand("SELECT value FROM Setting WHERE key = @key", c);
                command.Parameters.AddWithValue("@key", key);
                return Convert.ToString(command.ExecuteScalar());
            } catch (SqliteException) {
                return null;
            }
        }

        public static Bitmap? Load(string storePath, string metaPath, Size box) {
            if (box.Width < 1 || box.Height < 1) return null;
            foreach (var (id, path) in RandomPhotos(storePath)) {
                if (!Wallpaper.canUseForWallpaper(path)) continue;
                try {
                    if (!File.Exists(path)) continue;
                    // The JPEG copy of a HEIC photo has no EXIF data; the index knows how the photo was held
                    string? converted = HeifImages.DisplayPath(path);
                    return Shrink(converted ?? path, box, converted == null ? null : IndexedOrientation(metaPath, id));
                } catch (Exception e) {
                    Debug.WriteLine("[Preview] '" + path + "' skipped: " + e.Message); // damaged, no access, too large, ...
                }
            }
            return null;
        }

        static SqliteConnection OpenReadOnly(string file) {
            var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5 }.ToString());
            c.Open();
            return c;
        }

        /// <summary>Read in one go, so the index isn't kept locked while photos load.</summary>
        static List<(long id, string path)> RandomPhotos(string storePath, string where = "") {
            var photos = new List<(long, string)>();
            if (!File.Exists(storePath)) return photos;
            try {
                using var c = OpenReadOnly(storePath);
                using var command = new SqliteCommand("SELECT id, path FROM FileNodes WHERE id IN (SELECT id FROM FileNodes" + where + " ORDER BY RANDOM() LIMIT " + Candidates + ") ORDER BY RANDOM()", c);
                using var reader = command.ExecuteReader();
                while (reader.Read()) if (!reader.IsDBNull(1)) photos.Add((reader.GetInt64(0), reader.GetString(1)));
            } catch (SqliteException e) {
                Debug.WriteLine("[Preview] photo index not read: " + e.Message); // no table yet, busy, damaged
            }
            return photos;
        }

        /// <summary>The EXIF orientation (1-8) in the photo's indexed metadata; null if it isn't known.</summary>
        static int? IndexedOrientation(string metaPath, long id) {
            if (!File.Exists(metaPath)) return null;
            try {
                using var c = OpenReadOnly(metaPath);
                using var command = new SqliteCommand("SELECT `all` FROM Metadata WHERE id = @id", c);
                command.Parameters.AddWithValue("@id", id);
                // Listed twice: as text ("Rotate 90 CW") and as a number
                var match = Regex.Match(Convert.ToString(command.ExecuteScalar()) ?? "", @"^Orientation\t([1-8])\r?$", RegexOptions.Multiline);
                return match.Success ? match.Groups[1].Value[0] - '0' : (int?)null;
            } catch (SqliteException) {
                return null;
            }
        }

        static Bitmap Shrink(string path, Size box, int? orientation) {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var image = Image.FromStream(stream, false, false);
            int turn = orientation ?? Wallpaper.ExifOrientation(image);
            // Orientations 5-8 lie on their side: shrink to the box on its side, then turn the small copy
            if (turn >= 5 && turn <= 8) box = new Size(box.Height, box.Width);
            Rectangle fit = Constants.FitIntoBounds(new Rectangle(Point.Empty, image.Size), new Rectangle(Point.Empty, box), false, false);
            var small = new Bitmap(Math.Max(1, fit.Width), Math.Max(1, fit.Height), PixelFormat.Format32bppRgb);
            try {
                using (var g = Graphics.FromImage(small))
                using (var edges = new ImageAttributes()) {
                    edges.SetWrapMode(WrapMode.TileFlipXY); // no dark edge from blending with the outside
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(image, new Rectangle(Point.Empty, small.Size), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, edges);
                }
                small.RotateFlip(Wallpaper.RotateFlipForOrientation(turn));
                return small;
            } catch {
                small.Dispose();
                throw;
            }
        }
    }
}
