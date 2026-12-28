using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using System.IO;
using System.Security.Permissions;
using System.Windows.Forms;
using System.Data;
using System.Diagnostics;
using System.Collections.Concurrent;
//using System.Configuration;

namespace RPS {
    partial class FileDatabase {
        DBConnector dbConnector;
        DBConnector metaDataDbConnector;
        // Batches metadata writes. Plain BEGIN/COMMIT, because an ADO.NET transaction in Microsoft.Data.Sqlite
        // would require every command on the connection to be enlisted in it.
        bool metaDataTransactionOpen = false;
        int filterOutOfDate = 0;
        bool useFilter = false;
        public bool readOnly = false;
        string filterSQL = null;
        DateTime filterDay; // when the filtered list was made: "on this day" is another list tomorrow

        // Photos in the current table (FileNodes or Filter); -1 when it has to be counted again
        long cachedCount = -1;
        string cachedCountTable = null;
        // Changes when the photos in the current table may have changed, so the shuffle deck is dealt again
        long contentVersion = 0;
        long deckVersion = -1;
        string deckTable = null;
        readonly ShuffleDeck deck = new ShuffleDeck();
        // Photos shown in this round of "show every photo once"; saved with store.sqlite (table Shown)
        readonly HashSet<long> shown = new HashSet<long>();
        static readonly Random random = new Random();

        /// <summary>The photos come from Immich, not from folders: a separate index (see FileDatabase.Immich.cs).</summary>
        readonly bool immich;

        /// <summary>The index file: each photo source has its own, so switching keeps both.</summary>
        public static string StorePath(bool immich) { return Constants.selectProgramAppDataFolder(immich ? Constants.ImmichDbFileName : Constants.DbFileName); }
        public static string MetaPath(bool immich) { return Constants.selectProgramAppDataFolder(immich ? Constants.ImmichMetadataFileName : Constants.MetadataFileName); }

        public FileDatabase(bool readOnly, bool immich = false) {
            this.readOnly = readOnly;
            this.immich = immich;
            this.dbConnector = new DBConnector(StorePath(immich), Constants.FileNodesDefinition);
            this.loadShown();
            if (immich) this.createImmichTables();

            // Connect to metadata regardless so it can be switched on whilst running
            string mdbPath = MetaPath(immich);
            this.metaDataDbConnector = new DBConnector(
                mdbPath, 
                Constants.MetadataDefinition, 
                false
            );

            this.dbConnector.ExecuteNonQuery(@"ATTACH DATABASE '" + mdbPath + "' AS mdb;");
        }

        public void CloseConnections() {
            this.dbConnector.Close();
            this.toggleMetadataTransaction(true);
            this.metaDataDbConnector.Close();
        }

        public void setFilterSQL(string sql) {
            this.filterSQL = sql.Replace("\\t", "\t").Replace("\\n", "\n");
            this.useFilter = true;
            this.filterReady(true);
        }

        public void resetFilter() {
            this.filterReady(true);
        }

        public void resetIfChangedFilter() {
            if (this.filterOutOfDate > 0) this.filterReady(true);
        }

        public void clearFilter() {
            this.useFilter = false;
            this.contentChanged();
        }

        /// <summary>The photos in the index (or the filtered list) changed: count again and re-deal the shuffle.</summary>
        void contentChanged() {
            this.cachedCount = -1;
            this.contentVersion++;
        }
        public string filterReady() {
            return this.filterReady(false);
        }

        public string filterReady(bool force) {
            if (!this.useFilter) return "FileNodes";
            bool newDay = this.filterDay != DateTime.Today && this.filterSQL.Contains("'now'");
            if (this.useFilter && (this.filterOutOfDate >= Constants.reloadFilters || newDay || force)) {
                DateTime today = DateTime.Today;
                SqliteCommand command;
                System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
                sw.Start();
                command = new SqliteCommand("DROP TABLE IF EXISTS Filter;", this.dbConnector.connection);
                command.ExecuteNonQuery();
                // The filter can test any column, including the metadata text (`all`), but the list only keeps the
                // index columns and the small metadata ones. Copying the metadata text (kilobytes per photo) made the
                // list hundreds of MB for a large library, and without an index every slide read all of it
                // (about 1.2 s per slide for 130,000 photos). The slideshow reads the metadata text by id.
                command = new SqliteCommand(FilterTableSQL(this.filterSQL), this.dbConnector.connection);
                command.ExecuteNonQuery();
                foreach (string column in new[] { "id", "path", "created", "modified", "size", SortColumns.DateTaken }) {
                    command = new SqliteCommand("CREATE INDEX temp.Filter_" + column + " ON Filter(" + column + ");", this.dbConnector.connection);
                    command.ExecuteNonQuery();
                }
                command = new SqliteCommand("CREATE INDEX temp.Filter_folder_taken ON Filter(parentpath, " + SortColumns.DateTaken + ");", this.dbConnector.connection);
                command.ExecuteNonQuery();
                if (this.immich) this.dbConnector.ExecuteNonQuery("CREATE INDEX temp.Filter_folder_name ON Filter(parentpath, filename);");
                this.contentChanged();
                sw.Stop();
                //Debug.WriteLine("Applying filter: " + DBConnector.ToReadableString(command) + sw.ElapsedMilliseconds + "ms");

                this.filterOutOfDate = 0;
                this.filterDay = today;
            }
            return "Filter";
        }

        /// <summary>SQL creating the filtered list: index columns plus width/height/area, filtered on any column.</summary>
        internal static string FilterTableSQL(string filterSQL) {
            string sql = "CREATE TEMP TABLE Filter AS SELECT `FileNodes`.*, mdb.Metadata.width, mdb.Metadata.height, mdb.Metadata.area " +
                         "FROM `FileNodes` LEFT JOIN mdb.Metadata USING (id)";
            return string.IsNullOrWhiteSpace(filterSQL) ? sql : sql + " WHERE " + filterSQL;
        }

        public DataTable runSQLByPassFilter(string subQuery) {
            SqliteCommand sqlCommand = new SqliteCommand("SELECT * FROM `FileNodes` LEFT JOIN mdb.Metadata USING (id) WHERE " + subQuery, this.dbConnector.connection);
            DataTable dt = SqliteCompat.Load(sqlCommand.ExecuteReader());
            return dt;
        }

        public void addFileToDB(FileInfo fi) {
            /****
             * 	New DB	Existing DB
             * 	One statement                                   (new DB)    (existing data)
             * 	        INSERT REPLACE	                        929ms	    1013ms
             * 	is slower then tw
             * 	        SELECT => nothing, INSERT or UPDATE	    570ms	    549ms
             * 	        
             * Tested single line statement: SqliteCommand insertSQL = new SqliteCommand("INSERT OR IGNORE INTO FileNodes (path, parentpath, created, modified, size) VALUES (@path, @pathHash, @parentPathHash, @created, @modified, @size) ", this.dbConnector.connection);
             *****/
            if (this.readOnly) return;

            SqliteCommand command;
            command = new SqliteCommand("SELECT id, created, modified, size FROM `FileNodes` WHERE path = @path LIMIT 1 COLLATE NOCASE;", this.dbConnector.connection);
            command.Parameters.AddWithValue("@path", fi.FullName);
            DataTable dt = SqliteCompat.Load(command.ExecuteReader());
            //try {
            //} catch (System.InvalidOperationException ioe) {
                //MessageBox.Show("addFileToDB " + e.Message);
                // ToDo debug and work out exceptions that can occur here
              //  return;
            //}
            bool executeNonQuery = false;
            if (dt.Rows.Count > 0) {
                if ((DateTime)dt.Rows[0]["created"] != fi.CreationTime ||
                    (DateTime)dt.Rows[0]["modified"] != fi.LastWriteTime ||
                    (long)dt.Rows[0]["size"] != fi.Length) 
                {
                    // The metadata is read again; until then the date taken is the file's modified date
                    command = new SqliteCommand("UPDATE `FileNodes` SET `created` = @created, `filename` = @filename, `modified` = @modified, `" + SortColumns.DateTaken + "` = @modified, `size` = @size, `metainfoindexed` = 0 WHERE `id` = @id", this.dbConnector.connection);
                    command.Parameters.AddWithValue("@id", (long)dt.Rows[0]["id"]);
                    executeNonQuery = true;
                }
            } else {
                command = new SqliteCommand("INSERT INTO FileNodes (`path`, `parentpath`, `filename`, `created`, `modified`, `" + SortColumns.DateTaken + "`, `size`) " +
                                                           "VALUES (@path,  @parentpath,  @filename,  @created,  @modified,  @modified,  @size) ", this.dbConnector.connection);
                command.Parameters.AddWithValue("@path", fi.FullName);
                // Add trailing slash so we can filter on complete paths ('c:\test\' won't match 'c:\testing\')
                command.Parameters.AddWithValue("@parentpath", Utils.addTrailingSlash(fi.DirectoryName));
                executeNonQuery = true;
            }
            if (executeNonQuery) { 
                command.Parameters.AddWithValue("@created", SqliteCompat.ToDb(fi.CreationTime));
                command.Parameters.AddWithValue("@modified", SqliteCompat.ToDb(fi.LastWriteTime));
                command.Parameters.AddWithValue("@filename", fi.Name);
                command.Parameters.AddWithValue("@size", fi.Length);
                System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
                sw.Start();
                command.ExecuteNonQuery();
                sw.Stop();
                //Debug.WriteLine(DBConnector.ToReadableString(command) + " " + sw.ElapsedMilliseconds + "ms");
                this.filterOutOfDate++;
                if (dt.Rows.Count == 0) this.contentChanged();
            }
        }

        public DataRow getFirstImage(string orderBy, SortOrder direction) {
            return getFirstImage(orderBy, direction, 0);
        }

        public DataRow getFirstImage(string orderBy, SortOrder direction, long offset) {
            string tableName = this.filterReady();
            SqliteCommand command;
            if (direction == null) direction = new SortOrder(SortOrder.Direction.ASC);
            string[] columns = SortColumns.For(orderBy, "created", this.immich);
            command = new SqliteCommand("SELECT * FROM `" + tableName + "` ORDER BY " + SortColumns.OrderBy(columns, direction) + " LIMIT 1 OFFSET " + Math.Abs(offset) + ";", this.dbConnector.connection);
            return DBConnector.executeReaderFirstDataRow(command);
        }

        public DataRow getImageById(long id, long offset) {
            return this.getImageById(id, offset, null, null);
        }

        public DataRow getImageById(long id, long offset, string sortByColumn, SortOrder sortByDirection) {
            string tableName = this.filterReady();
            SqliteCommand command;
            DataRow dr;
            if (offset == 0) {
                command = new SqliteCommand("SELECT * FROM `" + tableName + "` WHERE (id = @id) LIMIT 1;", this.dbConnector.connection);
                command.Parameters.AddWithValue("@id", id);
                dr = DBConnector.executeReaderFirstDataRow(command);
                if (dr == null) {
                    return this.getFirstImage(sortByColumn, sortByDirection);
                }
            } else {
                string[] columns = SortColumns.For(sortByColumn, "path", this.immich);
                if (sortByDirection == null) sortByDirection = new SortOrder(SortOrder.Direction.ASC);
                string than = "<";

                if (sortByDirection.isDESC()) offset *= -1;
                if (offset < 0) {
                    than = "<";
                    sortByDirection.setDESC();
                } else {
                    than = ">";
                    sortByDirection.setASC();
                }

                string sql = "FROM `" + tableName + "` WHERE " + SortColumns.After(tableName, columns, than) + " " +
                             "ORDER BY " + SortColumns.OrderBy(columns, sortByDirection);

                command = new SqliteCommand(@"SELECT * " + sql + " LIMIT 1 OFFSET " + (Math.Abs(offset)-1) + ";", this.dbConnector.connection);
                command.Parameters.AddWithValue("@id", id);
                dr = DBConnector.executeReaderFirstDataRow(command);
                if (dr == null) {
                    command = new SqliteCommand(@"SELECT COUNT(`" + tableName + "`.id) " + sql, this.dbConnector.connection);
                    command.Parameters.AddWithValue("@id", id);
                    dr = DBConnector.executeReaderFirstDataRow(command);
                    if (dr != null) {
                        if (offset < 0) offset += Convert.ToInt32(dr[0])+1;
                        else offset -= Convert.ToInt32(dr[0])+1;
                        if (this.nrImagesFilter() > 0) {
                            offset = offset % this.nrImagesFilter();
                        }
                        dr = getFirstImage(sortByColumn ?? "path", sortByDirection, offset);
                    }
                }
            }
            return dr;
        }

        public DataRow getRandomImage(long offset) {
            long? id = this.randomId();
            if (id == null) return null;
            return getImageById(id.Value, offset);
        }

        /// <summary>
        /// A random photo by position, using the cached count: about 1 ms for 130,000 photos.
        /// ORDER BY RANDOM() computed a random number for every photo (16 ms; 700 ms with a filter).
        /// </summary>
        public long? randomId() {
            string tableName = this.filterReady();
            for (int attempt = 0; attempt < 2; attempt++) {
                long count = this.nrImagesFilter();
                if (count <= 0) return null;
                SqliteCommand command = new SqliteCommand("SELECT id FROM `" + tableName + "` LIMIT 1 OFFSET @offset;", this.dbConnector.connection);
                command.Parameters.AddWithValue("@offset", random.NextInt64(count));
                DataRow dr = DBConnector.executeReaderFirstDataRow(command);
                if (dr != null) return Convert.ToInt64(dr["id"]);
                this.cachedCount = -1; // photos removed since counting: count again
            }
            return null;
        }

        /// <summary>
        /// The next photo in random order. Photos among the recent showings (this session's history and the history
        /// remembered from earlier sessions) are avoided. With <paramref name="everyPhotoOnce"/>, every photo is shown
        /// once before any is repeated; the round's progress is kept in store.sqlite, so it continues after a restart.
        /// <paramref name="newRound"/> is set when all photos were shown and a new round started.
        /// </summary>
        public long? nextRandomId(bool everyPhotoOnce, RecentlyShown recent, out bool newRound) {
            newRound = false;
            string tableName = this.filterReady();
            if (!everyPhotoOnce) {
                long window = recent.WindowFor(Math.Max(0, this.nrImagesFilter()));
                long? id = null;
                // A photo outside the window is found within a few tries: the window is at most half the photos
                for (int tries = 0; tries < 20; tries++) {
                    id = this.randomId();
                    if (id == null || !recent.ShownWithin(id.Value, window)) break;
                }
                return id;
            }
            if (this.deckVersion != this.contentVersion || this.deckTable != tableName || this.deck.Remaining == 0) {
                List<long> available = this.allIds(tableName);
                if (available.Count == 0) return null;
                if (!this.deck.Deal(available, this.shown, random)) {
                    // Every photo was shown: forget this round (only for these photos, in case a filter is on)
                    new SqliteCommand("DELETE FROM Shown WHERE id IN (SELECT id FROM `" + tableName + "`);", this.dbConnector.connection).ExecuteNonQuery();
                    this.shown.ExceptWith(available);
                    long window = recent.WindowFor(available.Count);
                    this.deck.NewRound(available, id => recent.ShownWithin(id, window), random);
                    newRound = true;
                }
                this.deckVersion = this.contentVersion;
                this.deckTable = tableName;
            }
            long? next = this.deck.Next();
            if (next != null) this.markShown(next.Value);
            return next;
        }

        List<long> allIds(string tableName) {
            var ids = new List<long>();
            using (var command = new SqliteCommand("SELECT id FROM `" + tableName + "`;", this.dbConnector.connection))
            using (var reader = command.ExecuteReader()) {
                while (reader.Read()) ids.Add(reader.GetInt64(0));
            }
            return ids;
        }

        void loadShown() {
            this.dbConnector.ExecuteNonQuery("CREATE TABLE IF NOT EXISTS Shown (id INTEGER PRIMARY KEY);");
            this.shown.UnionWith(this.allIds("Shown"));
        }

        void markShown(long id) {
            if (!this.shown.Add(id)) return;
            var command = new SqliteCommand("INSERT OR IGNORE INTO Shown (id) VALUES (@id);", this.dbConnector.connection);
            command.Parameters.AddWithValue("@id", id);
            command.ExecuteNonQuery();
        }

        /// <summary>Photos shown in the current round of "show every photo once", and photos left in it.</summary>
        public int shownThisRound { get { return this.shown.Count; } }

        /// <summary>Whether the photo is in the current list (index, or filtered list); no fallback to another photo.</summary>
        public bool imageExists(long id) {
            string tableName = this.filterReady();
            var command = new SqliteCommand("SELECT 1 FROM `" + tableName + "` WHERE id = @id LIMIT 1;", this.dbConnector.connection);
            command.Parameters.AddWithValue("@id", id);
            return command.ExecuteScalar() != null;
        }

        public long getIdFromPath(string path) {
            SqliteCommand command = new SqliteCommand("SELECT id FROM `FileNodes` WHERE path = @path;", this.dbConnector.connection);
            command.Parameters.AddWithValue("@path", path);
            DataRow dr = DBConnector.executeReaderFirstDataRow(command);
            if (dr == null) return 0;
            return Convert.ToInt32(dr["id"]);
        }

        public int deleteFromDB(string path) {
            long id = getIdFromPath(path);
            if (id == 0) return -1;
            return deleteFromDB(id);
        }

        public int deleteFromDB(long id) {
            if (this.readOnly) return -1;
            string tableName = this.filterReady();
            SqliteCommand command = new SqliteCommand("DELETE FROM `FileNodes` WHERE id = @id;", this.dbConnector.connection);
            command.Parameters.AddWithValue("@id", id);
            int r = command.ExecuteNonQuery();
            if (tableName != "FileNodes") {
                // Also from the filtered list, or the photo could come up again until the list is made anew
                command = new SqliteCommand("DELETE FROM `" + tableName + "` WHERE id = @id;", this.dbConnector.connection);
                command.Parameters.AddWithValue("@id", id);
                command.ExecuteNonQuery();
            }
            if (r > 0) this.contentChanged();
            command = new SqliteCommand("DELETE FROM `Metadata` WHERE id = @id;", this.metaDataDbConnector.connection);
            command.Parameters.AddWithValue("@id", id);
            try { 
                r += command.ExecuteNonQuery();
            } catch (Exception e) {
                Debug.WriteLine("Error on deleteFromDB " + e.Message);
            }
            return r;
        }

        public int purgeMediaDatabase() {
            if (this.readOnly) return -1;
            try {
                this.resetIndex();
            } catch (Exception e) {
                Debug.WriteLine("Failed to empty media database " + e.Message);
            }
            return 0;
        }

        /// <summary>
        /// Empties the photo index (FileNodes), the metadata read from the photos and the "show every photo once"
        /// progress (#16). Settings are in settings.sqlite and are not touched. Ids are AUTOINCREMENT, so photos
        /// indexed again get new ids and remembered slide history can't point at a different photo.
        /// </summary>
        public void resetIndex() {
            if (this.readOnly) throw new InvalidOperationException("The photo index is in use by another copy of RPS");
            this.toggleMetadataTransaction(true);
            this.dbConnector.ExecuteNonQuery("DELETE FROM `FileNodes`; DELETE FROM `Shown`;");
            if (this.immich) this.dbConnector.ExecuteNonQuery("DELETE FROM ImmichMatch; DELETE FROM ImmichState;");
            this.metaDataDbConnector.ExecuteNonQuery("DELETE FROM `Metadata`;");
            this.shown.Clear();
            this.contentChanged();
            if (this.useFilter) this.filterOutOfDate = Constants.reloadFilters;
            // store.sqlite is kept in memory: write it now, so the file never keeps photos whose metadata is gone
            this.dbConnector.saveDBToFile();
            // Give the space back (a large library's metadata is hundreds of MB); not essential
            try { this.metaDataDbConnector.ExecuteNonQuery("VACUUM;"); } catch (Exception e) { Debug.WriteLine("VACUUM meta: " + e.Message); }
        }

        /// <summary>
        /// <see cref="resetIndex"/> when no slideshow is running in this process (settings window, /r). The caller makes
        /// sure no other copy of RPS has the databases open.
        /// </summary>
        public static void ResetIndexFiles(bool immich = false) {
            var database = new FileDatabase(false, immich);
            try {
                database.resetIndex();
            } finally {
                database.CloseConnections();
            }
        }

        public int purgeMetadata() {
            if (this.readOnly) return -1;

            //string where = "WHERE NOT parentpath LIKE \"" + String.Join("%\" AND NOT parentpath LIKE \"", folders) + "%\"";
            SqliteCommand command;
            int r = 0;
            try {
                command = new SqliteCommand("SELECT id FROM mdb.Metadata WHERE mdb.Metadata.id in (SELECT mdb.Metadata.id FROM mdb.Metadata LEFT JOIN `FileNodes` ON mdb.Metadata.id = `FileNodes`.`id` WHERE `FileNodes`.`id` IS NULL);", this.dbConnector.connection);
                //command = new SqliteCommand("DELETE FROM mdb.Metadata WHERE mdb.Metadata.id in (SELECT `FileNodes`.`id` FROM `FileNodes` LEFT JOIN mdb.Metadata ON mdb.Metadata.id = FileNodes.id WHERE mdb.Metadata.id IS NULL);", this.dbConnector.connection);
                //r = command.ExecuteNonQuery();
                DataTable dt = SqliteCompat.Load(command.ExecuteReader());
                foreach (DataRow row in dt.Rows) {

                    command = new SqliteCommand("DELETE FROM `Metadata` WHERE id = @id;", this.metaDataDbConnector.connection);
                    command.Parameters.AddWithValue("@id", row["id"]);
                    r += command.ExecuteNonQuery();
                    if (r % 200 == 0) this.toggleMetadataTransaction();
                }
                this.toggleMetadataTransaction();
            } catch (Exception e) {
                Debug.WriteLine("purgeMetadata " + e.Message);
            }
            return r;
        }

        public int purgeNotMatchingParentFolders(ConcurrentQueue<string> folders, bool exactMatchFolders, List<string> excludedSubfolders) {
            if (this.readOnly) return -1;

            string match = "%";
            if (exactMatchFolders) match = "";
            string where = "WHERE NOT parentpath LIKE \"" + String.Join(match + "\" AND NOT parentpath LIKE \"", folders) + match + "\"";
            if (excludedSubfolders.Count > 0) {
                where += " OR parentpath LIKE \"%\\" + String.Join("\\%\" OR parentpath LIKE \"%\\", excludedSubfolders) + "\\%\"";
            }
            SqliteCommand command;
            int r = 0;

            command = new SqliteCommand("DELETE FROM `FileNodes` " + where + ";", this.dbConnector.connection);
            Debug.WriteLine(command.CommandText);
            try {
                r += command.ExecuteNonQuery();
                if (r > 0) this.contentChanged();
            } catch (Exception) {
                return -1;
            }
            return r;
        }

        public int purgeMatchingParentPaths(string fullpath) {
            if (this.readOnly) return -1;

            //Debug.WriteLine(this.nrImagesInDB());

            string where = "WHERE parentpath LIKE \"" + fullpath + "%\"";
            SqliteCommand command;
            int r = 0;
            command = new SqliteCommand("DELETE FROM `FileNodes` " + where + ";", this.dbConnector.connection);
            //Debug.WriteLine(command.CommandText);
            try {
                r += command.ExecuteNonQuery();
                if (r > 0) this.contentChanged();
            } catch (Exception) {
                return -1;
            }

            //Debug.WriteLine(this.nrImagesInDB());
            
            return r;
        }

        public void storePersistant() {
            if (this.readOnly) return;

            this.dbConnector.saveDBToFile();
        }

        public string getMetadataById(long id) {
            string tableName = this.filterReady();
            SqliteCommand command = new SqliteCommand("SELECT `all` FROM `Metadata` WHERE id = @id;", this.metaDataDbConnector.connection);
            command.Parameters.AddWithValue("@id", id);
            DataRow dr = DBConnector.executeReaderFirstDataRow(command);
            if (dr != null && dr.Table.Columns.Contains("all")) {
                return Convert.ToString(dr["all"]);
            } else return null;
        }

        public int nrImagesInDB() {
            string tableName = this.filterReady();
            SqliteCommand command = new SqliteCommand("SELECT COUNT(id) FROM `FileNodes`;", this.dbConnector.connection);
            DataRow dr = DBConnector.executeReaderFirstDataRow(command);
            if (dr != null) return Convert.ToInt32(dr[0]);
            else return -1;
        }

        public int nrImagesFilter() {
            string tableName = this.filterReady();
            if (this.cachedCount >= 0 && this.cachedCountTable == tableName) return (int)this.cachedCount;
            SqliteCommand command = new SqliteCommand("SELECT COUNT(id) FROM `" + tableName + "`;", this.dbConnector.connection);
            DataRow dr = DBConnector.executeReaderFirstDataRow(command);
            if (dr == null) return -1;
            this.cachedCount = Convert.ToInt64(dr[0]);
            this.cachedCountTable = tableName;
            return (int)this.cachedCount;
        }

        public int nrMetadataImagesToProcess() {
            SqliteCommand command = new SqliteCommand("SELECT COUNT(id) FROM `FileNodes` WHERE metainfoindexed = 0 LIMIT 1;", this.dbConnector.connection);
            DataRow dr = DBConnector.executeReaderFirstDataRow(command);
            if (dr != null) return Convert.ToInt32(dr[0]);
            else return -1;
        }

        public DataRow nextMetadataLessImage() {
            SqliteCommand command = new SqliteCommand("SELECT * FROM `FileNodes` WHERE metainfoindexed = 0 LIMIT 1;", this.dbConnector.connection);
            return DBConnector.executeReaderFirstDataRow(command);
        }

        public void toggleMetadataTransaction() {
            this.toggleMetadataTransaction(false);
        }

        public void toggleMetadataTransaction(bool closeOnly) {
            try {
                if (this.metaDataTransactionOpen) {
                    this.metaDataTransactionOpen = false;
                    this.metaDataDbConnector.ExecuteNonQuery(this.readOnly ? "ROLLBACK;" : "COMMIT;");
                }
                if (!closeOnly) {
                    this.metaDataDbConnector.ExecuteNonQuery("BEGIN;");
                    this.metaDataTransactionOpen = true;
                }
            } catch (SqliteException se) {
                if (se.SqliteErrorCode == DBConnector.DatabaseIsLocked) {
                    this.readOnly = true;
                }
            }
        }

        public bool updateFileNodesPath(long id, string path) {
            if (this.readOnly) return false;
            try {
                SqliteCommand command = new SqliteCommand("UPDATE `FileNodes` SET `path` = @path, `filename` = @filename WHERE id = @id;", this.dbConnector.connection);
                command.Parameters.AddWithValue("@id", id);
                command.Parameters.AddWithValue("@path", path);
                command.Parameters.AddWithValue("@filename", Path.GetFileName(path));
                command.ExecuteNonQuery();
                this.filterOutOfDate+=5;
            } catch (SqliteException se) {
                if (se.SqliteErrorCode == DBConnector.DatabaseIsLocked) {
                    this.readOnly = true;
                    return false;
                }
            }
            return true;
        }

        public bool renameFolderPaths(string oldPath, string newPath) {
            if (this.readOnly) return false;
            try {
                SqliteCommand command = new SqliteCommand("UPDATE `FileNodes` SET `path` = replace(`path`, @oldPath, @newPath), `parentpath` = replace(`parentpath`, @oldPath, @newPath)  WHERE `path` LIKE @searchPath;", this.dbConnector.connection);
                command.Parameters.AddWithValue("@oldPath", oldPath);
                command.Parameters.AddWithValue("@newPath", newPath);
                command.Parameters.AddWithValue("@searchPath", oldPath + "%");
                command.ExecuteNonQuery();
                Console.WriteLine(DBConnector.ToReadableString(command));
                this.filterOutOfDate += 5;
            } catch (SqliteException se) {
                if (se.SqliteErrorCode == DBConnector.DatabaseIsLocked) {
                    this.readOnly = true;
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Photos in the index, and how many of them <paramref name="filterSql"/> matches (null without a filter, or if the
        /// filter can't be counted). For the summary on the Photos tab.
        /// </summary>
        public (long photos, long? matching) counts(string filterSql) {
            return Counts(this.dbConnector.connection, "mdb.Metadata", filterSql);
        }

        /// <summary><see cref="counts"/> from the database files (read-only), for the settings window on its own.</summary>
        public static (long photos, long? matching) CountsFromFiles(string storePath, string metaPath, string filterSql) {
            if (!File.Exists(storePath)) return (0, string.IsNullOrWhiteSpace(filterSql) ? (long?)null : 0);
            using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = storePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString())) {
                c.Open();
                string metaTable = null;
                if (File.Exists(metaPath)) {
                    using (var attach = new SqliteCommand("ATTACH DATABASE @path AS mdb", c)) {
                        attach.Parameters.AddWithValue("@path", metaPath);
                        try { attach.ExecuteNonQuery(); metaTable = "mdb.Metadata"; } catch (SqliteException) { }
                    }
                }
                return Counts(c, metaTable, filterSql);
            }
        }

        internal static (long photos, long? matching) Counts(SqliteConnection c, string metaTable, string filterSql) {
            long photos;
            using (var command = new SqliteCommand("SELECT COUNT(*) FROM `FileNodes`", c)) {
                try { photos = Convert.ToInt64(command.ExecuteScalar()); } catch (SqliteException) { return (0, null); } // no index yet
            }
            // The filter is the page's own SQL (as used for the filtered list); one statement only
            if (string.IsNullOrWhiteSpace(filterSql) || filterSql.Contains(";")) return (photos, null);
            string from = metaTable != null ? "`FileNodes` LEFT JOIN " + metaTable + " USING (id)" : "`FileNodes`";
            using (var command = new SqliteCommand("SELECT COUNT(*) FROM " + from + " WHERE " + filterSql.Replace("\\t", "\t").Replace("\\n", "\n"), c)) {
                try { return (photos, Convert.ToInt64(command.ExecuteScalar())); } catch (SqliteException) { return (photos, null); }
            }
        }

        /// <summary>Number of photos per year (date taken, else modified date), newest year first.</summary>
        public List<KeyValuePair<string, long>> yearCounts() {
            return YearCounts(this.dbConnector.connection, "mdb.Metadata");
        }

        /// <summary>Year counts from the database files, for the settings window opened without the screensaver running.</summary>
        public static List<KeyValuePair<string, long>> YearCountsFromFiles(string storePath, string metaPath) {
            if (!File.Exists(storePath)) return new List<KeyValuePair<string, long>>();
            using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = storePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString())) {
                c.Open();
                string metaTable = null;
                if (File.Exists(metaPath)) {
                    using (var attach = new SqliteCommand("ATTACH DATABASE @path AS mdb", c)) {
                        // Opened read-only like the main database
                        attach.Parameters.AddWithValue("@path", metaPath);
                        try { attach.ExecuteNonQuery(); metaTable = "mdb.Metadata"; } catch (SqliteException) { }
                    }
                }
                return YearCounts(c, metaTable);
            }
        }

        internal static List<KeyValuePair<string, long>> YearCounts(SqliteConnection c, string metaTable) {
            var result = new List<KeyValuePair<string, long>>();
            string sql;
            if (metaTable != null && HasColumn(c, metaTable, "taken")) {
                sql = MetadataDates.YearCountsSql(metaTable, HasIndex(c, metaTable, MetadataDates.TakenIndex));
            } else {
                // Metadata not read yet, or by an earlier version: modified date only
                sql = "SELECT substr(`modified`,1,4) AS y, COUNT(*) AS n FROM `FileNodes` GROUP BY y ORDER BY y DESC";
            }
            using (var command = new SqliteCommand(sql, c))
            using (var reader = command.ExecuteReader()) {
                while (reader.Read()) {
                    if (reader.IsDBNull(0)) continue;
                    string year = reader.GetString(0);
                    if (year.Length == 4) result.Add(new KeyValuePair<string, long>(year, reader.GetInt64(1)));
                }
            }
            return result;
        }

        static bool HasIndex(SqliteConnection c, string table, string index) {
            int dot = table.IndexOf('.');
            string schema = dot > 0 ? table.Substring(0, dot) + "." : "";
            try {
                using (var command = new SqliteCommand("SELECT COUNT(*) FROM " + schema + "sqlite_master WHERE type = 'index' AND name = @name", c)) {
                    command.Parameters.AddWithValue("@name", index);
                    return Convert.ToInt64(command.ExecuteScalar()) > 0;
                }
            } catch (SqliteException) {
                return false;
            }
        }

        static bool HasColumn(SqliteConnection c, string table, string column) {
            int dot = table.IndexOf('.');
            string schema = dot > 0 ? table.Substring(0, dot) + "." : "";
            string name = dot > 0 ? table.Substring(dot + 1) : table;
            try {
                using (var command = new SqliteCommand("PRAGMA " + schema + "table_info(" + name.Trim('`') + ")", c))
                using (var reader = command.ExecuteReader()) {
                    while (reader.Read()) if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
                }
            } catch (SqliteException) { }
            return false;
        }

        /// <summary>
        /// Fills in "date taken" for metadata read before the column existed, from the metadata text already stored
        /// (ExifTool isn't run again). Done in batches; returns the number of rows filled in.
        /// </summary>
        public int backfillDateTaken(Func<bool> cancelled) {
            if (this.readOnly) return 0;
            return BackfillDateTaken(this.metaDataDbConnector.connection, "`Metadata`", cancelled, () => this.toggleMetadataTransaction(), () => {
                this.filterOutOfDate += 5;
            });
        }

        internal static int BackfillDateTaken(SqliteConnection connection, string table, Func<bool> cancelled, Action commitBatch, Action batchDone) {
            int total = 0;
            const int batchSize = 1000;
            long lastId = long.MinValue;
            try {
                while (!cancelled()) {
                    var rows = new List<(long id, string taken)>();
                    using (var select = new SqliteCommand("SELECT id, `all` FROM " + table + " WHERE `taken` IS NULL AND id > @last ORDER BY id LIMIT " + batchSize, connection)) {
                        select.Parameters.AddWithValue("@last", lastId);
                        using (var reader = select.ExecuteReader()) {
                            while (reader.Read()) {
                                long id = reader.GetInt64(0);
                                rows.Add((id, MetadataDates.FromMetadata(reader.IsDBNull(1) ? null : reader.GetString(1))));
                                lastId = id;
                            }
                        }
                    }
                    if (rows.Count == 0) break;
                    commitBatch();
                    using (var update = new SqliteCommand("UPDATE " + table + " SET `taken` = @taken WHERE id = @id", connection)) {
                        var pTaken = update.Parameters.Add("@taken", SqliteType.Text);
                        var pId = update.Parameters.Add("@id", SqliteType.Integer);
                        foreach (var row in rows) {
                            pTaken.Value = row.taken;
                            pId.Value = row.id;
                            update.ExecuteNonQuery();
                        }
                    }
                    total += rows.Count;
                    batchDone();
                }
                commitBatch();
                if (!cancelled()) new SqliteCommand(MetadataDates.TakenIndexSql(""), connection).ExecuteNonQuery();
            } catch (SqliteException se) {
                Debug.WriteLine("backfillDateTaken " + se.Message);
            }
            return total;
        }

        /// <summary>
        /// Copies the date taken from the metadata into the photo list for sequential order (see
        /// <see cref="SortColumns.DateTaken"/>): for photos listed before the column existed, or with
        /// <paramref name="refresh"/> also for those still at their modified date (after the date taken was filled in
        /// for metadata read by an earlier version). Returns the number of photos updated.
        /// </summary>
        public int syncDateTaken(bool refresh) {
            if (this.readOnly) return 0;
            int n = SyncDateTaken(this.dbConnector.connection, "mdb.Metadata", refresh);
            if (n > 0) this.filterOutOfDate += Constants.reloadFilters;
            return n;
        }

        internal static int SyncDateTaken(SqliteConnection connection, string metadataTable, bool refresh) {
            string column = "`" + SortColumns.DateTaken + "`";
            string sql = "UPDATE `FileNodes` SET " + column + " = COALESCE((SELECT NULLIF(m.`taken`,'') FROM " + metadataTable + " m WHERE m.id = `FileNodes`.id), `modified`) " +
                         "WHERE " + column + " IS NULL" + (refresh ? " OR " + column + " = `modified`" : "");
            try {
                using (var command = new SqliteCommand(sql, connection)) return command.ExecuteNonQuery();
            } catch (SqliteException se) {
                Debug.WriteLine("syncDateTaken " + se.Message);
                return 0;
            }
        }

        public bool addMetadataToDB(long id, string metadata) {
            if (this.readOnly) return false;
            try {
                long width=0, height=0, area=0;
                MetadataTemplate mt = new MetadataTemplate(metadata);
                if (mt.metadata.ContainsKey("imagewidth")) width = Convert.ToInt32(mt.metadata["imagewidth"]);
                if (mt.metadata.ContainsKey("imageheight")) height = Convert.ToInt32(mt.metadata["imageheight"]);
                area = width * height;
                SqliteCommand command = new SqliteCommand("INSERT OR REPLACE INTO `Metadata` (`id`, `all`, `width`, `height`, `area`, `taken`) VALUES (@id, @metadata, @width, @height, @area, @taken);", this.metaDataDbConnector.connection);
                command.Parameters.AddWithValue("@id", id);
                command.Parameters.AddWithValue("@metadata", (object)metadata ?? DBNull.Value);
                command.Parameters.AddWithValue("@width", width);
                command.Parameters.AddWithValue("@height", height);
                command.Parameters.AddWithValue("@area", area);
                command.Parameters.AddWithValue("@taken", MetadataDates.FromMetadata(metadata));
                command.ExecuteNonQuery();
            
                command = new SqliteCommand("UPDATE `FileNodes` SET `metainfoindexed` = 1, `" + SortColumns.DateTaken + "` = COALESCE(NULLIF(@taken,''), `modified`) WHERE id = @id;", this.dbConnector.connection);
                command.Parameters.AddWithValue("@id", id);
                command.Parameters.AddWithValue("@taken", MetadataDates.FromMetadata(metadata));
                command.ExecuteNonQuery();
                this.filterOutOfDate+=5;
            } catch (SqliteException se) {
                if (se.SqliteErrorCode == DBConnector.DatabaseIsLocked) {
                    this.readOnly = true;
                    return false;
                }
            } catch (System.FormatException) {
                return true;
            }
            return true;
        }
    }
}
