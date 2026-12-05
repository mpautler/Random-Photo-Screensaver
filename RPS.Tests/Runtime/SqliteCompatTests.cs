using System;
using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>
    /// store.sqlite and meta.sqlite written by System.Data.SQLite must read the same through Microsoft.Data.Sqlite,
    /// and rows written now must keep the old format so older versions and the file index still match.
    /// </summary>
    public class SqliteCompatTests : IDisposable {
        readonly SqliteConnection connection;

        public SqliteCompatTests() {
            connection = new SqliteConnection(SqliteCompat.ConnectionString(":memory:"));
            connection.Open();
            Exec("CREATE TABLE `FileNodes` (`id` INTEGER PRIMARY KEY AUTOINCREMENT, `path` TEXT UNIQUE, `created` DATETIME, `size` INTEGER, `ratio` REAL, `flag` BOOL);");
        }

        public void Dispose() => connection.Dispose();

        void Exec(string sql) {
            using (var cmd = new SqliteCommand(sql, connection)) cmd.ExecuteNonQuery();
        }

        DataTable Query(string sql) => SqliteCompat.Load(new SqliteCommand(sql, connection).ExecuteReader());

        [Fact]
        public void Reads_rows_written_by_System_Data_SQLite_with_declared_types() {
            // Exactly as the original app stored them
            Exec("INSERT INTO FileNodes (path, created, size, ratio, flag) VALUES ('C:\\a.jpg', '2021-12-24 21:48:48.9481223', 123456, 1.5, 1);");

            DataRow row = Query("SELECT * FROM FileNodes").Rows[0];

            Assert.Equal(typeof(long), row.Table.Columns["id"]!.DataType);
            Assert.Equal(new DateTime(2021, 12, 24, 21, 48, 48, DateTimeKind.Unspecified).AddTicks(9481223), (DateTime)row["created"]);
            Assert.Equal(123456L, (long)row["size"]);
            Assert.Equal(1.5, (double)row["ratio"]);
            Assert.True((bool)row["flag"]);
            Assert.Equal("C:\\a.jpg", (string)row["path"]);
        }

        [Fact]
        public void Writes_dates_in_the_original_format_and_reads_them_back_unchanged() {
            DateTime written = new DateTime(2026, 3, 7, 12, 56, 18).AddTicks(5172520); // trailing zero kept
            using (var cmd = new SqliteCommand("INSERT INTO FileNodes (path, created) VALUES ('x', @created);", connection)) {
                cmd.Parameters.AddWithValue("@created", SqliteCompat.ToDb(written));
                cmd.ExecuteNonQuery();
            }

            Assert.Equal("2026-03-07 12:56:18.5172520", Query("SELECT CAST(created AS TEXT) AS c FROM FileNodes").Rows[0]["c"]);
            Assert.Equal(written, (DateTime)Query("SELECT created FROM FileNodes").Rows[0]["created"]);
        }

        [Fact]
        public void Undeclared_columns_take_the_type_of_their_values() {
            Exec("INSERT INTO FileNodes (path, size) VALUES ('a', 1), ('b', 2);");

            DataTable dt = Query("SELECT COUNT(id) AS n, MAX(path) AS p FROM FileNodes");

            Assert.Equal(2L, (long)dt.Rows[0]["n"]);
            Assert.Equal("b", (string)dt.Rows[0]["p"]);
        }

        [Fact]
        public void Pragma_results_can_be_filtered_like_before() {
            DataTable dt = Query("PRAGMA TABLE_INFO(`FileNodes`)");

            Assert.Single(dt.Select("`name` = 'created'"));
            Assert.Empty(dt.Select("`name` = 'missing'"));
        }

        [Fact]
        public void Null_and_unparseable_values_become_DBNull() {
            Exec("INSERT INTO FileNodes (path, created) VALUES ('a', NULL), ('b', 'not a date');");

            DataTable dt = Query("SELECT created FROM FileNodes ORDER BY path");

            Assert.True(dt.Rows[0].IsNull("created"));
            Assert.True(dt.Rows[1].IsNull("created"));
            Assert.Equal(DBNull.Value, SqliteCompat.ToDb(null));
        }

        [Fact]
        public void Connections_are_not_pooled_so_files_are_released_on_close() {
            Assert.Contains("Pooling=False", SqliteCompat.ConnectionString("C:\\x\\store.sqlite"), StringComparison.OrdinalIgnoreCase);
        }
    }
}
