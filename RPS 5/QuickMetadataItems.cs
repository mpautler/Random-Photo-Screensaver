#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace RPS {
    /// <summary>
    /// The photo details that can be placed on the slides (On screen tab, see <see cref="OnScreenLayout"/>): date taken,
    /// camera, exposure ... Values come from the metadata ExifTool returned (tag names
    /// lower case, see <see cref="MetadataTemplate.parseMetadata"/>; dates as "yyyy.MM.dd HH:mm:ss"). Items a photo
    /// doesn't have are left out. Values are HTML-encoded: they are the photo's own text (captions, keywords).
    /// </summary>
    public static class QuickMetadataItems {
        public sealed class Item {
            public string Id { get; }
            public string Label { get; }
            public string Group { get; }
            public bool OnByDefault { get; }
            internal Func<IReadOnlyDictionary<string, string>, string, string?> Value { get; }

            internal Item(string id, string label, string group, bool onByDefault, Func<IReadOnlyDictionary<string, string>, string, string?> value) {
                Id = id; Label = label; Group = group; OnByDefault = onByDefault; Value = value;
            }

            /// <summary>Its checkbox before the On screen tab: quickMetadataItem + Id with a capital, e.g. quickMetadataItemDateTaken.</summary>
            public string SettingKey => "quickMetadataItem" + char.ToUpperInvariant(Id[0]) + Id.Substring(1);
        }

        public const string DefaultDateFormat = "medium";

        /// <summary>The original template: setups still using it show the default items instead.</summary>
        public const string DefaultTemplate = "<#{ExposureTime} | #><#{FNumber} | #><#{ISO} | #><#{FocalLength}#>";

        /// <summary>Date formats offered (the quickMetadataDateFormat setting).</summary>
        public static readonly IReadOnlyDictionary<string, string> DateFormats = new Dictionary<string, string> {
            { "medium", "d MMM yyyy, h:mm tt" },   // 20 Dec 2024, 6:38 AM
            { "date", "d MMM yyyy" },              // 20 Dec 2024
            { "long", "dddd d MMMM yyyy" },        // Friday 20 December 2024
            { "monthYear", "MMMM yyyy" },          // December 2024
            { "iso", "yyyy-MM-dd HH:mm" },         // 2024-12-20 06:38
        };

        /// <summary>Every item, in the order they had on the slide before it could be chosen.</summary>
        public static readonly IReadOnlyList<Item> All = new List<Item> {
            new Item("dateTaken", "Date taken", "When and where", true, DateTaken),
            new Item("yearsAgo", "How long ago", "When and where", false, (m, _) => TakenDate(m) is DateTime d ? Ago(d, DateTime.Today) : null),
            new Item("location", "Location (city, country)", "When and where", false, (m, _) => Location(m)),
            new Item("cityState", "Location (city, state or region)", "When and where", false, (m, _) => CityState(m)),
            new Item("gps", "GPS coordinates", "When and where", false, (m, _) => Gps(m)),
            new Item("camera", "Camera", "Camera", false, (m, _) => Camera(m)),
            new Item("lens", "Lens", "Camera", false, (m, _) => First(m, "lensid", "lensmodel", "lens")),
            new Item("shutter", "Shutter speed", "Exposure", true, (m, _) => Suffix(First(m, "exposuretime", "shutterspeed"), " s")),
            new Item("aperture", "Aperture", "Exposure", true, (m, _) => Aperture(m)),
            new Item("iso", "ISO", "Exposure", true, (m, _) => Prefix("ISO ", First(m, "iso"))),
            new Item("focalLength", "Focal length", "Exposure", true, (m, _) => FocalLength(m)),
            new Item("exposureCompensation", "Exposure compensation", "Exposure", false, (m, _) => ExposureCompensation(m)),
            new Item("flash", "Flash fired", "Exposure", false, (m, _) => Flash(m)),
            new Item("people", "People", "Description", false, (m, _) => First(m, "personinimage", "regionname")),
            new Item("title", "Title / caption", "Description", false, (m, _) => Title(m)),
            new Item("keywords", "Keywords / tags", "Description", false, (m, _) => First(m, "keywords", "subject", "xpkeywords")),
            new Item("rating", "Rating (stars)", "Description", false, (m, _) => Rating(m)),
            new Item("favorite", "Favorite", "Description", false, (m, _) => First(m, "favorite") == null ? null : "\u2665"),
            new Item("copyright", "Artist / copyright", "Description", false, (m, _) => Copyright(m)),
            new Item("dimensions", "Dimensions / megapixels", "File", false, (m, _) => Dimensions(m)),
            new Item("fileSize", "File size", "File", false, (m, _) => First(m, "filesize")),
            new Item("duration", "Video length", "File", false, (m, _) => First(m, "duration")),
        };

        public static Item? Find(string id) => All.FirstOrDefault(i => i.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        /// <summary>The photo's values for these items by item id, HTML-encoded; without the items it doesn't have.</summary>
        public static Dictionary<string, string> Values(IReadOnlyDictionary<string, string>? metadata, IEnumerable<string> itemIds, string? dateFormat) {
            var values = new Dictionary<string, string>();
            if (metadata == null || metadata.Count == 0) return values;
            foreach (string id in itemIds) {
                Item? item = Find(id);
                if (item == null) continue;
                string? value = null;
                try { value = item.Value(metadata, dateFormat ?? DefaultDateFormat); } catch (Exception) { }
                if (!string.IsNullOrWhiteSpace(value)) values[item.Id] = EncodeHtml(value.Trim(), false);
            }
            return values;
        }

        /// <summary>
        /// The photo's own text made safe for HTML: only &amp; &lt; &gt; (and quotes, when it may land in an attribute)
        /// are escaped, so ©, ×, ° etc. stay readable.
        /// </summary>
        public static string EncodeHtml(string value, bool quotes) {
            var s = value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
            return quotes ? s.Replace("\"", "&quot;").Replace("'", "&#39;") : s;
        }

        /// <summary>The items ticked in settings from before the On screen tab (each item's checkbox setting; never-saved ones use the item's default).</summary>
        public static List<string> Selected(Func<string, bool?> setting) =>
            All.Where(i => setting(i.SettingKey) ?? i.OnByDefault).Select(i => i.Id).ToList();

        /// <summary>
        /// For settings saved before the checkboxes: a quick metadata template the user changed is kept (shown as
        /// before, "template" mode); the original default template becomes the default items. Returns whether a
        /// setting was added.
        /// </summary>
        public static bool UpgradeSettings(IDictionary<string, object?> settings) {
            if (settings.TryGetValue("quickMetadataMode", out object? mode) && mode != null && Convert.ToString(mode) != "") return false;
            string? template = settings.TryGetValue("quickMetadata", out object? t) && t != null ? Utils.HtmlDecode(Convert.ToString(t)) : null;
            bool custom = template != null && Normalise(template) != Normalise(DefaultTemplate);
            settings["quickMetadataMode"] = custom ? "template" : "items";
            return true;
        }

        static string Normalise(string s) => Regex.Replace(s ?? "", @"\s+", "");

        // ---- values ----

        static string? Get(IReadOnlyDictionary<string, string> m, string key) {
            if (!m.TryGetValue(key, out string? v)) return null;
            v = v?.Trim();
            return string.IsNullOrEmpty(v) ? null : v;
        }

        static string? First(IReadOnlyDictionary<string, string> m, params string[] keys) {
            foreach (string key in keys) {
                string? v = Get(m, key);
                if (v != null) return v;
            }
            return null;
        }

        static string? Prefix(string prefix, string? value) => value == null ? null : prefix + value;
        static string? Suffix(string? value, string suffix) => value == null ? null : (value.EndsWith(suffix.Trim()) ? value : value + suffix);

        /// <summary>"24.0" -> "24", "2.80" -> "2.8".</summary>
        static string TrimNumber(string number) =>
            double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d.ToString("0.##", CultureInfo.InvariantCulture) : number;

        static DateTime? TakenDate(IReadOnlyDictionary<string, string> m) {
            foreach (string tag in MetadataDates.DateTakenTags) {
                string? parsed = MetadataDates.ParseDate(Get(m, tag));
                if (parsed != null) return DateTime.ParseExact(parsed, MetadataDates.StoredFormat, CultureInfo.InvariantCulture);
            }
            return null;
        }

        static string? DateTaken(IReadOnlyDictionary<string, string> m, string format) {
            if (!(TakenDate(m) is DateTime date)) return null;
            if (!DateFormats.TryGetValue(format, out string? pattern)) pattern = DateFormats[DefaultDateFormat];
            // A date without a time (exactly midnight): don't show 12:00 AM
            if (date.TimeOfDay == TimeSpan.Zero && pattern.Contains(", h:mm tt")) pattern = pattern.Replace(", h:mm tt", "");
            if (date.TimeOfDay == TimeSpan.Zero && pattern.EndsWith(" HH:mm")) pattern = pattern.Substring(0, pattern.Length - 6);
            return date.ToString(pattern, CultureInfo.GetCultureInfo("en-US"));
        }

        /// <summary>"5 years ago", "5 years ago today", "3 months ago"; null for the last month and for dates to come.</summary>
        internal static string? Ago(DateTime taken, DateTime today) {
            taken = taken.Date;
            int months = (today.Year - taken.Year) * 12 + today.Month - taken.Month - (today.Day < taken.Day ? 1 : 0);
            if (months < 1) return null;
            int n = months < 12 ? months : months / 12;
            string text = n + (months < 12 ? " month" : " year") + (n == 1 ? "" : "s") + " ago";
            return months >= 12 && taken.Month == today.Month && taken.Day == today.Day ? text + " today" : text;
        }

        static string? Location(IReadOnlyDictionary<string, string> m) =>
            Place(First(m, "city", "locationshowncity"), First(m, "country", "country-primarylocationname", "locationshowncountryname"));

        static string? CityState(IReadOnlyDictionary<string, string> m) =>
            Place(First(m, "city", "locationshowncity"), First(m, "state", "province-state", "locationshownprovincestate"));

        static string? Place(params string?[] names) {
            var parts = names.Where(p => p != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        static string? Gps(IReadOnlyDictionary<string, string> m) {
            string? position = First(m, "gpsposition");
            if (position == null) {
                string? lat = First(m, "gpslatitude"), lon = First(m, "gpslongitude");
                if (lat == null || lon == null) return null;
                position = lat + ", " + lon;
            }
            // 48 deg 51' 29.88" N -> 48°51'29.88" N
            return Regex.Replace(position, @"\s*deg\s*", "°");
        }

        static string? Camera(IReadOnlyDictionary<string, string> m) {
            string? make = First(m, "make"), model = First(m, "model");
            if (model == null) return make;
            if (make == null) return model;
            // "Canon" + "Canon EOS Rebel T7"; "NIKON CORPORATION" + "NIKON D750"
            string makeWord = make.Split(' ')[0];
            return model.StartsWith(makeWord, StringComparison.OrdinalIgnoreCase) ? model : make + " " + model;
        }

        static string? Aperture(IReadOnlyDictionary<string, string> m) {
            string? f = First(m, "fnumber", "aperture");
            return f == null ? null : "f/" + TrimNumber(f.TrimStart('f', 'F', '/'));
        }

        static string? FocalLength(IReadOnlyDictionary<string, string> m) {
            string? f = First(m, "focallength");
            if (f == null) return null;
            Match number = Regex.Match(f, @"^\s*([\d.]+)\s*mm");
            return number.Success ? TrimNumber(number.Groups[1].Value) + " mm" : f;
        }

        static string? ExposureCompensation(IReadOnlyDictionary<string, string> m) {
            string? v = First(m, "exposurecompensation");
            if (v == null || v == "0" || v == "+0" || v == "0.0") return null;
            if (!v.StartsWith("-") && !v.StartsWith("+")) v = "+" + v;
            return v + " EV";
        }

        static string? Flash(IReadOnlyDictionary<string, string> m) {
            string? v = First(m, "flash");
            if (v == null) return null;
            bool fired = v.Contains("Fired", StringComparison.OrdinalIgnoreCase) && !v.Contains("not fire", StringComparison.OrdinalIgnoreCase)
                         && !v.StartsWith("No", StringComparison.OrdinalIgnoreCase);
            return fired ? "Flash" : null;
        }

        /// <summary>Text cameras write into the description by themselves.</summary>
        static readonly string[] CameraDescriptions = { "OLYMPUS DIGITAL CAMERA", "SONY DSC", "DCIM", "DIGITAL CAMERA", "SAMSUNG", "KODAK Digital Still Camera", "default", "Exif_JPEG_PICTURE" };

        static string? Title(IReadOnlyDictionary<string, string> m) {
            string? title = First(m, "title", "xptitle", "objectname", "headline");
            if (title != null) return title;
            string? caption = First(m, "description", "imagedescription", "caption-abstract", "xpcomment");
            if (caption == null || CameraDescriptions.Any(d => caption.Equals(d, StringComparison.OrdinalIgnoreCase))) return null;
            return caption;
        }

        static string? Rating(IReadOnlyDictionary<string, string> m) {
            string? v = First(m, "rating");
            if (v == null || !int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int stars) || stars <= 0) return null;
            stars = Math.Min(stars, 5);
            return new string('★', stars) + new string('☆', 5 - stars);
        }

        static string? Copyright(IReadOnlyDictionary<string, string> m) {
            string? copyright = First(m, "copyright", "rights", "copyrightnotice");
            if (copyright != null) {
                return copyright.Contains('©') || copyright.StartsWith("Copyright", StringComparison.OrdinalIgnoreCase) || copyright.StartsWith("(c)", StringComparison.OrdinalIgnoreCase)
                    ? copyright : "© " + copyright;
            }
            return First(m, "artist", "creator", "by-line");
        }

        static string? Dimensions(IReadOnlyDictionary<string, string> m) {
            string? size = First(m, "imagesize");
            int w = 0, h = 0;
            if (size != null) {
                Match wh = Regex.Match(size, @"(\d+)\s*[x×]\s*(\d+)");
                if (wh.Success) { w = int.Parse(wh.Groups[1].Value, CultureInfo.InvariantCulture); h = int.Parse(wh.Groups[2].Value, CultureInfo.InvariantCulture); }
            }
            if (w == 0 || h == 0) {
                int.TryParse(Regex.Match(First(m, "imagewidth") ?? "", @"\d+").Value, out w);
                int.TryParse(Regex.Match(First(m, "imageheight") ?? "", @"\d+").Value, out h);
            }
            if (w == 0 || h == 0) return null;
            double mp = w * (double)h / 1000000;
            return w + " × " + h + (mp >= 0.1 ? " (" + mp.ToString(mp < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " MP)" : "");
        }
    }
}
