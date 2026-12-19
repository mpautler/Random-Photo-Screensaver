using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>HEIC photos (also named .jpg) are recognised by their content and shown from a JPEG copy.</summary>
    [Collection("HeifCache")] // HeifImages.CacheFolder is shared
    public class HeifImagesTests : IDisposable {
        readonly string dir = Path.Combine(Path.GetTempPath(), "rps-heif-" + Guid.NewGuid().ToString("N"));
        readonly string originalCache = HeifImages.CacheFolder;

        public HeifImagesTests() {
            Directory.CreateDirectory(dir);
            HeifImages.CacheFolder = Path.Combine(dir, "cache");
        }

        public void Dispose() {
            HeifImages.CacheFolder = originalCache;
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }

        /// <summary>An ISO media file type box: size, "ftyp", major brand, version, compatible brands.</summary>
        static byte[] Ftyp(string major, params string[] compatible) {
            int size = 16 + 4 * compatible.Length;
            var bytes = new byte[size + 8];
            bytes[3] = (byte)size;
            Encoding.ASCII.GetBytes("ftyp" + major + "\0\0\0\0" + string.Concat(compatible)).CopyTo(bytes, 4);
            return bytes;
        }

        [Theory]
        [InlineData("heic", new string[] { "mif1", "heic" }, true)]    // phones (the photo that was skipped)
        [InlineData("heix", new string[] { "mif1" }, true)]
        [InlineData("mif1", new string[] { "mif1", "heic" }, true)]    // generic HEIF major brand
        [InlineData("mif1", new string[] { "mif1", "avif" }, false)]   // AVIF: the browser shows it
        [InlineData("avif", new string[] { "mif1", "avif" }, false)]
        [InlineData("isom", new string[] { "isom", "mp41" }, false)]   // MP4 video
        [InlineData("qt  ", new string[] { "qt  " }, false)]           // QuickTime .mov
        public void Recognises_HEIC_by_its_file_type_box(string major, string[] compatible, bool expected) {
            byte[] head = Ftyp(major, compatible);
            Assert.Equal(expected, HeifImages.IsHeifHeader(head, head.Length));
        }

        [Fact]
        public void A_JPEG_is_not_HEIC() {
            byte[] jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1 };
            Assert.False(HeifImages.IsHeifHeader(jpeg, jpeg.Length));
            string path = Path.Combine(dir, "photo.jpg");
            File.WriteAllBytes(path, jpeg);
            Assert.False(HeifImages.IsHeif(path));
            Assert.Null(HeifImages.DisplayPath(path));
            Assert.False(HeifImages.IsHeif(Path.Combine(dir, "missing.jpg")));
        }

        [Fact]
        public void A_HEIC_file_that_cant_be_decoded_is_left_to_be_skipped() {
            // A HEIC header with no image: no JPEG, the original is shown (and skipped) as before
            string path = Path.Combine(dir, "IMG_1.jpg");
            File.WriteAllBytes(path, Ftyp("heic", "mif1", "heic"));
            Assert.True(HeifImages.IsHeif(path));
            Assert.Null(HeifImages.DisplayPath(path));
            Assert.Null(HeifImages.DisplayPath(path)); // not tried again
            Assert.False(Directory.Exists(HeifImages.CacheFolder) && Directory.GetFiles(HeifImages.CacheFolder).Length > 0);
        }

        [Fact]
        public void Windows_decoder_output_is_saved_as_a_JPEG_of_the_same_size() {
            // Any format WIC decodes goes the same way as HEIC; PNG is on every PC
            string png = Path.Combine(dir, "source.png");
            using (var bitmap = new Bitmap(30, 20)) {
                using (var g = Graphics.FromImage(bitmap)) g.Clear(Color.Red);
                bitmap.Save(png, ImageFormat.Png);
            }
            string jpg = Path.Combine(dir, "out.jpg");
            HeifImages.ConvertToJpeg(png, jpg);
            using var result = Image.FromFile(jpg);
            Assert.Equal(ImageFormat.Jpeg.Guid, result.RawFormat.Guid);
            Assert.Equal(new Size(30, 20), result.Size);
            var pixel = ((Bitmap)result).GetPixel(15, 10);
            Assert.True(pixel.R > 200 && pixel.G < 60 && pixel.B < 60, "colour " + pixel);
        }

        [Fact]
        public void Cache_file_changes_when_the_photo_changes() {
            string path = Path.Combine(dir, "a.jpg");
            File.WriteAllText(path, "one");
            string first = HeifImages.CachedPath(path);
            Assert.Equal(first, HeifImages.CachedPath(path));
            Assert.StartsWith(HeifImages.CacheFolder, first);
            File.WriteAllText(path, "two, longer");
            Assert.NotEqual(first, HeifImages.CachedPath(path));
        }

        [Fact]
        public void HEIC_extensions_are_listed_shown_and_used_for_the_wallpaper() {
            Assert.Contains(".heic", MediaFormats.ParseList(MediaFormats.DefaultImageExtensions));
            Assert.Contains(".heif", MediaFormats.ParseList(MediaFormats.DefaultImageExtensions));
            Assert.Empty(MediaFormats.UnsupportedExtensions(".jpg .heic .HEIF", false));
            Assert.Contains(".HEIC", MediaFormats.ConvertedImageExtensions); // the wallpaper accepts these too
        }
    }
}
