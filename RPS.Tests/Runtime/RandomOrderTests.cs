using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Data.Sqlite;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>Random order: avoiding recent photos, every photo once per round, and history navigation.</summary>
    public class RandomOrderTests {
        [Fact]
        public void RecentlyShown_avoids_the_last_showings_within_the_window() {
            var recent = new RecentlyShown(100);
            recent.AddRange(new long[] { 1, 2, 3, 4, 5 });
            Assert.True(recent.ShownWithin(5, 1));
            Assert.False(recent.ShownWithin(4, 1));
            Assert.True(recent.ShownWithin(1, 5));
            Assert.False(recent.ShownWithin(1, 4));
            Assert.False(recent.ShownWithin(99, 5));
            Assert.False(recent.ShownWithin(5, 0));
        }

        [Fact]
        public void RecentlyShown_window_is_at_most_half_the_photos() {
            var recent = new RecentlyShown(1000);
            recent.AddRange(Enumerable.Range(1, 300).Select(i => (long)i));
            Assert.Equal(300, recent.WindowFor(130000));
            Assert.Equal(50, recent.WindowFor(100));
            Assert.Equal(0, recent.WindowFor(1));
        }

        [Fact]
        public void RecentlyShown_forgets_beyond_capacity_but_keeps_a_photo_shown_again() {
            var recent = new RecentlyShown(3);
            recent.AddRange(new long[] { 1, 2, 1, 3, 4 });
            // Showings kept: 1 (second time), 3, 4; photo 2 is forgotten
            Assert.Equal(3, recent.Count);
            Assert.False(recent.ShownWithin(2, 10));
            Assert.True(recent.ShownWithin(1, 10));
        }

        [Fact]
        public void ShuffleDeck_deals_every_photo_once_and_skips_shown_ones() {
            var deck = new ShuffleDeck();
            var shown = new HashSet<long> { 2, 4 };
            Assert.True(deck.Deal(new long[] { 1, 2, 3, 4, 5 }, shown, new Random(1)));
            var dealt = new List<long>();
            while (deck.Next() is long id) dealt.Add(id);
            Assert.Equal(new long[] { 1, 3, 5 }, dealt.OrderBy(i => i));
            Assert.Null(deck.Next());
        }

        [Fact]
        public void ShuffleDeck_reports_a_complete_round() {
            var deck = new ShuffleDeck();
            Assert.False(deck.Deal(new long[] { 1, 2 }, new HashSet<long> { 1, 2 }, new Random(1)));
            Assert.Equal(0, deck.Remaining);
        }

        [Fact]
        public void ShuffleDeck_new_round_deals_recent_photos_last() {
            var deck = new ShuffleDeck();
            var recent = new HashSet<long> { 7, 8, 9 };
            deck.NewRound(Enumerable.Range(1, 10).Select(i => (long)i), recent.Contains, new Random(3));
            var dealt = new List<long>();
            while (deck.Next() is long id) dealt.Add(id);
            Assert.Equal(10, dealt.Distinct().Count());
            Assert.All(dealt.Take(7), id => Assert.DoesNotContain(id, recent));
            Assert.All(dealt.Skip(7), id => Assert.Contains(id, recent));
        }

        [Fact]
        public void ShuffleDeck_order_differs_between_rounds() {
            var ids = Enumerable.Range(1, 50).Select(i => (long)i).ToList();
            var deck = new ShuffleDeck();
            var random = new Random(5);
            deck.Deal(ids, new HashSet<long>(), random);
            var first = new List<long>(); while (deck.Next() is long a) first.Add(a);
            deck.Deal(ids, new HashSet<long>(), random);
            var second = new List<long>(); while (deck.Next() is long b) second.Add(b);
            Assert.NotEqual(first, second);
            Assert.NotEqual(ids, first);
        }

        [Fact]
        public void SkipMissing_back_goes_to_the_previous_showable_entry_and_keeps_the_others() {
            var history = new List<long> { 10, 20, 30, 40, 50 };
            var gone = new HashSet<long> { 30, 40 };
            int pointer = 3; // on 50, Previous asks for 40
            Assert.True(SlideHistory.SkipMissing(history, ref pointer, -1, id => !gone.Contains(id)));
            Assert.Equal(1, pointer);
            Assert.Equal(new List<long> { 10, 20, 30, 40, 50 }, history);
            // Filter off again: the skipped photos can be gone back to
            pointer = 3;
            Assert.True(SlideHistory.SkipMissing(history, ref pointer, -1, id => true));
            Assert.Equal(3, pointer);
        }

        [Fact]
        public void SkipMissing_forward_goes_to_the_next_showable_entry_or_reports_none() {
            var history = new List<long> { 10, 20, 30, 40 };
            int pointer = 1;
            Assert.True(SlideHistory.SkipMissing(history, ref pointer, 1, id => id != 20 && id != 30));
            Assert.Equal(3, pointer);

            pointer = 1;
            Assert.False(SlideHistory.SkipMissing(history, ref pointer, 1, id => id == 10));
            Assert.Equal(4, pointer);
            Assert.Equal(4, history.Count);
        }

        [Fact]
        public void SkipMissing_back_with_nothing_before_goes_to_the_oldest_showable_entry() {
            var history = new List<long> { 10, 20, 30 };
            int pointer = 0;
            Assert.True(SlideHistory.SkipMissing(history, ref pointer, -1, id => id != 10));
            Assert.Equal(1, pointer);
            pointer = 1;
            Assert.False(SlideHistory.SkipMissing(history, ref pointer, -1, id => false));
            Assert.False(SlideHistory.SkipMissing(new List<long>(), ref pointer, -1, id => true));
        }
        [Fact]
        public void LastEntries_keeps_the_newest_entries_whatever_the_position() {
            var history = Enumerable.Range(1, 10).Select(i => (long)i).ToList();
            Assert.Equal(new long[] { 8, 9, 10 }, SlideHistory.LastEntries(history, 3));
            Assert.Equal(history, SlideHistory.LastEntries(history, 100));
            Assert.Empty(SlideHistory.LastEntries(history, 0));
        }

        [Theory]
        [InlineData("10", "1000")]
        [InlineData(" 10 ", "1000")]
        [InlineData("25", "25")]
        [InlineData("0", "0")]
        public void Remember_last_old_default_is_raised(string saved, string expected) {
            var settings = new Dictionary<string, object> { { "rememberLast", saved } };
            SlideHistory.UpgradeHistorySettings(settings);
            Assert.Equal(expected, settings["rememberLast"]);
        }

        [Theory]
        [InlineData("10000", 2, 20000)]
        [InlineData("0", 1, 1000000)]
        [InlineData("900000", 3, 1000000)]
        [InlineData(null, 1, 10000)]
        [InlineData("junk", 2, 20000)]
        public void Recent_capacity_follows_the_history_size_of_every_monitor(string? maxHistory, int monitors, int expected) {
            var method = typeof(RPS.Screensaver).GetMethod("RecentCapacity", BindingFlags.NonPublic | BindingFlags.Static)!;
            Assert.Equal(expected, method.Invoke(null, new object?[] { maxHistory, monitors }));
        }

        /// <summary>The filtered list keeps what the slideshow needs, without the metadata text, and filters on any column.</summary>
        [Fact]
        public void Filter_table_leaves_out_metadata_text_but_can_filter_on_it() {
            using var c = new SqliteConnection("Data Source=:memory:");
            c.Open();
            Exec(c, "CREATE TABLE FileNodes (id INTEGER PRIMARY KEY AUTOINCREMENT, path TEXT UNIQUE, parentpath TEXT, filename TEXT, created DATETIME, modified DATETIME, size INTEGER, metainfoindexed INTEGER DEFAULT 0)");
            Exec(c, "ATTACH DATABASE ':memory:' AS mdb");
            Exec(c, "CREATE TABLE mdb.Metadata (id INTEGER PRIMARY KEY, `all` TEXT, width INTEGER, height INTEGER, area INTEGER)");
            Exec(c, "INSERT INTO FileNodes (path, filename, size) VALUES ('C:\\a.jpg', 'a.jpg', 1), ('C:\\b.jpg', 'b.jpg', 2), ('C:\\c.jpg', 'c.jpg', 3)");
            Exec(c, "INSERT INTO mdb.Metadata VALUES (1, 'Camera: Canon', 4000, 3000, 12000000), (2, 'Camera: Nikon', 800, 600, 480000)");

            var sql = (string)typeof(RPS.Screensaver).Assembly.GetType("RPS.FileDatabase")!
                .GetMethod("FilterTableSQL", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object?[] { "`all` LIKE '%Canon%' OR width < 1000" })!;
            Exec(c, sql);

            var columns = new List<string>();
            using (var r = new SqliteCommand("PRAGMA temp.table_info(Filter)", c).ExecuteReader()) while (r.Read()) columns.Add(r.GetString(1));
            Assert.Equal(new[] { "id", "path", "parentpath", "filename", "created", "modified", "size", "metainfoindexed", "width", "height", "area" }, columns);
            var ids = new List<long>();
            using (var r = new SqliteCommand("SELECT id FROM Filter ORDER BY id", c).ExecuteReader()) while (r.Read()) ids.Add(r.GetInt64(0));
            Assert.Equal(new long[] { 1, 2 }, ids);

            // No filter: every photo, including those without metadata yet
            Exec(c, "DROP TABLE Filter");
            sql = (string)typeof(RPS.Screensaver).Assembly.GetType("RPS.FileDatabase")!
                .GetMethod("FilterTableSQL", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object?[] { null })!;
            Exec(c, sql);
            Assert.Equal(3L, new SqliteCommand("SELECT COUNT(*) FROM Filter", c).ExecuteScalar());
        }

        static void Exec(SqliteConnection c, string sql) {
            using var cmd = new SqliteCommand(sql, c);
            cmd.ExecuteNonQuery();
        }
    }
}
