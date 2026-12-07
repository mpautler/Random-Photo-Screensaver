using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>Phone photos are stored landscape with an EXIF orientation; the wallpaper shows them upright.</summary>
    public sealed class WallpaperOrientationTests : IDisposable {
        static readonly Type WallpaperType = typeof(Config).Assembly.GetType("RPS.Wallpaper")!;
        readonly string dir = Directory.CreateTempSubdirectory("rps-wallpaper").FullName;

        public void Dispose() {
            try { Directory.Delete(this.dir, true); } catch (IOException) { }
        }

        static void Apply(Image image) =>
            WallpaperType.GetMethod("ApplyExifOrientation", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { image });

        /// <summary>A 40x20 JPEG, left half red and right half blue, with the given EXIF orientation (0: none).</summary>
        string MakeJpeg(int orientation) {
            string path = Path.Combine(this.dir, "o" + orientation + ".jpg");
            using var bmp = new Bitmap(40, 20);
            using (var g = Graphics.FromImage(bmp)) {
                g.FillRectangle(Brushes.Red, 0, 0, 20, 20);
                g.FillRectangle(Brushes.Blue, 20, 0, 20, 20);
            }
            if (orientation > 0) {
                var item = (PropertyItem)RuntimeHelpers.GetUninitializedObject(typeof(PropertyItem));
                item.Id = 0x0112; item.Type = 3; item.Len = 2; item.Value = BitConverter.GetBytes((ushort)orientation);
                bmp.SetPropertyItem(item);
            }
            bmp.Save(path, ImageFormat.Jpeg);
            return path;
        }

        static bool IsRed(Color c) => c.R > 200 && c.B < 60;
        static bool IsBlue(Color c) => c.B > 200 && c.R < 60;

        [Theory]
        // orientation, width, height after, then the colour expected near the top-left and bottom-right corner
        [InlineData(0, 40, 20, "red", "blue")]
        [InlineData(1, 40, 20, "red", "blue")]
        [InlineData(2, 40, 20, "blue", "red")]  // mirrored
        [InlineData(3, 40, 20, "blue", "red")]  // upside down
        [InlineData(6, 20, 40, "red", "blue")]  // phone held upright: turn 90° clockwise, left side ends on top
        [InlineData(8, 20, 40, "blue", "red")]  // turn 90° counterclockwise, right side ends on top
        public void Photos_are_turned_upright(int orientation, int width, int height, string topLeft, string bottomRight) {
            using var image = (Bitmap)Image.FromFile(MakeJpeg(orientation));
            Apply(image);
            Assert.Equal(width, image.Width);
            Assert.Equal(height, image.Height);
            Assert.True(topLeft == "red" ? IsRed(image.GetPixel(3, 3)) : IsBlue(image.GetPixel(3, 3)), "top left " + image.GetPixel(3, 3));
            var br = image.GetPixel(image.Width - 4, image.Height - 4);
            Assert.True(bottomRight == "red" ? IsRed(br) : IsBlue(br), "bottom right " + br);
            if (orientation > 1) Assert.DoesNotContain(0x0112, image.PropertyIdList);
        }

        [Theory]
        [InlineData(1, RotateFlipType.RotateNoneFlipNone)]
        [InlineData(4, RotateFlipType.RotateNoneFlipY)]
        [InlineData(5, RotateFlipType.Rotate90FlipX)]
        [InlineData(7, RotateFlipType.Rotate270FlipX)]
        [InlineData(0, RotateFlipType.RotateNoneFlipNone)]
        [InlineData(9, RotateFlipType.RotateNoneFlipNone)]
        public void Orientation_values(int orientation, RotateFlipType expected) {
            Assert.Equal(expected, WallpaperType.GetMethod("RotateFlipForOrientation", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { orientation }));
        }
    }
}
