using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace RPS {
    /// <summary>
    /// The photo index when the photos come from Immich: the same tables as for folders, in files of their own, filled
    /// from Immich instead of a folder scan. Two extra tables: ImmichMatch, the photos Immich found for the filter (so
    /// it also works while the server is off), and ImmichState (when the index was updated).
    /// </summary>
    partial class FileDatabase {
        /// <summary>Filter for the photos in ImmichMatch.</summary>
        public const string ImmichMatchSQL = "`FileNodes`.id IN (SELECT id FROM ImmichMatch)";

        /// <summary>
        /// The folders of the photos in the saved index, and the folders those are in, with the number of photos in
        /// and below each. (Immich has a list too, but the key would need another permission for it.)
        /// </summary>
        public static List<KeyValuePair<string, long>> ImmichFoldersFromFile(string storePath) {
            var folders = new SortedDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(storePath)) try {
                using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = storePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString())) {
                    c.Open();
                    using (var command = new SqliteCommand("SELECT `parentpath`, COUNT(*) FROM `FileNodes` GROUP BY `parentpath`", c))
                    using (var reader = command.ExecuteReader()) while (reader.Read()) {
                        string path = reader.IsDBNull(0) ? "" : reader.GetString(0);
                        for (int i = path.IndexOf('/', 1 <= path.Length ? 1 : 0); i >= 0; i = i + 1 < path.Length ? path.IndexOf('/', i + 1) : -1) {
                            string folder = path.Substring(0, i + 1);
                            folders[folder] = (folders.TryGetValue(folder, out long n) ? n : 0) + reader.GetInt64(1);
                        }
                    }
                }
            } catch (SqliteException e) {
                System.Diagnostics.Debug.WriteLine("ImmichFoldersFromFile: " + e.Message); // no index yet
            }
            return folders.ToList();
        }

        void createImmichTables() {
            this.dbConnector.ExecuteNonQuery("CREATE TABLE IF NOT EXISTS ImmichMatch (id INTEGER PRIMARY KEY); CREATE TABLE IF NOT EXISTS ImmichState (`key` TEXT PRIMARY KEY, `value` TEXT); " +
                "CREATE INDEX IF NOT EXISTS `FileNodes_parentpath_filename` ON `FileNodes` (`parentpath`, `filename`);"); // "Path and filename" order
        }

        public string getImmichState(string key) {
            using (var command = new SqliteCommand("SELECT `value` FROM ImmichState WHERE `key` = @key;", this.dbConnector.connection)) {
                command.Parameters.AddWithValue("@key", key);
                return command.ExecuteScalar() as string;
            }
        }

        public void setImmichState(string key, string value) {
            using (var command = new SqliteCommand("INSERT OR REPLACE INTO ImmichState (`key`, `value`) VALUES (@key, @value);", this.dbConnector.connection)) {
                command.Parameters.AddWithValue("@key", key);
                command.Parameters.AddWithValue("@value", (object)value ?? DBNull.Value);
                command.ExecuteNonQuery();
            }
        }

        /// <summary>Immich id and index id of every photo in the index.</summary>
        public Dictionary<string, long> immichIds() {
            var ids = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            using (var command = new SqliteCommand("SELECT id, path FROM `FileNodes`;", this.dbConnector.connection))
            using (var reader = command.ExecuteReader()) {
                while (reader.Read()) {
                    string id = ImmichPath.IdOf(reader.GetString(1));
                    if (id != null) ids[id] = reader.GetInt64(0);
                }
            }
            return ids;
        }

        /// <summary>The index id of a photo by its Immich id, or 0.</summary>
        public long getIdFromImmichId(string immichId) {
            string from = ImmichPath.Prefix + immichId + "/";
            using (var command = new SqliteCommand("SELECT id FROM `FileNodes` WHERE path >= @from AND path < @to LIMIT 1;", this.dbConnector.connection)) {
                command.Parameters.AddWithValue("@from", from);
                command.Parameters.AddWithValue("@to", from.Substring(0, from.Length - 1) + "0"); // '0' follows '/'
                return Convert.ToInt64(command.ExecuteScalar() ?? 0L, CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Adds the photos or updates those already there; <paramref name="known"/> is kept up to date.</summary>
        public void putImmichPhotos(IReadOnlyCollection<ImmichAsset> assets, Dictionary<string, long> known) {
            if (this.readOnly || assets.Count == 0) return;
            SqliteConnection store = this.dbConnector.connection;
            this.toggleMetadataTransaction();
            if (this.readOnly) return; // locked by another RPS
            this.dbConnector.ExecuteNonQuery("BEGIN;");
            try {
                const string values = "`path` = @path, `parentpath` = @parentpath, `filename` = @filename, `created` = @created, `modified` = @modified, `size` = @size, `metainfoindexed` = 1, `" + SortColumns.DateTaken + "` = @taken";
                using (var insert = new SqliteCommand("INSERT INTO `FileNodes` (`path`, `parentpath`, `filename`, `created`, `modified`, `size`, `metainfoindexed`, `" + SortColumns.DateTaken + "`) VALUES (@path, @parentpath, @filename, @created, @modified, @size, 1, @taken); SELECT last_insert_rowid();", store))
                using (var update = new SqliteCommand("UPDATE `FileNodes` SET " + values + " WHERE id = @id;", store))
                using (var meta = new SqliteCommand("INSERT OR REPLACE INTO `Metadata` (`id`, `all`, `width`, `height`, `area`, `taken`) VALUES (@id, @metadata, @width, @height, @area, @taken);", this.metaDataDbConnector.connection)) {
                    foreach (ImmichAsset a in assets) {
                        string taken = MetadataDates.FromMetadata(a.Metadata);
                        bool exists = known.TryGetValue(a.Id, out long id);
                        SqliteCommand command = exists ? update : insert;
                        command.Parameters.Clear();
                        if (exists) command.Parameters.AddWithValue("@id", id);
                        command.Parameters.AddWithValue("@path", a.Path);
                        command.Parameters.AddWithValue("@parentpath", a.ParentPath);
                        command.Parameters.AddWithValue("@filename", a.FileName);
                        command.Parameters.AddWithValue("@created", SqliteCompat.ToDb(a.Created));
                        command.Parameters.AddWithValue("@modified", SqliteCompat.ToDb(a.Modified));
                        command.Parameters.AddWithValue("@size", a.Size);
                        command.Parameters.AddWithValue("@taken", taken != "" ? taken : SqliteCompat.ToDb(a.Modified));
                        if (exists) command.ExecuteNonQuery();
                        else known[a.Id] = id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);

                        meta.Parameters.Clear();
                        meta.Parameters.AddWithValue("@id", id);
                        meta.Parameters.AddWithValue("@metadata", a.Metadata);
                        meta.Parameters.AddWithValue("@width", a.Width);
                        meta.Parameters.AddWithValue("@height", a.Height);
                        meta.Parameters.AddWithValue("@area", (long)a.Width * a.Height);
                        meta.Parameters.AddWithValue("@taken", taken);
                        meta.ExecuteNonQuery();
                    }
                }
            } finally {
                this.dbConnector.ExecuteNonQuery("COMMIT;");
                this.toggleMetadataTransaction(true);
            }
            this.contentChanged();
            this.filterOutOfDate += assets.Count;
        }

        /// <summary>Removes photos from the index (they are no longer shown in Immich).</summary>
        public void removeImmichPhotos(IReadOnlyCollection<long> ids) {
            if (this.readOnly || ids.Count == 0) return;
            this.toggleMetadataTransaction();
            if (this.readOnly) return;
            this.dbConnector.ExecuteNonQuery("BEGIN;");
            try {
                using (var node = new SqliteCommand("DELETE FROM `FileNodes` WHERE id = @id;", this.dbConnector.connection))
                using (var meta = new SqliteCommand("DELETE FROM `Metadata` WHERE id = @id;", this.metaDataDbConnector.connection)) {
                    var nodeId = node.Parameters.Add("@id", SqliteType.Integer);
                    var metaId = meta.Parameters.Add("@id", SqliteType.Integer);
                    foreach (long id in ids) {
                        nodeId.Value = metaId.Value = id;
                        node.ExecuteNonQuery();
                        meta.ExecuteNonQuery();
                    }
                }
            } finally {
                this.dbConnector.ExecuteNonQuery("COMMIT;");
                this.toggleMetadataTransaction(true);
            }
            this.contentChanged();
            this.filterOutOfDate = Constants.reloadFilters; // the filtered list must not offer them any more
        }

        /// <summary>Replaces the photos found for the filter. In one step, so a slide never sees half a list.</summary>
        public void setImmichMatches(IEnumerable<long> ids) {
            this.dbConnector.ExecuteNonQuery("BEGIN;");
            try {
                this.dbConnector.ExecuteNonQuery("DELETE FROM ImmichMatch;");
                using (var insert = new SqliteCommand("INSERT OR IGNORE INTO ImmichMatch (id) VALUES (@id);", this.dbConnector.connection)) {
                    var id = insert.Parameters.Add("@id", SqliteType.Integer);
                    foreach (long value in ids) { id.Value = value; insert.ExecuteNonQuery(); }
                }
            } finally {
                this.dbConnector.ExecuteNonQuery("COMMIT;");
            }
            this.filterOutOfDate = Constants.reloadFilters;
        }

        /// <summary>Replaces only the metadata text (a rating given on the slide).</summary>
        public void updateMetadataText(long id, string metadata) {
            if (this.readOnly) return;
            using (var command = new SqliteCommand("UPDATE `Metadata` SET `all` = @metadata WHERE id = @id;", this.metaDataDbConnector.connection)) {
                command.Parameters.AddWithValue("@id", id);
                command.Parameters.AddWithValue("@metadata", metadata);
                command.ExecuteNonQuery();
            }
        }
    }
}
