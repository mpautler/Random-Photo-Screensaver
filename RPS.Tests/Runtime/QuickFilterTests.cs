using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Data.Sqlite;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>Date taken, the year and month quick filters, and adding the column to an existing metadata database.</summary>
    public class QuickFilterTests {
        static readonly Assembly App = typeof(RPS.Screensaver).Assembly;

        [Theory]
        [InlineData("2015.07.04 12:34:56", "2015-07-04 12:34:56")]
        [InlineData("2015:07:04 12:34:56", "2015-07-04 12:34:56")]
        [InlineData("2015-07-04T08:09:10+02:00", "2015-07-04 08:09:10")]
        [InlineData("2015.7.4", "2015-07-04 00:00:00")]
        [InlineData("0000.00.00 00:00:00", null)]
        [InlineData("2015.02.30 10:00:00", null)]
        [InlineData("1600.01.01 10:00:00", null)]
        [InlineData("2015.13.01 10:00:00", null)]
        [InlineData("not a date", null)]
        [InlineData("", null)]
        public void Parses_metadata_dates(string value, string? expected) {
            Assert.Equal(expected, MetadataDates.ParseDate(value));
        }

        [Fact]
        public void Date_taken_prefers_the_original_date_and_skips_invalid_ones() {
            string meta = "FileName\ta.jpg\r\nCreateDate\t2016.01.02 03:04:05\r\nDateTimeOriginal\t0000.00.00 00:00:00\r\nImageWidth\t4000\r\n";
            Assert.Equal("2016-01-02 03:04:05", MetadataDates.FromMetadata(meta));
            meta = "MediaCreateDate\t2010.05.06 07:08:09\nDateTimeOriginal\t2011.06.07 08:09:10\nCreateDate\t2012.01.01 00:00:00\n";
            Assert.Equal("2011-06-07 08:09:10", MetadataDates.FromMetadata(meta));
            Assert.Equal("2010-05-06 07:08:09", MetadataDates.FromMetadata("TrackCreateDate\t2009.01.01 00:00:00\nMediaCreateDate\t2010.05.06 07:08:09"));
            Assert.Equal("", MetadataDates.FromMetadata("FileName\ta.jpg\nModifyDate\t2015.01.01 00:00:00"));
            Assert.Equal("", MetadataDates.FromMetadata(null));
        }

        [Fact]
        public void Year_and_month_sql_ignores_junk_and_sorts() {
            Assert.Equal("substr(COALESCE(NULLIF(`taken`,''), `modified`),1,4) IN ('2019','2020')", MetadataDates.YearsSql(new[] { "2020", " 2019", "x'; DROP", "2020", "" }, false));
            Assert.Equal("substr(COALESCE(NULLIF(`taken`,''), `modified`),6,2) NOT IN ('06','12')", MetadataDates.MonthsSql(new[] { "12", "6", "13", "0" }, true));
            Assert.Null(MetadataDates.YearsSql(new[] { "" }, false));
            Assert.Null(MetadataDates.MonthsSql(null, true));
        }

        [Theory]
        [InlineData("", false, "", false, "", "")]
        [InlineData("", false, "", false, "`size` > 5", "`size` > 5")]
        [InlineData("2019", false, "", false, "", "substr(COALESCE(NULLIF(`taken`,''), `modified`),1,4) IN ('2019')")]
        [InlineData("2019", true, "07", false, "`a` = 1 OR `b` = 2",
            "substr(COALESCE(NULLIF(`taken`,''), `modified`),1,4) NOT IN ('2019') AND substr(COALESCE(NULLIF(`taken`,''), `modified`),6,2) IN ('07') AND (`a` = 1 OR `b` = 2)")]
        public void Quick_filters_are_combined_with_the_custom_filter(string years, bool yearsHide, string months, bool monthsHide, string custom, string expected) {
            var method = typeof(Config).GetMethod("QuickFilterSql", BindingFlags.NonPublic | BindingFlags.Static)!;
            Assert.Equal(expected, method.Invoke(null, new object?[] { years, yearsHide, months, monthsHide, custom }));
        }

        /// <summary>Year and month filters select on date taken, else the modified date, through the slideshow's filter list.</summary>
        [Fact]
        public void Filter_list_selects_years_and_months_on_date_taken() {
            using var c = Library();
            var quick = typeof(Config).GetMethod("QuickFilterSql", BindingFlags.NonPublic | BindingFlags.Static)!;
            Assert.Equal(new long[] { 1, 3 }, FilterIds(c, (string)quick.Invoke(null, new object?[] { "2019", false, "", false, "" })!));
            Assert.Equal(new long[] { 2, 4 }, FilterIds(c, (string)quick.Invoke(null, new object?[] { "2019", true, "", false, "" })!));
            Assert.Equal(new long[] { 1, 4 }, FilterIds(c, (string)quick.Invoke(null, new object?[] { "", false, "06", false, "" })!));
            Assert.Equal(new long[] { 1 }, FilterIds(c, (string)quick.Invoke(null, new object?[] { "2019", false, "06", false, "" })!));
            Assert.Equal(new long[] { 1, 2, 3, 4 }, FilterIds(c, (string)quick.Invoke(null, new object?[] { "", false, "", false, "" })!));
            Assert.Equal(new long[] { 1, 2, 3, 4 }, FilterIds(c, "  "));

            var yearCounts = App.GetType("RPS.FileDatabase")!.GetMethod("YearCounts", BindingFlags.NonPublic | BindingFlags.Static)!;
            var counts = (List<KeyValuePair<string, long>>)yearCounts.Invoke(null, new object?[] { c, "mdb.Metadata" })!;
            Assert.Equal(new[] { "2021:1", "2020:1", "2019:2" }, counts.Select(p => p.Key + ":" + p.Value));
            // Same with the index the backfill creates (the count then reads it instead of the metadata rows)
            Exec(c, MetadataDates.TakenIndexSql("mdb."));
            counts = (List<KeyValuePair<string, long>>)yearCounts.Invoke(null, new object?[] { c, "mdb.Metadata" })!;
            Assert.Equal(new[] { "2021:1", "2020:1", "2019:2" }, counts.Select(p => p.Key + ":" + p.Value));
        }

        /// <summary>"On this day", for a fixed today: earlier years only, across New Year and with 29 February.</summary>
        [Theory]
        [InlineData("2026-06-15", 2, "2019-06-13 00:00:01|2025-06-17 23:59:59", "2019-06-12 23:59:59|2025-06-18 00:00:00|2026-06-15 10:00:00|2026-06-14 10:00:00")]
        [InlineData("2026-06-15", 0, "2019-06-15 12:00:00", "2019-06-14 12:00:00|2019-06-16 12:00:00")]
        [InlineData("2026-01-01", 2, "2024-12-30 10:00:00|2025-01-03 10:00:00|2020-01-01 10:00:00", "2025-12-30 10:00:00|2025-12-31 10:00:00|2024-12-29 10:00:00")]
        [InlineData("2026-12-31", 2, "2025-12-29 10:00:00|2025-01-02 10:00:00|2026-01-02 10:00:00", "2026-12-30 10:00:00|2026-01-03 10:00:00")]
        [InlineData("2026-02-28", 0, "2024-02-29 10:00:00|2024-02-28 10:00:00", "2024-03-01 10:00:00")]
        [InlineData("2024-02-29", 0, "2023-02-28 10:00:00|2020-02-29 10:00:00", "2023-03-01 10:00:00|2024-02-29 10:00:00")]
        public void On_this_day_is_around_today_in_earlier_years(string today, int days, string shown, string notShown) {
            string[] yes = shown.Split('|'), no = notShown.Split('|');
            using var c = Library();
            Exec(c, "DELETE FROM mdb.Metadata; DELETE FROM FileNodes");
            int id = 0;
            foreach (string taken in yes.Concat(no)) {
                Exec(c, "INSERT INTO FileNodes (id, path, modified) VALUES (" + ++id + ", 'p" + id + "', '2001-09-09 00:00:00')");
                Exec(c, "INSERT INTO mdb.Metadata (id, taken) VALUES (" + id + ", '" + taken + "')");
            }
            string sql = MetadataDates.WithOnThisDay("", days, "'" + today + "'");
            Assert.Equal(Enumerable.Range(1, yes.Length).Select(i => (long)i), FilterIds(c, sql));
        }

        [Fact]
        public void On_this_day_combines_with_other_filters_and_shows_those_when_there_are_none() {
            using var c = Library(); // taken 2019-06-15 (1), 2020-02-01 (2); by modified date 2019-11-05 (3), 2021-06-01 (4)
            Assert.Equal(new long[] { 1 }, FilterIds(c, MetadataDates.WithOnThisDay("", 2, "'2026-06-14'")));
            Assert.Equal(new long[] { 4 }, FilterIds(c, MetadataDates.WithOnThisDay("", 2, "'2026-05-31'")));
            Assert.Equal(new long[] { 1, 2, 3, 4 }, FilterIds(c, MetadataDates.WithOnThisDay("", 2, "'2026-08-20'")));
            // Photo 1 fits the day but not the other filter: that filter alone, not photo 1
            Assert.Equal(new long[] { 2, 3 }, FilterIds(c, MetadataDates.WithOnThisDay("`path` = 'b' OR `path` = 'c'", 2, "'2026-06-14'")));
            Assert.Equal(new long[] { 1 }, FilterIds(c, MetadataDates.WithOnThisDay("`path` = 'a' OR `path` = 'c'", 2, "'2026-06-14'")));
            // The saved filter: SQLite knows today, and the page's count works with it
            string today = DateTime.Today.AddYears(-1).ToString("yyyy-MM-dd");
            Exec(c, "UPDATE mdb.Metadata SET taken = '" + today + " 10:00:00' WHERE id = 2");
            Assert.Equal(new long[] { 2 }, FilterIds(c, MetadataDates.WithOnThisDay("", 0)));
        }

        [Fact]
        public void Year_counts_from_the_files_work_before_the_column_exists() {
            string dir = Directory.CreateTempSubdirectory("rps-years").FullName;
            try {
                string store = Path.Combine(dir, "store.sqlite"), meta = Path.Combine(dir, "meta.sqlite");
                using (var c = new SqliteConnection("Data Source=" + store + ";Pooling=False")) {
                    c.Open();
                    Exec(c, "CREATE TABLE FileNodes (id INTEGER PRIMARY KEY, path TEXT, modified DATETIME)");
                    Exec(c, "INSERT INTO FileNodes VALUES (1, 'a', '2018-01-01 00:00:00.0000000'), (2, 'b', '2018-05-01 00:00:00.0000000'), (3, 'c', '2017-01-01 00:00:00.0000000')");
                }
                using (var c = new SqliteConnection("Data Source=" + meta + ";Pooling=False")) {
                    c.Open();
                    Exec(c, "CREATE TABLE Metadata (id INTEGER PRIMARY KEY, `all` TEXT, width INTEGER, height INTEGER, area INTEGER)");
                }
                var method = App.GetType("RPS.FileDatabase")!.GetMethod("YearCountsFromFiles", BindingFlags.Public | BindingFlags.Static)!;
                var counts = (List<KeyValuePair<string, long>>)method.Invoke(null, new object?[] { store, meta })!;
                Assert.Equal(new[] { "2018:2", "2017:1" }, counts.Select(p => p.Key + ":" + p.Value));
                Assert.Empty((List<KeyValuePair<string, long>>)method.Invoke(null, new object?[] { Path.Combine(dir, "none.sqlite"), meta })!);
            } finally {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>Opening a metadata database of an earlier version adds the column and keeps the metadata already read.</summary>
        [Fact]
        public void New_column_is_added_without_losing_metadata() {
            string dir = Directory.CreateTempSubdirectory("rps-meta").FullName;
            string file = Path.Combine(dir, "meta.sqlite");
            try {
                using (var c = new SqliteConnection("Data Source=" + file + ";Pooling=False")) {
                    c.Open();
                    Exec(c, "CREATE TABLE Metadata (id INTEGER PRIMARY KEY, `all` TEXT, width INTEGER, height INTEGER, area INTEGER)");
                    Exec(c, "INSERT INTO Metadata VALUES (1, 'DateTimeOriginal\t2014.03.04 05:06:07', 10, 20, 200), (2, 'FileName\tb.jpg', 1, 1, 1)");
                }
                var definition = App.GetType("RPS.Constants")!.GetField("MetadataDefinition", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
                var connectorType = App.GetType("RPS.DBConnector")!;
                var connector = Activator.CreateInstance(connectorType, BindingFlags.Public | BindingFlags.Instance, null, new object[] { file, definition, false }, null)!;
                var connection = (SqliteConnection)connectorType.GetField("connection")!.GetValue(connector)!;
                Assert.Equal(2L, new SqliteCommand("SELECT COUNT(*) FROM Metadata", connection).ExecuteScalar());
                Assert.Equal(DBNull.Value, new SqliteCommand("SELECT taken FROM Metadata WHERE id = 1", connection).ExecuteScalar());

                // Backfill from the stored metadata text
                var backfill = App.GetType("RPS.FileDatabase")!.GetMethod("BackfillDateTaken", BindingFlags.NonPublic | BindingFlags.Static)!;
                int filled = (int)backfill.Invoke(null, new object?[] { connection, "`Metadata`", (Func<bool>)(() => false), (Action)(() => { }), (Action)(() => { }) })!;
                Assert.Equal(2, filled);
                Assert.Equal("2014-03-04 05:06:07", new SqliteCommand("SELECT taken FROM Metadata WHERE id = 1", connection).ExecuteScalar());
                Assert.Equal("", new SqliteCommand("SELECT taken FROM Metadata WHERE id = 2", connection).ExecuteScalar());
                Assert.Equal(1L, new SqliteCommand("SELECT COUNT(*) FROM sqlite_master WHERE name = '" + MetadataDates.TakenIndex + "'", connection).ExecuteScalar());
                Assert.Equal(0, (int)backfill.Invoke(null, new object?[] { connection, "`Metadata`", (Func<bool>)(() => false), (Action)(() => { }), (Action)(() => { }) })!);
                connection.Close();
            } finally {
                SqliteConnection.ClearAllPools();
                Directory.Delete(dir, true);
            }
        }

        static SqliteConnection Library() {
            var c = new SqliteConnection("Data Source=:memory:");
            c.Open();
            Exec(c, "CREATE TABLE FileNodes (id INTEGER PRIMARY KEY AUTOINCREMENT, path TEXT UNIQUE, parentpath TEXT, filename TEXT, created DATETIME, modified DATETIME, size INTEGER, metainfoindexed INTEGER DEFAULT 0)");
            Exec(c, "ATTACH DATABASE ':memory:' AS mdb");
            Exec(c, "CREATE TABLE mdb.Metadata (id INTEGER PRIMARY KEY, `all` TEXT, width INTEGER, height INTEGER, area INTEGER, taken TEXT)");
            // 1: taken June 2019; 2: taken 2020 but modified 2019; 3: no date taken, modified 2019; 4: metadata not read, modified June 2021
            Exec(c, "INSERT INTO FileNodes (path, modified) VALUES ('a', '2023-01-01 00:00:00.0000000'), ('b', '2019-03-01 00:00:00.0000000'), ('c', '2019-11-05 00:00:00.0000000'), ('d', '2021-06-01 00:00:00.0000000')");
            Exec(c, "INSERT INTO mdb.Metadata (id, `all`, taken) VALUES (1, '', '2019-06-15 10:00:00'), (2, '', '2020-02-01 00:00:00'), (3, '', '')");
            return c;
        }

        static long[] FilterIds(SqliteConnection c, string filterSql) {
            var sql = (string)App.GetType("RPS.FileDatabase")!.GetMethod("FilterTableSQL", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object?[] { filterSql })!;
            Exec(c, "DROP TABLE IF EXISTS temp.Filter");
            Exec(c, sql);
            var ids = new List<long>();
            using (var r = new SqliteCommand("SELECT id FROM Filter ORDER BY id", c).ExecuteReader()) while (r.Read()) ids.Add(r.GetInt64(0));
            return ids.ToArray();
        }

        static void Exec(SqliteConnection c, string sql) {
            using var cmd = new SqliteCommand(sql, c);
            cmd.ExecuteNonQuery();
        }
    }
}
