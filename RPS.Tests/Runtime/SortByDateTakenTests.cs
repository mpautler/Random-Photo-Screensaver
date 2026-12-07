using System.Reflection;
using Microsoft.Data.Sqlite;
using RPS;

namespace RPS.Tests.Runtime;

/// <summary>
/// Sequential order "Date taken" and "Folder, then date taken", the photo list's dateTaken column, and the photo
/// list's indexes (never created before).
/// </summary>
public class SortByDateTakenTests
{
    static readonly Assembly App = typeof(RPS.Screensaver).Assembly;

    static object FileNodesDefinition() =>
        App.GetType("RPS.Constants")!.GetField("FileNodesDefinition", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    static List<string> IndexSql() =>
        (List<string>)App.GetType("RPS.DBConnector")!.GetMethod("IndexSQL", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new[] { FileNodesDefinition() })!;

    static int SyncDateTaken(SqliteConnection c, bool refresh) =>
        (int)App.GetType("RPS.FileDatabase")!.GetMethod("SyncDateTaken", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { c, "mdb.Metadata", refresh })!;

    static void Exec(SqliteConnection c, string sql)
    {
        using var command = new SqliteCommand(sql, c);
        command.ExecuteNonQuery();
    }

    /// <summary>The photo list as RPS creates it, with its indexes, and an attached metadata table.</summary>
    static SqliteConnection NewDatabase()
    {
        var c = new SqliteConnection("Data Source=:memory:");
        c.Open();
        var definition = FileNodesDefinition();
        Exec(c, (string)definition.GetType().GetMethod("CreateTableSQL")!.Invoke(definition, null)!);
        foreach (string sql in IndexSql()) Exec(c, sql);
        Exec(c, "ATTACH DATABASE ':memory:' AS mdb");
        Exec(c, "CREATE TABLE mdb.Metadata (id INTEGER PRIMARY KEY, `all` TEXT, taken TEXT)");
        return c;
    }

    static void AddPhoto(SqliteConnection c, long id, string folder, string modified, string? taken)
    {
        Exec(c, $"INSERT INTO FileNodes (id, path, parentpath, filename, modified, dateTaken) VALUES ({id}, '{folder}p{id}.jpg', '{folder}', 'p{id}.jpg', '{modified}', COALESCE({(taken == null ? "NULL" : "'" + taken + "'")}, '{modified}'))");
    }

    /// <summary>Every photo in order, stepping from the first the way sequential order does (FileDatabase.getImageById).</summary>
    static List<long> Walk(SqliteConnection c, string sortBy, string direction)
    {
        var order = new SortOrder(direction);
        string[] columns = SortColumns.For(sortBy);
        var ids = new List<long>();
        long? id = (long?)new SqliteCommand("SELECT id FROM FileNodes ORDER BY " + SortColumns.OrderBy(columns, order) + " LIMIT 1", c).ExecuteScalar();
        while (id != null)
        {
            ids.Add(id.Value);
            var next = new SqliteCommand("SELECT id FROM FileNodes WHERE " + SortColumns.After("FileNodes", columns, order.isDESC() ? "<" : ">") +
                                         " ORDER BY " + SortColumns.OrderBy(columns, order) + " LIMIT 1", c);
            next.Parameters.AddWithValue("@id", id.Value);
            id = (long?)next.ExecuteScalar();
            Assert.True(ids.Count <= 100, "order doesn't end");
        }
        return ids;
    }

    static SqliteConnection Library()
    {
        var c = NewDatabase();
        // Copied to the PC in 2024 (modified), taken over the years; 5 has no date taken; 2 and 6 were taken at the same time
        AddPhoto(c, 1, @"C:\pics\b\", "2024-03-01 10:00:00.0000000", "2017-11-25 11:08:07");
        AddPhoto(c, 2, @"C:\pics\a\", "2024-03-01 10:00:01.0000000", "2019-06-01 09:00:00");
        AddPhoto(c, 3, @"C:\pics\a\", "2024-03-01 10:00:02.0000000", "2012-01-01 08:00:00");
        AddPhoto(c, 4, @"C:\pics\b\", "2024-03-01 10:00:03.0000000", "2017-11-24 15:00:00");
        AddPhoto(c, 5, @"C:\pics\a\", "2015-05-05 05:05:05.0000000", null);
        AddPhoto(c, 6, @"C:\pics\b\", "2024-03-01 10:00:04.0000000", "2019-06-01 09:00:00");
        return c;
    }

    [Fact]
    public void DateTaken_PlaysInTheOrderTheyWereTaken()
    {
        using var c = Library();
        Assert.Equal(new long[] { 3, 5, 4, 1, 2, 6 }, Walk(c, "taken", "asc"));
        Assert.Equal(new long[] { 6, 2, 1, 4, 5, 3 }, Walk(c, "taken", "desc"));
        // File date order, for comparison: the copy order
        Assert.Equal(new long[] { 5, 1, 2, 3, 4, 6 }, Walk(c, "modified", "asc"));
    }

    [Fact]
    public void FolderThenDateTaken_PlaysEachFolderInOrder()
    {
        using var c = Library();
        Assert.Equal(new long[] { 3, 5, 2, 4, 1, 6 }, Walk(c, "folderTaken", "asc"));
        Assert.Equal(new long[] { 6, 1, 4, 2, 5, 3 }, Walk(c, "folderTaken", "desc"));
    }

    [Theory]
    [InlineData("path", new[] { "path" })]
    [InlineData("created", new[] { "created" })]
    [InlineData("modified", new[] { "modified" })]
    [InlineData("size", new[] { "size" })]
    [InlineData("taken", new[] { "dateTaken" })]
    [InlineData("folderTaken", new[] { "parentpath", "dateTaken" })]
    [InlineData("path; DROP TABLE FileNodes", new[] { "path" })]
    [InlineData(null, new[] { "path" })]
    public void SortByValues_MapToColumns(string? sortBy, string[] expected)
    {
        Assert.Equal(expected, SortColumns.For(sortBy));
    }

    [Fact]
    public void UnknownSortBy_UsesTheFallback()
    {
        Assert.Equal(new[] { "created" }, SortColumns.For(null, "created"));
        Assert.Equal(new[] { "created" }, SortColumns.For("junk", "created"));
    }

    [Fact]
    public void SyncDateTaken_FillsInPhotosListedBefore_ThenRefreshesOnceDatesAreRead()
    {
        using var c = NewDatabase();
        Exec(c, "INSERT INTO FileNodes (id, path, modified) VALUES (1, 'a', '2024-01-01 00:00:00.0000000'), (2, 'b', '2024-01-02 00:00:00.0000000'), (3, 'c', '2024-01-03 00:00:00.0000000')");
        // 1 has a date taken; 2 has none (''); 3's metadata isn't read yet
        Exec(c, "INSERT INTO mdb.Metadata (id, taken) VALUES (1, '2010-01-01 00:00:00'), (2, '')");
        Assert.Equal(3, SyncDateTaken(c, false));
        Assert.Equal(0, SyncDateTaken(c, false));
        Assert.Equal("2010-01-01 00:00:00", new SqliteCommand("SELECT dateTaken FROM FileNodes WHERE id = 1", c).ExecuteScalar());
        Assert.Equal("2024-01-02 00:00:00.0000000", new SqliteCommand("SELECT dateTaken FROM FileNodes WHERE id = 2", c).ExecuteScalar());
        Assert.Equal("2024-01-03 00:00:00.0000000", new SqliteCommand("SELECT dateTaken FROM FileNodes WHERE id = 3", c).ExecuteScalar());

        // An earlier version's metadata gets its date taken filled in: refresh picks it up
        Exec(c, "INSERT INTO mdb.Metadata (id, taken) VALUES (3, '2011-05-05 05:05:05')");
        SyncDateTaken(c, true);
        Assert.Equal("2011-05-05 05:05:05", new SqliteCommand("SELECT dateTaken FROM FileNodes WHERE id = 3", c).ExecuteScalar());
        Assert.Equal("2010-01-01 00:00:00", new SqliteCommand("SELECT dateTaken FROM FileNodes WHERE id = 1", c).ExecuteScalar());
    }

    [Fact]
    public void PhotoList_HasAnIndexForEachSortOrder()
    {
        var sql = IndexSql();
        foreach (string column in new[] { "parentpath", "filename", "created", "modified", "size", "dateTaken" })
            Assert.Contains(sql, s => s.Contains("`FileNodes_" + column + "`"));
        Assert.Contains(sql, s => s.Contains("(`parentpath`, `dateTaken`)"));
        Assert.Equal(sql.Count, sql.Distinct().Count());

        using var c = Library();
        foreach (var (sortBy, index) in new[] { ("taken", "FileNodes_dateTaken"), ("created", "FileNodes_created"), ("folderTaken", "FileNodes_parentpath_dateTaken") })
        {
            string[] columns = SortColumns.For(sortBy);
            var plan = new SqliteCommand("EXPLAIN QUERY PLAN SELECT * FROM FileNodes WHERE " + SortColumns.After("FileNodes", columns, ">") +
                                         " ORDER BY " + SortColumns.OrderBy(columns, new SortOrder("asc")) + " LIMIT 1", c);
            plan.Parameters.AddWithValue("@id", 1);
            using var reader = plan.ExecuteReader();
            var lines = new List<string>();
            while (reader.Read()) lines.Add(reader.GetString(3));
            Assert.Contains(lines, l => l.Contains(index));
        }
    }

    [Fact]
    public void SettingsPage_OffersBothChoices_DefaultIsFolderThenDateTaken()
    {
        string html = File.ReadAllText(FindConfigHtml());
        Assert.Contains("name=\"sortBy\" value=\"taken\"", html);
        Assert.Contains("name=\"sortBy\" value=\"folderTaken\"", html);
        // One default only (two were marked; the browser kept the last)
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "name=\"sortBy\" value=\"\\w+\" ?checked"));
        Assert.Matches("name=\"sortBy\" value=\"folderTaken\" checked", html);
    }

    [Fact]
    public void SettingsDefault_IsFolderThenDateTaken_Ascending()
    {
        var defaults = PageDefaults.FromHtml(File.ReadAllText(FindConfigHtml()));
        Assert.Contains(defaults, d => (string)d[0] == "sortBy" && (string)d[1] == "folderTaken");
        Assert.Contains(defaults, d => (string)d[0] == "sortDirection" && (string)d[1] == "asc");
    }

    private static string FindConfigHtml()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "RPS 5", "data", "config.html");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("RPS 5/data/config.html not found above " + AppContext.BaseDirectory);
    }
}
