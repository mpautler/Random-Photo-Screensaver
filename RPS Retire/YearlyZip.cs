#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RPS {
    /// <summary>The name of the zip, in which {Year} stands for the year the photo is retired in: a new zip every year.</summary>
    public static class YearlyZip {
        public const string Default = "_retired{Year}.zip";
        const string Year = "{Year}";

        /// <summary>
        /// The name to save and use. "_retired.zip" was the default before, and setup saved it like a name that was
        /// chosen, so it means the default too.
        /// </summary>
        public static string Pattern(string? saved) {
            string name = Retirer.ZipNameOrDefault(saved);
            return name.Equals(Retirer.DefaultZipName, StringComparison.OrdinalIgnoreCase) ? Default : name;
        }

        public static string Name(string? saved, int year) =>
            Pattern(saved).Replace(Year, year.ToString("0000", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The zips an earlier run may have put a photo in without finishing it: this year's, last year's and, with the
        /// default name, the one from before there was a year in it.
        /// </summary>
        public static IReadOnlyList<string> Recent(string? saved, int year) {
            var names = new List<string> { Name(saved, year), Name(saved, year - 1) };
            if (Pattern(saved) == Default) names.Add(Retirer.DefaultZipName);
            return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
