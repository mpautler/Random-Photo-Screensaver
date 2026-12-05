// Characterization scenarios for settings persisted in SQLite (settings.sqlite).
// Compiled into both the net472 recorder (original RPS4.exe) and RPS.Tests (current code); see Scenarios.cs.
//
// Never touches the user's real settings database: Config.loadPersistantConfig() always opens the file in
// AppData/ProgramData, so these scenarios work on temp copies and call the pieces it is made of:
//   1. storage  - values written exactly like Config.savePersistantConfig (INSERT OR REPLACE + AddWithValue)
//   2. reading  - original: LINQ to SQL DataContext.GetTable<Setting>() (as in its loadPersistantConfig)
//                 current:  Config.readSettings(connection)
//   3. getters  - the real Config.getPersistantString / getPersistantBool / getOrder on the values read
#nullable disable
using System;
using System.Collections.Generic;
#if NETFRAMEWORK
using DbConnection = System.Data.SQLite.SQLiteConnection;
using DbCommand = System.Data.SQLite.SQLiteCommand;
#else
using DbConnection = Microsoft.Data.Sqlite.SqliteConnection;
using DbCommand = Microsoft.Data.Sqlite.SqliteCommand;
#endif
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

namespace RPS.Characterization {
    public static class SettingsScenarios {
        /// <summary>settings.sqlite written by the ORIGINAL app (created by the recorder, committed with the baseline).</summary>
        public static string FixtureFile;

        public const string FixtureFileName = "settings-original.sqlite";

        static readonly Assembly App = typeof(jsonFolder).Assembly;
        static Type T(string name) => App.GetType("RPS." + name, true);

        static object[][] Values() {
            Type order = T("Config+Order");
            return new[] {
                new object[] { "string-yes", "yes" },
                new object[] { "string-empty", "" },
                new object[] { "string-True", "True" },
                new object[] { "string-false", "false" },
                new object[] { "string-1", "1" },
                new object[] { "string-0", "0" },
                new object[] { "string-random", "random" },
                new object[] { "string-unicode", "caf\u00e9 \u2713" },
                new object[] { "string-json", "{\"title\":null,\"children\":[{\"key\":\"fade\"}]}" },
                new object[] { "string-multiline", "C:\\Pictures\r\nD:\\Videos" },
                new object[] { "bool-true", true },
                new object[] { "bool-false", false },
                new object[] { "int-0", 0 },
                new object[] { "int-1", 1 },
                new object[] { "int-5", 5 },
                new object[] { "long-big", 1234567890123L },
                new object[] { "double", 1.5 },
                new object[] { "enum-order-Random", Enum.ToObject(order, 1) },
                new object[] { "enum-order-Sequential", Enum.ToObject(order, 0) },
                new object[] { "null", null },
            };
        }

        /// <summary>Recorder only: writes the original-format settings file used by the "fromOriginalFile" scenarios.</summary>
        public static void WriteFixture(string path) {
            if (File.Exists(path)) File.Delete(path);
            object db = OpenDb(path, false);
            WriteValues(Connection(db));
            CloseDb(db);
        }

        public static void Register(Action<string, Func<string>> add) {
            string dir = Path.Combine(Path.GetTempPath(), "rps-characterization-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try {
                RegisterDbConnector(add, dir);

                // Written and read by the same version
                string own = Path.Combine(dir, "own.sqlite");
                object db = OpenDb(own, false);
                WriteValues(Connection(db));
                RegisterValueScenarios(add, "Settings", Connection(db));
                CloseDb(db);

                // Written by the original app, read by this version (what an upgrading user experiences)
                if (FixtureFile != null && File.Exists(FixtureFile)) {
                    string copy = Path.Combine(dir, "fixture-copy.sqlite");
                    File.Copy(FixtureFile, copy);
                    object fixtureDb = OpenDb(copy, false);
                    RegisterValueScenarios(add, "Settings.fromOriginalFile", Connection(fixtureDb));
                    CloseDb(fixtureDb);
                } else {
                    add("Settings.fromOriginalFile/fixture", () => "<missing " + FixtureFileName + ">");
                }
            } finally {
                DbConnection.ClearAllPools();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        static void RegisterValueScenarios(Action<string, Func<string>> add, string prefix, DbConnection connection) {
            foreach (object[] v in Values()) {
                string key = (string)v[0];
                add(prefix + ".storage/" + key, () => Scalar(connection,
                    "SELECT typeof(value) || ':' || ifnull(CAST(value AS TEXT), '<NULL>') FROM Setting WHERE key = '" + key + "'"));
            }

            Dictionary<string, object> read = null;
            string readError = null;
            try {
                read = ReadSettings(connection);
            } catch (Exception ex) {
                readError = "EXCEPTION " + Unwrap(ex).GetType().FullName;
            }
            add(prefix + ".read/count", () => readError ?? read.Count.ToString(CultureInfo.InvariantCulture));

            foreach (object[] v in Values()) {
                string key = (string)v[0];
                add(prefix + ".read/" + key, () => readError ?? (read.ContainsKey(key) ? Describe(read[key]) : "<missing>"));
                if (readError != null) continue;

                object config = NewConfig(read);
                add(prefix + ".getPersistantString/" + key, () => (string)Invoke(config, "getPersistantString", key));
                add(prefix + ".getPersistantBool/" + key, () => ((bool)Invoke(config, "getPersistantBool", key)).ToString());

                var orderSettings = new Dictionary<string, object> { { "order", read.ContainsKey(key) ? read[key] : null } };
                object orderConfig = NewConfig(orderSettings);
                add(prefix + ".getOrder/" + key, () => Convert.ToString(Invoke(orderConfig, "getOrder")));
            }
        }

        static void RegisterDbConnector(Action<string, Func<string>> add, string dir) {
            add("DBConnector.newFile/schema", () => {
                string path = Path.Combine(dir, "schema.sqlite");
                object db = OpenDb(path, false);
                string s = Columns(Connection(db));
                CloseDb(db);
                return s;
            });

            add("DBConnector.missingColumn/afterOpen", () => {
                string path = Path.Combine(dir, "missing-column.sqlite");
                using (var c = new DbConnection("Data Source=" + path)) {
                    c.Open();
                    using (var cmd = new DbCommand("CREATE TABLE `Setting` (`id` INTEGER PRIMARY KEY AUTOINCREMENT, `key` TEXT UNIQUE); INSERT INTO Setting (key) VALUES ('a');", c)) {
                        cmd.ExecuteNonQuery();
                    }
                }
                DbConnection.ClearAllPools();
                object db = OpenDb(path, false);
                string s = Columns(Connection(db)) + " rows=" + Scalar(Connection(db), "SELECT COUNT(*) FROM Setting");
                CloseDb(db);
                return s;
            });

            add("DBConnector.keepInMemory/saveAndReopen", () => {
                string path = Path.Combine(dir, "in-memory.sqlite");
                object mem = OpenDb(path, true);
                using (var cmd = new DbCommand("INSERT INTO Setting (key, value) VALUES ('k', 'v');", Connection(mem))) {
                    cmd.ExecuteNonQuery();
                }
                T("DBConnector").GetMethod("saveDBToFile").Invoke(mem, null);
                CloseDb(mem);
                object db = OpenDb(path, false);
                string s = Scalar(Connection(db), "SELECT group_concat(key || '=' || value) FROM Setting");
                CloseDb(db);
                return s;
            });
        }

        // ---- helpers ----

        static object OpenDb(string path, bool keepInMemory) {
            Type dbType = T("DBConnector");
            Type defType = T("DBTableDefinition");
            object definition = T("Constants").GetField("SettingsDefinition", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            ConstructorInfo ctor = dbType.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                new[] { typeof(string), defType, typeof(bool) }, null);
            try {
                return ctor.Invoke(new object[] { path, definition, keepInMemory });
            } catch (TargetInvocationException ex) {
                throw ex.InnerException;
            }
        }

        static DbConnection Connection(object db) => (DbConnection)T("DBConnector").GetField("connection").GetValue(db);

        static void CloseDb(object db) {
            T("DBConnector").GetMethod("Close").Invoke(db, null);
            DbConnection.ClearAllPools();
        }

        // Same statements as Config.savePersistantConfig in both versions
        static void WriteValues(DbConnection connection) {
            var transaction = connection.BeginTransaction(true);
            foreach (object[] v in Values()) {
                DbCommand insertSQL = new DbCommand("INSERT OR REPLACE INTO Setting (key, value) VALUES (@key, @value);", connection);
                insertSQL.Transaction = transaction;
                insertSQL.Parameters.AddWithValue("@key", v[0]);
                insertSQL.Parameters.AddWithValue("@value", v[1] ?? DBNull.Value); // the app binds null as DBNull (SqliteCompat.ToDb)
                insertSQL.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        static Dictionary<string, object> ReadSettings(DbConnection connection) {
#if NETFRAMEWORK
            // Original Config.loadPersistantConfig:
            //   DataContext context = new DataContext(this.dbConnector.connection);
            //   foreach (Setting item in context.GetTable<Setting>()) this.persistant.Add(item.Key, item.Value);
            Type setting = T("Setting");
            var context = new System.Data.Linq.DataContext(connection);
            var settings = new Dictionary<string, object>();
            foreach (object item in context.GetTable(setting)) {
                settings.Add((string)setting.GetProperty("Key").GetValue(item, null), setting.GetProperty("Value").GetValue(item, null));
            }
            return settings;
#else
            try {
                return (Dictionary<string, object>)T("Config").GetMethod("readSettings", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { connection });
            } catch (TargetInvocationException ex) {
                throw ex.InnerException;
            }
#endif
        }

        static object NewConfig(Dictionary<string, object> persistant) {
#pragma warning disable SYSLIB0050 // FormatterServices is obsolete on .NET 5+, but available on both targets
            object config = FormatterServices.GetUninitializedObject(T("Config"));
#pragma warning restore SYSLIB0050
            T("Config").GetField("persistant", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(config, persistant);
            return config;
        }

        static object Invoke(object target, string method, params object[] args) {
            MethodInfo m = target.GetType().GetMethod(method, args.Select(a => a.GetType()).ToArray());
            try {
                return m.Invoke(target, args);
            } catch (TargetInvocationException ex) {
                throw ex.InnerException;
            }
        }

        static string Scalar(DbConnection connection, string sql) {
            using (var cmd = new DbCommand(sql, connection)) {
                object r = cmd.ExecuteScalar();
                return r == null || r is DBNull ? "<NULL>" : Convert.ToString(r, CultureInfo.InvariantCulture);
            }
        }

        static string Columns(DbConnection connection) {
            var cols = new List<string>();
            using (var cmd = new DbCommand("PRAGMA table_info(`Setting`)", connection))
            using (var reader = cmd.ExecuteReader()) {
                while (reader.Read()) cols.Add(Convert.ToString(reader["name"]) + " " + Convert.ToString(reader["type"]) + (Convert.ToInt64(reader["pk"]) > 0 ? " pk" : ""));
            }
            return string.Join(", ", cols);
        }

        static string Describe(object v) => v == null ? "<null>" : v.GetType().FullName + ":" + Convert.ToString(v, CultureInfo.InvariantCulture);

        static Exception Unwrap(Exception ex) => ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
    }
}
