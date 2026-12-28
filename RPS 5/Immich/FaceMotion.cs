#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RPS {
    /// <summary>A face as Immich found it, as parts (0 to 1) of the width and height of the upright photo.</summary>
    public sealed record ImmichFace(double Left, double Top, double Right, double Bottom, bool Named = false) {
        public double Width => this.Right - this.Left;
        public double Height => this.Bottom - this.Top;
    }

    /// <summary>The faces in a photo; <see cref="Ratio"/> is the photo's width divided by its height.</summary>
    public sealed record ImmichFaces(double Ratio, IReadOnlyList<ImmichFace> Faces);

    /// <summary>
    /// "Zoom and pan" that keeps the people in the photo on the screen. Both ends of the movement show all heads; as the
    /// page moves in a straight line between them (translate, then scale), so does everything in between.
    /// </summary>
    public static class FaceMotion {
        /// <summary>
        /// Zoom from the photo fitted into the screen (1), and how far its middle is from that of the screen, in parts of
        /// the screen's width and height.
        /// </summary>
        public readonly record struct Frame(double Scale, double X, double Y) {
            /// <summary>CSS for an element as large as the screen.</summary>
            public string Css => FormattableString.Invariant($"translate({this.X * 100:0.###}%, {this.Y * 100:0.###}%) scale({this.Scale:0.#####})");
        }

        /// <summary>
        /// The part of the photo with the heads (hair and chin included), or null without faces. Much smaller faces are
        /// people in the background: they only count when they have a name in Immich.
        /// </summary>
        public static ImmichFace? Heads(ImmichFaces? photo) {
            if (photo == null || photo.Faces.Count == 0) return null;
            double tallest = photo.Faces.Max(f => f.Height);
            var heads = photo.Faces.Where(f => f.Height >= tallest * (f.Named ? 0.15 : 0.35)).ToList();
            return new ImmichFace(
                Math.Clamp(heads.Min(f => f.Left - 0.35 * f.Width), 0, 1), Math.Clamp(heads.Min(f => f.Top - 0.6 * f.Height), 0, 1),
                Math.Clamp(heads.Max(f => f.Right + 0.35 * f.Width), 0, 1), Math.Clamp(heads.Max(f => f.Bottom + 0.4 * f.Height), 0, 1));
        }

        /// <summary>Start and end of the movement on a screen with this width divided by height.</summary>
        public static (Frame from, Frame to) Plan(double ratio, ImmichFace heads, double screenRatio, Random random) {
            // The fitted photo in parts of the screen: one side is 1
            double width = Math.Min(1, ratio / screenRatio), height = Math.Min(1, screenRatio / ratio);
            double cover = 1 / Math.Min(width, height);
            double fits = Math.Min(1 / Math.Max(heads.Width * width, 0.001), 1 / Math.Max(heads.Height * height, 0.001));
            double close, wide;
            if (fits >= cover) {
                close = Math.Min(fits, cover * (1.3 + 0.25 * random.NextDouble()));
                wide = Math.Min(close, cover * (1.02 + 0.1 * random.NextDouble()));
            } else {
                // Filling the screen would cut off heads: show more of the photo, with the background at the sides
                close = Math.Max(1, fits);
                wide = close;
            }
            // Always some movement, if there is room for it
            if (wide > close / 1.08) wide = Math.Max(1, close / 1.08);

            Frame Aim(double scale, bool centred) => new Frame(scale,
                Offset(scale * width, heads.Left, heads.Right, centred, random), Offset(scale * height, heads.Top, heads.Bottom, centred, random));
            Frame near = Aim(close, true), far = Aim(wide, false);
            return random.Next(2) == 0 ? (far, near) : (near, far);
        }

        /// <summary>
        /// Along one side: where the photo, <paramref name="size"/> times as large as the screen, can be with the heads on
        /// the screen and without a gap beside it.
        /// </summary>
        static double Offset(double size, double from, double to, bool centred, Random random) {
            if (size <= 1) return 0;
            double gap = (size - 1) / 2;
            double low = Math.Max(-gap, -0.5 - size * (from - 0.5)), high = Math.Min(gap, 0.5 - size * (to - 0.5));
            if (low >= high) return (low + high) / 2;
            return centred ? Math.Clamp(-size * ((from + to) / 2 - 0.5), low, high) : low + (high - low) * random.NextDouble();
        }
    }
}
