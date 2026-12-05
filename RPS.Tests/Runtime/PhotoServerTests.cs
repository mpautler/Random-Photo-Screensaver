using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>Photo URLs for any drive or network share, and byte ranges for video seeking.</summary>
    public class PhotoServerTests {
        [Theory]
        [InlineData(@"C:\Users\me\Pictures\holiday.jpg")]
        [InlineData(@"\\nas\photos\2024\photo #1 100% ?.jpg")]
        [InlineData(@"Z:\Mapped drive\café & ünïcode.png")]
        [InlineData(@"E:\USB\a+b=c;d,e.mp4")]
        public void Url_round_trips_any_path(string path) {
            string url = PhotoServer.UrlFor(path);
            Assert.StartsWith("https://rps-file.local/media?path=", url);
            Assert.DoesNotContain("#", url);
            Assert.DoesNotContain(" ", url);
            Assert.Equal(path, PhotoServer.PathFromUrl(url));
        }

        [Theory]
        [InlineData("https://rps-monitor0.local/monitor.html")]
        [InlineData("https://rps-file.local/other?path=C%3A%5Cx.jpg")]
        [InlineData("https://rps-file.local/media?path=relative%5Cx.jpg")]
        [InlineData(null)]
        public void Other_urls_are_not_served(string? url) {
            Assert.Null(PhotoServer.PathFromUrl(url));
        }

        [Theory]
        [InlineData("bytes=0-9", 100, true, 0, 9)]
        [InlineData("bytes=10-", 100, true, 10, 99)]
        [InlineData("bytes=-20", 100, true, 80, 99)]
        [InlineData("bytes=90-500", 100, true, 90, 99)]
        [InlineData("bytes=100-", 100, false, 0, 99)]
        [InlineData("bytes=5-2", 100, false, 0, 99)]
        [InlineData("bytes=0-1,5-6", 100, false, 0, 99)]
        [InlineData("items=0-9", 100, false, 0, 99)]
        [InlineData(null, 100, false, 0, 99)]
        public void Ranges(string? header, long length, bool partial, long start, long end) {
            Assert.Equal(partial, PhotoServer.TryParseRange(header, length, out long s, out long e));
            Assert.Equal(start, s);
            Assert.Equal(end, e);
        }

        /// <summary>Open-ended ranges of large videos are answered in pieces, so RPS doesn't run out of memory.</summary>
        [Theory]
        [InlineData(0, 2_500_000_000L - 1, 4 * 1024 * 1024 - 1)]
        [InlineData(1_000_000_000L, 2_500_000_000L - 1, 1_000_000_000L + 4 * 1024 * 1024 - 1)]
        [InlineData(0, 99, 99)]
        [InlineData(2_499_999_000L, 2_500_000_000L - 1, 2_500_000_000L - 1)]
        public void Large_ranges_are_answered_in_pieces(long start, long end, long expectedEnd) {
            Assert.Equal(expectedEnd, PhotoServer.LimitRangeEnd(start, end));
        }

        [Theory]
        [InlineData(@"C:\a.JPG", "image/jpeg")]
        [InlineData(@"C:\a.mp4", "video/mp4")]
        [InlineData(@"C:\a.unknown", "application/octet-stream")]
        public void Content_types(string path, string type) {
            Assert.Equal(type, PhotoServer.ContentTypeFor(path));
        }
    }
}
