#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace RPS {
    /// <summary>
    /// How an Immich photo is written in the "path" column of the photo index: "immich:/[id]/[path in Immich]". The id
    /// makes it unique and is all RPS needs to get the photo; the rest gives the name, extension and folder to show.
    /// </summary>
    public static class ImmichPath {
        public const string Prefix = "immich:/";
        const int IdLength = 36;

        public static string For(string id, string originalPath) => Prefix + id + "/" + originalPath.Replace('\\', '/').TrimStart('/');

        public static bool Is(string? path) => IdOf(path) != null;

        /// <summary>The Immich id in the path, or null if it is an ordinary file path.</summary>
        public static string? IdOf(string? path) {
            if (path == null || !path.StartsWith(Prefix, StringComparison.Ordinal) || path.Length < Prefix.Length + IdLength) return null;
            string id = path.Substring(Prefix.Length, IdLength);
            return Guid.TryParseExact(id, "D", out _) ? id : null;
        }

        /// <summary>The path to show: where Immich has the photo ("/library/2024/IMG_1.jpg"); other paths unchanged.</summary>
        public static string Display(string path) => Is(path) ? path.Substring(Prefix.Length + IdLength) : path;
    }

    /// <summary>A photo or video in Immich, with the details RPS keeps in its index.</summary>
    public sealed class ImmichAsset {
        public string Id { get; init; } = "";
        public bool IsVideo { get; init; }
        public string OriginalPath { get; init; } = "";
        public string FileName { get; init; } = "";
        public DateTime Created { get; init; }
        public DateTime Modified { get; init; }
        /// <summary>When Immich last changed its record (UTC, as Immich wrote it).</summary>
        public string Updated { get; init; } = "";
        public long Size { get; init; }
        /// <summary>As shown (after turning the photo upright).</summary>
        public int Width { get; init; }
        public int Height { get; init; }
        /// <summary>
        /// Shown in Immich's timeline: not archived, locked, in the trash, missing on disk, or the video part of a
        /// live photo.
        /// </summary>
        public bool Visible { get; init; }
        /// <summary>The external library the file belongs to; null for photos uploaded into Immich's own storage.</summary>
        public string? LibraryId { get; init; }
        /// <summary>The video of a live photo: a file next to the photo, or one Immich took out of the photo.</summary>
        public string? LiveVideoId { get; init; }
        /// <summary>The details in the form ExifTool returns for files ("Tag\tvalue" lines), so everything that shows
        /// or searches metadata works the same.</summary>
        public string Metadata { get; init; } = "";

        public string Path => ImmichPath.For(this.Id, this.OriginalPath);

        /// <summary>Folder of the original, with a trailing slash like the folder source has.</summary>
        public string ParentPath {
            get {
                string p = this.OriginalPath.Replace('\\', '/');
                return p.Substring(0, p.LastIndexOf('/') + 1);
            }
        }

        public static ImmichAsset? Parse(JsonElement a) {
            string? id = ImmichClient.Str(a, "id");
            if (id == null || !Guid.TryParseExact(id, "D", out _)) return null;
            string originalPath = ImmichClient.Str(a, "originalPath") ?? "";
            string fileName = ImmichClient.Str(a, "originalFileName") ?? "";
            if (originalPath.Length == 0) originalPath = "/" + fileName;
            if (fileName.Length == 0) fileName = System.IO.Path.GetFileName(originalPath);
            JsonElement exif = a.TryGetProperty("exifInfo", out JsonElement x) ? x : default;
            bool video = ImmichClient.Str(a, "type") == "VIDEO";
            int width = (int)ImmichClient.Num(a, "width"), height = (int)ImmichClient.Num(a, "height");
            long size = ImmichClient.Num(exif, "fileSizeInByte");
            // Local time where the photo was taken, although Immich writes it with a Z
            DateTime? taken = Date(ImmichClient.Str(a, "localDateTime"), false);
            string? visibility = ImmichClient.Str(a, "visibility");
            return new ImmichAsset {
                Id = id,
                IsVideo = video,
                OriginalPath = originalPath,
                FileName = fileName,
                Created = Date(ImmichClient.Str(a, "fileCreatedAt"), true) ?? taken ?? DateTime.UnixEpoch,
                Modified = Date(ImmichClient.Str(a, "fileModifiedAt"), true) ?? taken ?? DateTime.UnixEpoch,
                Updated = ImmichClient.Str(a, "updatedAt") ?? "",
                Size = size,
                Width = width,
                Height = height,
                Visible = (visibility == null || visibility == "timeline") && !ImmichClient.Bool(a, "isTrashed") && !ImmichClient.Bool(a, "isOffline") && !ImmichClient.Bool(a, "isArchived"),
                LibraryId = ImmichClient.Str(a, "libraryId"),
                LiveVideoId = ImmichClient.Str(a, "livePhotoVideoId"),
                Metadata = MetadataText(a, exif, video, taken, width, height, size),
            };
        }

        static DateTime? Date(string? value, bool toLocal) {
            if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset d)) return null;
            return toLocal ? d.LocalDateTime : DateTime.SpecifyKind(d.UtcDateTime, DateTimeKind.Unspecified);
        }

        static string MetadataText(JsonElement a, JsonElement exif, bool video, DateTime? taken, int width, int height, long size) {
            var text = new StringBuilder();
            void Add(string key, string? value) {
                if (string.IsNullOrWhiteSpace(value)) return;
                // One line and one tab per item: the parser drops anything else
                text.Append(key).Append('\t').Append(value.Replace('\t', ' ').Replace("\r", "").Replace('\n', ' ').Trim()).Append("\r\n");
            }
            Add("FileName", ImmichClient.Str(a, "originalFileName"));
            Add("MIMEType", ImmichClient.Str(a, "originalMimeType"));
            if (taken != null) Add("DateTimeOriginal", taken.Value.ToString("yyyy.MM.dd HH:mm:ss", CultureInfo.InvariantCulture));
            // No Orientation: Immich's previews are upright already, and so are these dimensions
            if (width > 0 && height > 0) {
                Add("ImageWidth", width.ToString(CultureInfo.InvariantCulture));
                Add("ImageHeight", height.ToString(CultureInfo.InvariantCulture));
                Add("ImageSize", width + "x" + height);
            }
            if (size > 0) Add("FileSize", FileSize(size));
            if (video && TryDuration(a, out TimeSpan duration)) Add("Duration", duration.ToString(duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture));
            Add("Make", ImmichClient.Str(exif, "make"));
            Add("Model", ImmichClient.Str(exif, "model"));
            Add("LensModel", ImmichClient.Str(exif, "lensModel"));
            Add("ExposureTime", ImmichClient.Str(exif, "exposureTime"));
            Add("FNumber", ImmichClient.Str(exif, "fNumber"));
            Add("ISO", ImmichClient.Str(exif, "iso"));
            string? focal = ImmichClient.Str(exif, "focalLength");
            if (!string.IsNullOrEmpty(focal)) Add("FocalLength", focal + " mm");
            Add("GPSLatitude", ImmichClient.Str(exif, "latitude"));
            Add("GPSLongitude", ImmichClient.Str(exif, "longitude"));
            Add("City", ImmichClient.Str(exif, "city"));
            Add("State", ImmichClient.Str(exif, "state"));
            Add("Country", ImmichClient.Str(exif, "country"));
            Add("Description", ImmichClient.Str(exif, "description"));
            Add("PersonInImage", People(a)); // the tag photo programs write names in
            Add("ProjectionType", ImmichClient.Str(exif, "projectionType"));
            string? rating = ImmichClient.Str(exif, "rating");
            if (rating != null && rating != "0") Add("Rating", rating);
            if (ImmichClient.Bool(a, "isFavorite")) Add("Favorite", "Yes");
            return text.ToString();
        }

        /// <summary>The named people in the photo, without those hidden in Immich.</summary>
        static string? People(JsonElement a) {
            if (!a.TryGetProperty("people", out JsonElement people) || people.ValueKind != JsonValueKind.Array) return null;
            return string.Join(", ", people.EnumerateArray().Where(p => !ImmichClient.Bool(p, "isHidden"))
                .Select(p => (ImmichClient.Str(p, "name") ?? "").Trim()).Where(n => n != "").Distinct());
        }

        /// <summary>The metadata text with another rating (0: none).</summary>
        public static string WithRating(string metadata, int stars) {
            var text = new StringBuilder();
            foreach (string line in metadata.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)) {
                if (!line.StartsWith("Rating\t", StringComparison.OrdinalIgnoreCase)) text.Append(line).Append("\r\n");
            }
            if (stars > 0) text.Append("Rating\t").Append(stars).Append("\r\n");
            return text.ToString();
        }

        /// <summary>Immich 4 gives milliseconds; earlier versions "0:00:12.345678".</summary>
        static bool TryDuration(JsonElement a, out TimeSpan duration) {
            duration = default;
            string? s = ImmichClient.Str(a, "duration");
            if (s == null) return false;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms)) duration = TimeSpan.FromMilliseconds(Math.Clamp(ms, 0, 1e12));
            else if (!TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out duration)) return false;
            return duration.TotalMilliseconds >= 500;
        }

        static string FileSize(long bytes) =>
            bytes >= 1000000000 ? (bytes / 1e9).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
            : bytes >= 1000000 ? (bytes / 1e6).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
            : (bytes / 1e3).ToString("0", CultureInfo.InvariantCulture) + " kB";
    }
}
