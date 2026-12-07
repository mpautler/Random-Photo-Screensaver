using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using System.Globalization;
using System.IO;
using System.Data;
using System.Diagnostics;
using System.Windows.Forms;

/**
 * Run time memory based SQLite DB connection that is automatically stored in file db.
 **/

namespace RPS {
    /// <summary>
    /// Keeps Microsoft.Data.Sqlite behaving like System.Data.SQLite did for this app, so databases
    /// written by earlier versions read the same and new rows are stored in the same format.
    /// </summary>
    public static class SqliteCompat {
        /// <summary>Format System.Data.SQLite used for DateTime values (ISO8601, local time, no zone).</summary>
        public const string DateFormat = "yyyy-MM-dd HH:mm:ss.fffffff";

        public static string ConnectionString(string dataSource) {
            // Pooling would keep the file open after Close(); the app copies and deletes these files.
            return new SqliteConnectionStringBuilder { DataSource = dataSource, Pooling = false }.ToString();
        }

        /// <summary>Converts a parameter value to the form System.Data.SQLite stored.</summary>
        public static object ToDb(object value) {
            if (value is DateTime dt) return dt.ToString(DateFormat, CultureInfo.InvariantCulture);
            return value ?? DBNull.Value;
        }

        /// <summary>
        /// DataTable.Load replacement. Microsoft.Data.Sqlite reports values by storage class, while
        /// System.Data.SQLite typed columns by their declared type; this keeps the old column types
        /// (DATETIME as DateTime, INTEGER as long) and disposes the reader.
        /// </summary>
        public static DataTable Load(SqliteDataReader reader) {
            DataTable dt = new DataTable();
            using (reader) {
                int n = reader.FieldCount;
                string[] declared = new string[n];
                for (int i = 0; i < n; i++) {
                    try { declared[i] = reader.GetDataTypeName(i); } catch (Exception) { declared[i] = null; }
                }
                List<object[]> rows = new List<object[]>();
                while (reader.Read()) {
                    object[] values = new object[n];
                    reader.GetValues(values);
                    rows.Add(values);
                }
                for (int i = 0; i < n; i++) {
                    Type type = DeclaredType(declared[i]);
                    if (type == null) {
                        // No usable declared type (expressions, PRAGMA, NUMERIC): use the values' own type when consistent.
                        foreach (object[] row in rows) {
                            if (row[i] == null || row[i] is DBNull) continue;
                            if (type == null) type = row[i].GetType();
                            else if (type != row[i].GetType()) { type = typeof(object); break; }
                        }
                        if (type == null) type = typeof(object);
                    }
                    string name = reader.GetName(i);
                    string unique = name;
                    for (int k = 1; dt.Columns.Contains(unique); k++) unique = name + k;
                    dt.Columns.Add(unique, type);
                }
                dt.BeginLoadData();
                foreach (object[] row in rows) {
                    object[] converted = new object[n];
                    for (int i = 0; i < n; i++) converted[i] = Convert(row[i], dt.Columns[i].DataType);
                    dt.Rows.Add(converted);
                }
                dt.EndLoadData();
            }
            return dt;
        }

        private static Type DeclaredType(string declared) {
            if (string.IsNullOrEmpty(declared)) return null;
            string t = declared.ToUpperInvariant();
            if (t.Contains("INT")) return typeof(long);
            if (t.Contains("DATE") || t.Contains("TIME")) return typeof(DateTime);
            if (t.Contains("REAL") || t.Contains("FLOA") || t.Contains("DOUB")) return typeof(double);
            if (t.Contains("BOOL")) return typeof(bool);
            if (t.Contains("BLOB")) return typeof(byte[]);
            if (t.Contains("CHAR") || t.Contains("CLOB") || t.Contains("TEXT")) return typeof(string);
            return null;
        }

        private static object Convert(object value, Type type) {
            if (value == null || value is DBNull || type == typeof(object) || type.IsInstanceOfType(value)) return value ?? DBNull.Value;
            try {
                if (type == typeof(DateTime)) {
                    if (value is string s) return DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.None);
                    if (value is double julian) return DateTime.FromOADate(julian - 2415018.5);
                    if (value is long ticks) return new DateTime(ticks);
                }
                if (type == typeof(bool) && value is string b) {
                    if (bool.TryParse(b, out bool parsed)) return parsed;
                    return System.Convert.ToInt64(b, CultureInfo.InvariantCulture) != 0;
                }
                if (type == typeof(string) && value is byte[] bytes) return Encoding.UTF8.GetString(bytes);
                return System.Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
            } catch (Exception) {
                return DBNull.Value;
            }
        }
    }

    public class SortOrder {
        public enum Direction { ASC, DESC };
        public Direction direction;

        public SortOrder(Direction direction) {
            this.direction = direction;
        }

        public SortOrder(String direction) {
            if (direction.ToUpper() == "DESC") this.direction = Direction.DESC;
            else this.direction = Direction.ASC;
        }

        public bool isASC() {
            return (this.direction == Direction.ASC);
        }

        public bool isDESC() {
            return (this.direction == Direction.DESC);
        }

        public void setASC() {
            this.direction = Direction.ASC;
        }

        public void setDESC() {
            this.direction = Direction.DESC;
        }

        public SortOrder toggle() {
            if (this.direction == Direction.ASC) return new SortOrder(Direction.DESC);
            else return new SortOrder(Direction.ASC);
        }

        public override string ToString() {
            if (this.direction == Direction.DESC) return "DESC";
            else return "ASC";
        }
    }

    class DBConnector {
        public const int DatabaseIsLocked = 5;

        private string filename;
        private DBTableDefinition tableDefinition;
        public SqliteConnection connection;
        private bool keepInMemory;


        public DBConnector(string filename, DBTableDefinition tableDefinition) : this(filename, tableDefinition, true) { }

        public DBConnector(string filename, DBTableDefinition tableDefinition, bool keepInMemory) {
            this.filename = filename;
            this.tableDefinition = tableDefinition;
            this.keepInMemory = keepInMemory;
            if (this.keepInMemory) {
                this.connection = new SqliteConnection(SqliteCompat.ConnectionString(":memory:"));
                this.connection.Open();
                this.loadDBFromFile();
            } else {
                this.connection = this.openCreateFileDB(filename);
                //this.connection.Open();
            }
        }
        
        public static string ToReadableString(SqliteCommand command) {
            StringBuilder builder = new StringBuilder();
            string sql = command.CommandText;
            builder.AppendLine("");
            if (command.Parameters.Count > 0)
                builder.AppendLine("With the following parameters.");

            foreach (SqliteParameter param in command.Parameters) {
                sql = sql.Replace(param.ParameterName, param.Value.ToString());
                builder.AppendFormat(
                    "     Paramater {0}: {1}",
                    param.ParameterName,
                    (param.Value == null ?
                    "NULL" : param.Value.ToString())).AppendLine();
            }
            builder.Insert(0, "Sql command: " + sql);
            return builder.ToString();
        }

        protected SqliteConnection openCreateFileDB() {
            return this.openCreateFileDB(null);
        }

        protected SqliteConnection openCreateFileDB(string filename) {
            SqliteConnection filePersists;
            if (filename == null) filename = this.filename;
            if (!File.Exists(filename)) {
                if (!Directory.Exists(Path.GetDirectoryName(filename))) {
                    Directory.CreateDirectory(Path.GetDirectoryName(filename));
                }
                // Opening a missing file creates it (Mode=ReadWriteCreate is the default)
                filePersists = new SqliteConnection(SqliteCompat.ConnectionString(filename));
                filePersists.Open();
                SqliteCommand sqlCommand = new SqliteCommand(this.tableDefinition.CreateTableSQL(), filePersists);
                sqlCommand.ExecuteNonQuery();
            } else {
                filePersists = new SqliteConnection(SqliteCompat.ConnectionString(filename));
                filePersists.Open();

                // Check all DB columns exists
                SqliteCommand sqlCommand;
                SqliteDataReader sqlReader = null;
                try {
                    sqlCommand = new SqliteCommand("PRAGMA TABLE_INFO(`" + this.tableDefinition.tablename + "`)", filePersists);
                    sqlReader = sqlCommand.ExecuteReader();
                } catch (SqliteException se) {
                    // SQLITE_ERROR (1) or SQLITE_NOTADB (26): not a usable database, start a new one
                    if (se.SqliteErrorCode == 1 || se.SqliteErrorCode == 26) {
                        filePersists.Close();
                        File.Delete(filename);
                        return this.openCreateFileDB(filename);
                    }
                    throw;
                }
                DataTable dt = SqliteCompat.Load(sqlReader);
                sqlReader.Close();
                // A column added in a newer version is added to the existing table, keeping its rows (the metadata of
                // a large library takes hours to read again). The table is only recreated if it doesn't exist or a
                // column can't be added (for example a key column).
                bool createTable = dt.Rows.Count == 0;
                if (!createTable) {
                    foreach (string missing in MissingColumns(this.tableDefinition, dt)) {
                        try {
                            new SqliteCommand(this.tableDefinition.AddColumnSQL(missing), filePersists).ExecuteNonQuery();
                        } catch (SqliteException se) {
                            if (se.SqliteErrorCode == DatabaseIsLocked) {
                                ShowLocked(filename);
                                throw;
                            }
                            createTable = true;
                            break;
                        }
                    }
                }
                if (createTable) {
                    sqlCommand = new SqliteCommand(this.tableDefinition.CreateTableSQL(), filePersists);
                    try {
                        sqlCommand.ExecuteNonQuery();
                    } catch (SqliteException se) {
                        if (se.SqliteErrorCode == DatabaseIsLocked) ShowLocked(filename);
                        throw; // Re-throw without losing stack trace
                    }
                }
            }
            CreateIndexes(this.tableDefinition, filePersists);
            return filePersists;
        }

        /// <summary>
        /// Creates the indexes of the columns marked as indexed. They were listed in a script that was never run (and
        /// gave three indexes the same name), so only the unique path index existed and every step of a sequential
        /// order read the whole photo list. Creating an index takes about a second for 130,000 photos, once.
        /// </summary>
        internal static void CreateIndexes(DBTableDefinition definition, SqliteConnection connection) {
            foreach (string sql in IndexSQL(definition)) {
                try {
                    using (var command = new SqliteCommand(sql, connection)) command.ExecuteNonQuery();
                } catch (SqliteException se) {
                    // Locked by another RPS: it creates them
                    Debug.WriteLine("CreateIndexes " + se.Message);
                }
            }
        }

        internal static List<string> IndexSQL(DBTableDefinition definition) {
            var list = definition.columns.Where(c => c.Value.index && !c.Value.unique)
                .Select(c => "CREATE INDEX IF NOT EXISTS `" + definition.tablename + "_" + c.Key + "` ON `" + definition.tablename + "` (`" + c.Key + "`)")
                .ToList();
            if (definition.tablename == "FileNodes") list.AddRange(Constants.FileNodesCompositeIndexes);
            return list;
        }

        static void ShowLocked(string filename) {
            Cursor.Show();
            MessageBox.Show("The database file '" + filename + "' is locked" + Environment.NewLine + "Unlock database and try again.", "Database file locked", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Application.Exit();
        }

        /// <summary>Columns of the definition that are not in the existing table (rows of PRAGMA TABLE_INFO).</summary>
        internal static List<string> MissingColumns(DBTableDefinition definition, DataTable tableInfo) {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DataRow row in tableInfo.Rows) existing.Add(Convert.ToString(row["name"]));
            return definition.columns.Keys.Where(c => !existing.Contains(c)).ToList();
        }

        protected void loadDBFromFile() {
            if (this.keepInMemory) {
                SqliteConnection filePersists = this.openCreateFileDB();
                filePersists.BackupDatabase(this.connection, "main", "main");
                filePersists.Close();
            }
        }

        public void saveDBToFile() {
            if (this.keepInMemory) {
                SqliteConnection filePersists = this.openCreateFileDB();
                this.connection.BackupDatabase(filePersists, "main", "main");
                filePersists.Close();
            }
        }

        public SqliteDataReader ExecuteReader(string query) {
            SqliteCommand sqlCommand = new SqliteCommand(query, this.connection);
            SqliteDataReader sqlReader = sqlCommand.ExecuteReader();
            return sqlReader;
        }

        public SqliteCommand ExecuteNonQuery(string query) {
            SqliteCommand sqlCommand = new SqliteCommand(query, this.connection);
            sqlCommand.ExecuteNonQuery();
            return sqlCommand;
        }

        public void Close() {
            this.connection.Close();
        }

        public static DataRow executeReaderFirstDataRow(SqliteCommand command) {
            try {
                System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
                sw.Start();
                DataTable dt = SqliteCompat.Load(command.ExecuteReader());
                sw.Stop();
                //Debug.WriteLine(DBConnector.ToReadableString(command) + " in " + sw.ElapsedMilliseconds + "ms");
                if (dt.Rows.Count >= 1) {
                    return dt.Rows[0];
                } 
            } catch (Exception e) {
                //this.screensaver.showInfoOnMonitors("executeReaderFirstDataRow " + e.Message);
                Debug.WriteLine("Error: " + e.Message);
            }
            return null;
        }
    }
}
