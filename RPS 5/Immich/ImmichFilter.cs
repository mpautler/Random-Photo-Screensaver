#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RPS {
    /// <summary>Tags RPS uses to mark photos. The RPS Retire utility reads the first and replaces it with the second.</summary>
    public static class ImmichTags {
        /// <summary>To be moved into the zip in its folder; RPS doesn't show it any more.</summary>
        public const string Retire = "RPS/Retire";
        /// <summary>Was moved into the zip. A photo put back from the zip keeps this tag and is shown again.</summary>
        public const string Retired = "RPS/Retired";
    }

    /// <summary>
    /// The choices on the Photos tab when the photos come from Immich (saved as JSON in the immichFilter setting), and
    /// the search they stand for. Choices within one list are alternatives (Italy or France); the lists together all
    /// have to match (Italy or France, and with Anna).
    /// </summary>
    public sealed class ImmichFilter {
        public string Type { get; set; } = "";            // "", "IMAGE" or "VIDEO"
        public bool Favorite { get; set; }
        public int Rating { get; set; }                   // at least this many stars; 0: any
        public string[] People { get; set; } = Array.Empty<string>();
        public bool PeopleAll { get; set; }               // everyone chosen has to be in the photo
        public string[] Albums { get; set; } = Array.Empty<string>();
        public string[] Tags { get; set; } = Array.Empty<string>();
        public string[] NotPeople { get; set; } = Array.Empty<string>();
        public string[] NotAlbums { get; set; } = Array.Empty<string>();
        public string[] NotTags { get; set; } = Array.Empty<string>();
        public string[] Countries { get; set; } = Array.Empty<string>();
        public string[] States { get; set; } = Array.Empty<string>();
        public string[] Cities { get; set; } = Array.Empty<string>();
        public string[] Cameras { get; set; } = Array.Empty<string>();
        public string DateMode { get; set; } = "";        // "", "years", "range", "recent" or "day"
        public int[] Years { get; set; } = Array.Empty<int>();
        public int[] Months { get; set; } = Array.Empty<int>();
        public string From { get; set; } = "";            // yyyy-MM-dd
        public string To { get; set; } = "";
        public int RecentDays { get; set; } = 365;
        public int DayWindow { get; set; } = 2;           // days around today, in earlier years
        public string[] Folders { get; set; } = Array.Empty<string>();    // text in the path or file name
        public string[] NotFolders { get; set; } = Array.Empty<string>(); // see LeavesOut
        public string Folder { get; set; } = "";          // before there could be several: moved to Folders by Parse
        public string Search { get; set; } = "";          // what the photo shows (Immich's content search)
        public int SearchLimit { get; set; } = 500;       // how many of the best matches

        static readonly JsonSerializerOptions Options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString };

        /// <summary>The filter in the setting; an empty one if there is none or it can't be read.</summary>
        public static ImmichFilter Parse(string? json) {
            if (string.IsNullOrWhiteSpace(json)) return new ImmichFilter();
            try {
                ImmichFilter f = JsonSerializer.Deserialize<ImmichFilter>(json, Options) ?? new ImmichFilter();
                foreach (var p in typeof(ImmichFilter).GetProperties()) {
                    // null in the JSON: the same as left out
                    if (p.GetValue(f) == null) p.SetValue(f, p.PropertyType == typeof(string) ? "" : Array.CreateInstance(p.PropertyType.GetElementType()!, 0));
                }
                if (f.Folder.Trim() != "") f.Folders = f.Folders.Append(f.Folder).ToArray();
                f.Folder = "";
                return f;
            } catch (JsonException) {
                return new ImmichFilter();
            }
        }

        public bool HasSearch => !string.IsNullOrWhiteSpace(this.Search);

        static string[] Paths(IEnumerable<string> lines) =>
            lines.Select(l => (l ?? "").Trim().Replace('\\', '/')).Where(l => l != "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        /// <summary>
        /// Whether the photo is in one of the folders to leave out. Immich can leave out one text only, so
        /// <see cref="Build"/> doesn't do it: what Immich finds goes through this.
        /// </summary>
        public bool LeavesOut(string originalPath) {
            string path = originalPath.Replace('\\', '/');
            return Paths(this.NotFolders).Any(p => path.Contains(p, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Filters whose numbers of photos make up the number for this one, as far as Immich can count: all of
        /// <c>plus</c> less those of <c>minus</c> (null if no folders are left out). (Wanted or unwanted folders) less
        /// (unwanted folders) is right also when a photo is in both.
        /// </summary>
        public (ImmichFilter plus, ImmichFilter? minus) ForCounting() {
            string[] wanted = Paths(this.Folders), unwanted = Paths(this.NotFolders);
            if (unwanted.Length == 0) return (this, null);
            return (wanted.Length == 0 ? this : this.With(wanted.Concat(unwanted)), this.With(unwanted));
        }

        ImmichFilter With(IEnumerable<string> folders) {
            var copy = (ImmichFilter)this.MemberwiseClone();
            copy.Folders = folders.ToArray();
            return copy;
        }

        /// <summary>
        /// "On this day": the other choices alone, for a day without photos in earlier years, so that there is always
        /// something to show. Null for any other filter.
        /// </summary>
        public ImmichFilter? WhenNoneOnThisDay() {
            if (this.DateMode != "day") return null;
            var copy = (ImmichFilter)this.MemberwiseClone();
            copy.DateMode = "";
            return copy;
        }

        /// <summary>The text as it is: % and _ stand for other characters in Immich.</summary>
        static JsonObject Contains(string text) => new JsonObject { ["like"] = text.Replace("%", "\\%").Replace("_", "\\_") };

        /// <summary>Needs the years there are photos of (months without years, "on this day").</summary>
        public bool NeedsYears => this.DateMode == "day" || this.DateMode == "years" && ValidMonths().Count > 0 && this.Years.Length == 0;

        /// <summary>
        /// Text that is the same as long as the filter gives the same photos (apart from changes in Immich): filters
        /// relative to today change every day.
        /// </summary>
        public string Fingerprint(DateTime today) =>
            JsonSerializer.Serialize(this) + (this.DateMode == "day" || this.DateMode == "recent" ? "|" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "");

        /// <summary>
        /// The photos RPS shows at all: what Immich has in its timeline and can be read, without those marked to retire.
        /// </summary>
        public static JsonObject Base(string? retireTagId) => new ImmichFilter().Build(retireTagId, Array.Empty<int>(), DateTime.Today);

        /// <summary>Immich's search filter for these choices, without the content search text and <see cref="LeavesOut"/>.</summary>
        public JsonObject Build(string? retireTagId, IReadOnlyList<int> knownYears, DateTime today, TimeZoneInfo? zone = null) {
            var f = new JsonObject {
                ["visibility"] = new JsonObject { ["eq"] = "timeline" },
                ["isOffline"] = new JsonObject { ["eq"] = false },
                ["trashedAt"] = new JsonObject { ["eq"] = null },
            };
            if (this.Type == "IMAGE" || this.Type == "VIDEO") f["type"] = new JsonObject { ["eq"] = this.Type };
            if (this.Favorite) f["isFavorite"] = new JsonObject { ["eq"] = true };
            if (this.Rating > 0) f["rating"] = new JsonObject { ["gte"] = Math.Min(this.Rating, 5) };
            AddIds(f, "personIds", this.People, this.PeopleAll, this.NotPeople);
            AddIds(f, "albumIds", this.Albums, false, this.NotAlbums);
            AddIds(f, "tagIds", this.Tags, false, retireTagId == null ? this.NotTags : this.NotTags.Append(retireTagId));
            if (Clean(this.Cameras).Length > 0) f["model"] = In(this.Cameras);

            // Immich allows one "or" list, so folders, places and date ranges are combined into it
            var folders = Paths(this.Folders).Select(Contains).ToList();
            var places = new List<(string field, JsonObject value)>();
            if (Clean(this.Countries).Length > 0) places.Add(("country", In(this.Countries)));
            if (Clean(this.States).Length > 0) places.Add(("state", In(this.States)));
            if (Clean(this.Cities).Length > 0) places.Add(("city", In(this.Cities)));
            List<(DateTime? from, DateTime? to)>? ranges = this.DateRanges(knownYears, today);
            var dates = ranges?.Select(r => DateRange(r.from, r.to, zone ?? TimeZoneInfo.Local)).ToList();
            if (dates != null && dates.Count == 0) {
                // The dates can't match anything (say, an end before the start): nothing, not everything
                f["takenAt"] = new JsonObject { ["lt"] = "0001-01-02T00:00:00.000Z" };
                dates = null;
            }
            if (places.Count == 1) { f[places[0].field] = places[0].value; places.Clear(); }
            if (dates?.Count == 1) { f["takenAt"] = dates[0]; dates = null; }
            if (folders.Count == 1) { f["originalPath"] = folders[0]; folders.Clear(); }
            var branches = new List<JsonObject> { new JsonObject() };
            void Combine(IReadOnlyCollection<(string field, JsonObject value)> alternatives) {
                if (alternatives.Count == 0) return;
                branches = branches.SelectMany(b => alternatives.Select(a => {
                    var branch = (JsonObject)b.DeepClone();
                    branch[a.field] = a.value.DeepClone();
                    return branch;
                })).ToList();
            }
            Combine(places);
            if (dates != null) Combine(dates.Select(d => ("takenAt", d)).ToList());
            Combine(folders.Select(p => ("originalPath", p)).ToList());
            if (branches.Count > 1) f["or"] = new JsonArray(branches.ToArray<JsonNode?>());
            return f;
        }

        static void AddIds(JsonObject f, string field, string[] wanted, bool all, IEnumerable<string> unwanted) {
            string[] with = Ids(wanted), without = Ids(unwanted);
            if (with.Length == 0 && without.Length == 0) return;
            var o = new JsonObject();
            if (with.Length > 0) o[all ? "all" : "any"] = JsonList(with);
            if (without.Length > 0) o["none"] = JsonList(without);
            f[field] = o;
        }

        static string[] Ids(IEnumerable<string> ids) => ids.Where(i => Guid.TryParseExact(i, "D", out _)).Distinct().ToArray();
        static string[] Clean(IEnumerable<string> values) => values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        static JsonArray JsonList(IEnumerable<string> values) => new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
        static JsonObject In(string[] values) => new JsonObject { ["in"] = JsonList(Clean(values)) };

        List<int> ValidMonths() => this.Months.Where(m => m >= 1 && m <= 12).Distinct().OrderBy(m => m).ToList();

        /// <summary>Local dates [from, to) to include, or null for any date.</summary>
        public List<(DateTime? from, DateTime? to)>? DateRanges(IReadOnlyList<int> knownYears, DateTime today) {
            var ranges = new List<(DateTime? from, DateTime? to)>();
            switch (this.DateMode) {
                case "years": {
                    List<int> months = ValidMonths();
                    List<int> years = this.Years.Where(ValidYear).Distinct().ToList();
                    if (years.Count == 0 && months.Count == 0) return null;
                    if (years.Count == 0) years = knownYears.Where(ValidYear).Distinct().ToList();
                    if (months.Count == 0) months = Enumerable.Range(1, 12).ToList();
                    foreach (int y in years.OrderBy(y => y)) foreach (int m in months) Append(ranges, new DateTime(y, m, 1), new DateTime(y, m, 1).AddMonths(1));
                    return ranges;
                }
                case "range": {
                    DateTime? from = Day(this.From), to = Day(this.To)?.AddDays(1); // the end day is included
                    if (from == null && to == null) return null;
                    if (from == null || to == null || from < to) ranges.Add((from, to));
                    return ranges;
                }
                case "recent":
                    ranges.Add((today.Date.AddDays(-Math.Clamp(this.RecentDays, 1, 36500)), null));
                    return ranges;
                case "day": {
                    int window = Math.Clamp(this.DayWindow, 0, 180);
                    // Also the years before and after: around New Year the window crosses into them
                    foreach (int y in knownYears.Where(ValidYear).SelectMany(y => new[] { y - 1, y, y + 1 }).Where(ValidYear).Distinct().OrderBy(y => y)) {
                        // 29 February: the 28th in other years
                        DateTime day = new DateTime(y, today.Month, Math.Min(today.Day, DateTime.DaysInMonth(y, today.Month)));
                        if (day > today.Date.AddDays(-180)) continue; // only earlier years
                        Append(ranges, day.AddDays(-window), day.AddDays(window + 1));
                    }
                    return ranges;
                }
                default:
                    return null;
            }
        }

        static bool ValidYear(int y) => y >= 1800 && y <= 9000;

        static DateTime? Day(string s) => DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) && ValidYear(d.Year) ? d : null;

        /// <summary>Adds the range, joined to the last one if it continues it.</summary>
        static void Append(List<(DateTime? from, DateTime? to)> ranges, DateTime from, DateTime to) {
            if (ranges.Count > 0 && ranges[^1].to >= from) ranges[^1] = (ranges[^1].from, to > ranges[^1].to ? to : ranges[^1].to);
            else ranges.Add((from, to));
        }

        /// <summary>Immich compares with the time in UTC, so local midnight is converted.</summary>
        static JsonObject DateRange(DateTime? from, DateTime? to, TimeZoneInfo zone) {
            var o = new JsonObject();
            if (from != null) o["gte"] = Utc(from.Value, zone);
            if (to != null) o["lt"] = Utc(to.Value, zone);
            return o;
        }

        static string Utc(DateTime local, TimeZoneInfo zone) {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(local)) local = local.AddHours(1); // midnight skipped by a clock change
            return TimeZoneInfo.ConvertTimeToUtc(local, zone).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }
    }
}
