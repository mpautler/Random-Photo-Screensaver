using System.Collections.Generic;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>Supported formats and matching file names against the extension lists of the Media settings.</summary>
    public class MediaFormatsTests {
        [Theory]
        [InlineData(".jpg .jpeg .png", @"C:\p\a.JPG", true)]
        [InlineData(".jpg .jpeg .png", @"\\nas\p\a.jpeg", true)]
        [InlineData(".jpg,.png;.gif", @"C:\p\a.gif", true)]
        [InlineData("jpg png", @"C:\p\a.png", true)]
        [InlineData("*.webp", @"C:\p\a.webp", true)]
        // The legacy substring test matched all of these
        [InlineData(".jpg .jpeg .png", @"C:\p\a.jp", false)]
        [InlineData(".tiff", @"C:\p\a.tif", false)]
        [InlineData(".mp4 .mov", @"C:\p\README", false)]
        [InlineData(".mp4 .mov", @"C:\p\a.", false)]
        [InlineData(".mp4 .mov", @"C:\p.mp4\file", false)]
        [InlineData("", @"C:\p\a.jpg", false)]
        [InlineData(null, @"C:\p\a.jpg", false)]
        [InlineData(".jpg", null, false)]
        public void HasExtension_matches_whole_extensions(string? list, string? path, bool expected) {
            Assert.Equal(expected, MediaFormats.HasExtension(list!, path!));
        }

        [Fact]
        public void Defaults_are_all_supported() {
            Assert.Empty(MediaFormats.UnsupportedExtensions(MediaFormats.DefaultImageExtensions, false));
            Assert.Empty(MediaFormats.UnsupportedExtensions(MediaFormats.DefaultVideoExtensions, true));
            Assert.Contains(".webp", MediaFormats.ParseList(MediaFormats.DefaultImageExtensions));
            Assert.Contains(".avif", MediaFormats.ParseList(MediaFormats.DefaultImageExtensions));
        }

        [Fact]
        public void Formats_IE_left_to_Windows_are_reported_unsupported() {
            Assert.Equal(new[] { ".tif", ".wmp" }, MediaFormats.UnsupportedExtensions(".jpg .wmp .tif .png", false));
            Assert.Equal(new[] { ".avi", ".mpeg", ".mpg", ".wmv" }, MediaFormats.UnsupportedExtensions(".avi .wmv .mov .mp4 .mpeg .mpg", true));
        }

        [Fact]
        public void Every_shown_format_has_a_content_type() {
            foreach (var ext in MediaFormats.BrowserImageExtensions) Assert.StartsWith("image/", PhotoServer.ContentTypeFor("x" + ext));
            foreach (var ext in MediaFormats.BrowserVideoExtensions) Assert.StartsWith("video/", PhotoServer.ContentTypeFor("x" + ext));
        }

        [Theory]
        [InlineData("imageExtensions", ".gif .png .jpeg .jpg .bmp .wmp .svg", MediaFormats.DefaultImageExtensions)]
        [InlineData("imageExtensions", ".gif .png .jpeg .jpg .bmp .svg", MediaFormats.DefaultImageExtensions)]
        [InlineData("imageExtensions", ".jpg .jpeg .png .gif .bmp .webp .avif .svg", MediaFormats.DefaultImageExtensions)] // 5.0: HEIC added
        [InlineData("videoExtensions", ".avi .wmv .mov .mp4 .mpeg .mpg", MediaFormats.DefaultVideoExtensions)]
        [InlineData("videoExtensions", " .AVI .wmv  .mov .mp4 .mpeg .mpg ", MediaFormats.DefaultVideoExtensions)]
        // Changed by the user: kept, also when it lists formats that can't be shown
        [InlineData("imageExtensions", ".jpg .png .tif", ".jpg .png .tif")]
        [InlineData("videoExtensions", ".mp4 .avi", ".mp4 .avi")]
        [InlineData("videoExtensions", "", "")]
        public void Old_default_lists_are_upgraded_custom_lists_kept(string key, string saved, string expected) {
            var settings = new Dictionary<string, object> { { key, saved } };
            MediaFormats.UpgradeExtensionSettings(settings);
            Assert.Equal(expected, settings[key]);
        }

        [Fact]
        public void Missing_lists_get_the_defaults() {
            var settings = new Dictionary<string, object> { { "videoExtensions", null! } };
            Assert.True(MediaFormats.UpgradeExtensionSettings(settings));
            Assert.Equal(MediaFormats.DefaultImageExtensions, settings["imageExtensions"]);
            Assert.Equal(MediaFormats.DefaultVideoExtensions, settings["videoExtensions"]);
            Assert.False(MediaFormats.UpgradeExtensionSettings(settings));
        }

        [Theory]
        [InlineData(@"C:\p\a.jpg", true)]
        [InlineData(@"C:\p\a.TIF", true)]
        [InlineData(@"C:\p\a.webp", false)]
        [InlineData(@"C:\p\a.svg", false)]
        [InlineData(@"C:\p\a.mp4", false)]
        public void Wallpaper_uses_only_formats_System_Drawing_reads(string path, bool expected) {
            Assert.Equal(expected, MediaFormats.WallpaperImageExtensions.Contains(System.IO.Path.GetExtension(path)));
        }
    }
}
