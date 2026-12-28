#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace RPS {
    /// <summary>
    /// "Date taken" of a photo or video, read from the metadata text ExifTool returned (one "Tag\tvalue" per line,
    /// dates formatted as "yyyy.MM.dd HH:mm:ss"), and the SQL the quick filters use on it.
    /// </summary>
    public static class MetadataDates {
        /// <summary>Tags tried in order: when the photo was taken, then when the file or video was created by the camera.</summary>
        public static readonly string[] DateTakenTags = { "datetimeoriginal", "createdate", "mediacreatedate", "trackcreatedate" };

        public const string StoredFormat = "yyyy-MM-dd HH:mm:ss";

        /// <summary>Date taken, else the file's modified date: SQL expression over the FileNodes and Metadata columns.</summary>
        public const string DateSql = "COALESCE(NULLIF(`taken`,''), `modified`)";

        static readonly Regex DateValue = new Regex(@"^\s*(\d{4})[.:\-/](\d{1,2})[.:\-/](\d{1,2})(?:[ T](\d{1,2}):(\d{2})(?::(\d{2}))?)?", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Date taken as "yyyy-MM-dd HH:mm:ss", or "" when the metadata has no valid date (cameras without a clock
        /// write "0000:00:00 00:00:00").
        /// </summary>
        public static string FromMetadata(string? metadata) {
            if (string.IsNullOrEmpty(metadata)) return "";
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawLine in metadata.Split('\n')) {
                int tab = rawLine.IndexOf('\t');
                if (tab <= 0) continue;
                string key = rawLine.Substring(0, tab).Trim();
                if (!DateTakenTags.Contains(key, StringComparer.OrdinalIgnoreCase) || values.ContainsKey(key)) continue;
                string? parsed = ParseDate(rawLine.Substring(tab + 1));
                if (parsed != null) values[key] = parsed;
            }
            foreach (string tag in DateTakenTags) {
                if (values.TryGetValue(tag, out string? value)) return value;
            }
            return "";
        }

        /// <summary>A metadata date value as "yyyy-MM-dd HH:mm:ss", or null if it isn't a valid date.</summary>
        public static string? ParseDate(string? value) {
            if (value == null) return null;
            Match m = DateValue.Match(value);
            if (!m.Success) return null;
            int year = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int month = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            int day = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            int hour = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
            int minute = m.Groups[5].Success ? int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) : 0;
            int second = m.Groups[6].Success ? int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture) : 0;
            if (year < 1800 || year > 9999 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
            if (hour > 23 || minute > 59 || second > 59) return null;
            return new DateTime(year, month, day, hour, minute, second).ToString(StoredFormat, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// SQL for the quick filters: the photo's year (or month) is one of the selected ones, or with
        /// <paramref name="hide"/> none of them. Null when nothing is selected (no restriction). Values that
        /// aren't a year (or month) are ignored.
        /// </summary>
        public static string? YearsSql(IEnumerable<string>? years, bool hide) {
            var list = (years ?? Enumerable.Empty<string>()).Select(y => y.Trim())
                .Where(y => y.Length == 4 && y.All(char.IsAsciiDigit)).Distinct().OrderBy(y => y).ToList();
            if (list.Count == 0) return null;
            return "substr(" + DateSql + ",1,4) " + (hide ? "NOT IN" : "IN") + " ('" + string.Join("','", list) + "')";
        }

        public static string? MonthsSql(IEnumerable<string>? months, bool hide) {
            var list = (months ?? Enumerable.Empty<string>()).Select(m => m.Trim())
                .Where(m => int.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= 12)
                .Select(m => int.Parse(m, CultureInfo.InvariantCulture).ToString("00", CultureInfo.InvariantCulture)).Distinct().OrderBy(m => m).ToList();
            if (list.Count == 0) return null;
            return "substr(" + DateSql + ",6,2) " + (hide ? "NOT IN" : "IN") + " ('" + string.Join("','", list) + "')";
        }

        /// <summary>Most days before and after today for <see cref="OnThisDaySql"/>.</summary>
        public const int MaxDaysAround = 30;

        /// <summary>
        /// SQL for "on this day": taken up to <paramref name="days"/> days before or after today's date, in an earlier
        /// year. SQLite works out today when the filter runs, so a saved filter stays right the next day. 29 February
        /// counts as the 28th. Around New Year, photos of last week are not from an earlier year (hence the 180 days).
        /// </summary>
        /// <param name="now">SQLite's time value and modifiers for today (another day in the tests).</param>
        public static string OnThisDaySql(int days, string now = "'now','localtime'") {
            days = Math.Clamp(days, 0, MaxDaysAround);
            static string Day(string monthDay) => "replace(" + monthDay + ",'02-29','02-28')";
            var around = Enumerable.Range(-days, 2 * days + 1).Select(d => Day("strftime('%m-%d'," + now + ",'" + d.ToString("+0;-0;+0", CultureInfo.InvariantCulture) + " days')"));
            return Day("substr(" + DateSql + ",6,5)") + " IN (" + string.Join(",", around) + ") AND " + DateSql + " < date(" + now + ",'-180 days')";
        }

        /// <summary>
        /// Adds "on this day" to the other filters (<paramref name="others"/>, may be empty). On a day without such
        /// photos only the others apply, so that there is always something to show.
        /// </summary>
        public static string WithOnThisDay(string? others, int days, string now = "'now','localtime'") {
            string day = "(" + OnThisDaySql(days, now) + ")";
            string rest = string.IsNullOrWhiteSpace(others) ? "" : "(" + others + ") AND ";
            return rest + "(" + day + " OR NOT EXISTS (SELECT 1 FROM `FileNodes` LEFT JOIN mdb.Metadata USING (id) WHERE " + rest + day + "))";
        }

        /// <summary>
        /// Index with just the date taken: reading it instead of the metadata rows (several KB of text each) makes
        /// counting the years of 130,000 photos about five times faster.
        /// </summary>
        public const string TakenIndex = "Metadata_id_taken";

        public static string TakenIndexSql(string schema) {
            return "CREATE INDEX IF NOT EXISTS " + schema + TakenIndex + " ON `Metadata` (id, `taken`)";
        }

        /// <summary>Year counts of the photos, newest year first: SQL over FileNodes (f) and Metadata (m).</summary>
        public static string YearCountsSql(string metadataTable, bool useTakenIndex) {
            return "SELECT substr(COALESCE(NULLIF(m.`taken`,''), f.`modified`),1,4) AS y, COUNT(*) AS n " +
                   "FROM `FileNodes` f LEFT JOIN " + metadataTable + " m " + (useTakenIndex ? "INDEXED BY " + TakenIndex + " " : "") +
                   "ON m.id = f.id GROUP BY y ORDER BY y DESC";
        }
    }
}
