#nullable enable
using System.Linq;

namespace RPS {
    /// <summary>
    /// Sequential order: the photo list columns each "Sort by" choice orders on, and the SQL that steps through them.
    /// Photos with equal values are ordered by id, so every photo has one place in the order.
    /// </summary>
    public static class SortColumns {
        /// <summary>
        /// Photo list column with the date taken from the metadata, or the file's modified date when there is none
        /// (yet). Kept in the photo list (store.sqlite) so sequential order can use an index; the metadata itself is in
        /// meta.sqlite.
        /// </summary>
        public const string DateTaken = "dateTaken";

        /// <summary>
        /// The columns for a "Sort by" value; anything unknown sorts by <paramref name="fallback"/>. The "path" of a
        /// photo in Immich starts with its id, so those are sorted by folder and filename instead.
        /// </summary>
        public static string[] For(string? sortBy, string fallback = "path", bool immich = false) {
            switch (sortBy) {
                case "path": return immich ? new[] { "parentpath", "filename" } : new[] { "path" };
                case "created": return new[] { "created" };
                case "modified": return new[] { "modified" };
                case "size": return new[] { "size" };
                case "taken": return new[] { DateTaken };
                // Each folder (often one event) in the order its photos were taken, folders by path
                case "folderTaken": return new[] { "parentpath", DateTaken };
                default: return For(sortBy == fallback ? "path" : fallback, "path", immich);
            }
        }

        /// <summary>ORDER BY list: the columns, then id, all in one direction.</summary>
        public static string OrderBy(string[] columns, SortOrder direction) {
            return string.Join(", ", columns.Select(c => "`" + c + "` " + direction)) + ", id " + direction;
        }

        /// <summary>
        /// WHERE condition for the photos after (">") or before ("&lt;") photo @id in this order, comparing the sort
        /// columns and id together (SQLite row values).
        /// </summary>
        public static string After(string table, string[] columns, string than) {
            string list = string.Join(", ", columns.Select(c => "`" + c + "`")) + ", id";
            return "(" + list + ") " + than + " (SELECT " + list + " FROM `" + table + "` WHERE `" + table + "`.id = @id)";
        }
    }
}
