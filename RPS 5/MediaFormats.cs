#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RPS {
    /// <summary>
    /// File formats the screensaver can show, and matching of file names against the extension lists in the settings
    /// (Media tab: image, video and RAW extensions).
    /// Slides are shown by WebView2 (Chromium), so these are the formats Chromium decodes. IE handed some formats to
    /// Windows instead (Windows Media Player for .wmv/.avi/.mpg, Windows imaging for JPEG XR .wmp); those are no longer
    /// shown and are skipped with a "format not supported" message if they are still in a custom list.
    /// </summary>
    public static class MediaFormats {
        /// <summary>Image formats WebView2 decodes.</summary>
        public static readonly IReadOnlyCollection<string> BrowserImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".webp", ".avif", ".svg", ".ico",
        };

        /// <summary>
        /// Image formats shown from a JPEG copy made with the Windows decoder (HeifImages). HEIC photos are recognised
        /// by their content, so those named .jpg are converted too.
        /// </summary>
        public static readonly IReadOnlyCollection<string> ConvertedImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".heic", ".heif",
        };

        /// <summary>
        /// Video formats WebView2 plays: H.264 in .mp4/.m4v/.mov, VP8/VP9/AV1 in .webm, Theora in .ogv.
        /// HEVC (H.265, e.g. newer iPhone videos) only plays where the GPU and the Windows HEVC extension support it.
        /// </summary>
        public static readonly IReadOnlyCollection<string> BrowserVideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".mp4", ".m4v", ".mov", ".webm", ".ogv",
        };

        /// <summary>Image formats System.Drawing (GDI+) reads, used to make the desktop wallpaper.</summary>
        public static readonly IReadOnlyCollection<string> WallpaperImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".tif", ".tiff", ".ico",
        };

        public const string DefaultImageExtensions = ".jpg .jpeg .png .gif .bmp .webp .avif .svg .heic .heif";
        public const string DefaultVideoExtensions = ".mp4 .m4v .mov .webm .ogv";

        /// <summary>Defaults of earlier versions, replaced by the new defaults when found unchanged in saved settings.</summary>
        internal static readonly IReadOnlyDictionary<string, string[]> OldDefaults = new Dictionary<string, string[]> {
            // RPS 4 (IE), the first WebView2 builds, and 5.0.0-5.0.1 (before HEIC)
            { "imageExtensions", new[] { ".gif .png .jpeg .jpg .bmp .wmp .svg", ".gif .png .jpeg .jpg .bmp .svg", ".jpg .jpeg .png .gif .bmp .webp .avif .svg" } },
            { "videoExtensions", new[] { ".avi .wmv .mov .mp4 .mpeg .mpg" } },
        };

        /// <summary>
        /// The extensions in a list from the settings (separated by spaces, commas or semicolons), lower case with a
        /// leading dot.
        /// </summary>
        public static HashSet<string> ParseList(string? list) {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(list)) return result;
            foreach (string item in list.Split(new[] { ' ', '\t', '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)) {
                string ext = item.Trim().TrimStart('*').ToLowerInvariant();
                if (ext.Length == 0 || ext == ".") continue;
                result.Add(ext.StartsWith(".") ? ext : "." + ext);
            }
            return result;
        }

        /// <summary>
        /// Whether the file's extension is one of the list's extensions. Whole extensions only: the legacy substring
        /// test also matched partial extensions, e.g. ".jp" or ".tif" against ".jpg .tiff".
        /// </summary>
        public static bool HasExtension(string? list, string? path) {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext) || ext == ".") return false;
            return ParseList(list).Contains(ext);
        }

        /// <summary>Extensions in the list that WebView2 can't show (for the settings page and diagnostics).</summary>
        public static List<string> UnsupportedExtensions(string? list, bool video) {
            var supported = video ? BrowserVideoExtensions : BrowserImageExtensions;
            return ParseList(list).Where(e => !supported.Contains(e) && (video || !ConvertedImageExtensions.Contains(e))).OrderBy(e => e, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Extension lists for saved settings: missing lists get the defaults, lists still at an earlier version's
        /// default get the new default (so .avi/.wmv/.mpg/.wmp stop being indexed only to be skipped, and .webp/.avif
        /// are shown). Lists the user changed are kept. Returns whether anything changed.
        /// </summary>
        public static bool UpgradeExtensionSettings(IDictionary<string, object> settings) {
            bool changed = false;
            foreach (var key in new[] { "imageExtensions", "videoExtensions" }) {
                string newDefault = key == "imageExtensions" ? DefaultImageExtensions : DefaultVideoExtensions;
                settings.TryGetValue(key, out object? value);
                string? current = value == null ? null : Convert.ToString(value)?.Trim();
                if (string.IsNullOrEmpty(current) && value == null) {
                    settings[key] = newDefault;
                    changed = true;
                } else if (current != newDefault && OldDefaults[key].Any(d => ParseList(d).SetEquals(ParseList(current)))) {
                    settings[key] = newDefault;
                    changed = true;
                }
            }
            return changed;
        }
    }
}
