using System.Text.Json.Nodes;

namespace RPS.Tests.Immich;

/// <summary>The choices on the Photos tab and the search they become.</summary>
public class ImmichFilterTests
{
    static readonly DateTime Today = new(2026, 3, 1);
    static readonly TimeZoneInfo Plus2 = TimeZoneInfo.CreateCustomTimeZone("t+2", TimeSpan.FromHours(2), "t+2", "t+2");
    const string A = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", B = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb", R = "cccccccc-cccc-4ccc-8ccc-cccccccccccc";

    static JsonObject Build(ImmichFilter f, params int[] years) => f.Build(R, years, Today, Plus2);

    [Fact]
    public void NothingChosen_ShowsTheTimeline_WithoutPhotosToRetire()
    {
        Assert.Equal("{\"visibility\":{\"eq\":\"timeline\"},\"isOffline\":{\"eq\":false},\"trashedAt\":{\"eq\":null},\"tagIds\":{\"none\":[\"" + R + "\"]}}", Build(new ImmichFilter()).ToJsonString());
        Assert.False(ImmichFilter.Base(null).ContainsKey("tagIds"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"people\":null,\"type\":null}")]
    public void AnUnreadableSetting_IsNoFilter(string? json) =>
        Assert.Equal(Build(new ImmichFilter()).ToJsonString(), Build(ImmichFilter.Parse(json)).ToJsonString());

    [Fact]
    public void SeveralFolders_AreAlternatives_CombinedWithDates_AndTakenLiterally()
    {
        var f = Build(new ImmichFilter { Folders = new[] { "/a_b/", " ", "50%\\x", "/A_B/" }, DateMode = "years", Years = new[] { 2019, 2021 } });
        Assert.False(f.ContainsKey("originalPath"));
        Assert.Equal(new[] { @"/a\_b/", @"50\%/x", @"/a\_b/", @"50\%/x" }, f["or"]!.AsArray().Select(b => (string?)b!["originalPath"]!["like"]));
        Assert.Equal(2, f["or"]!.AsArray().Select(b => b!["takenAt"]!.ToJsonString()).Distinct().Count());
    }

    [Fact]
    public void FoldersToLeaveOut_MatchAnyLine_InAnyCase()
    {
        var f = ImmichFilter.Parse("{\"notFolders\":[\"/phones/tom/\",\"\",\"Phones\\\\Sue\",null]}");
        Assert.True(f.LeavesOut("/library/Phones/Tom/2020/a.jpg"));
        Assert.True(f.LeavesOut("/library/Phones/Sue/a.jpg"));
        Assert.False(f.LeavesOut("/library/Phones/Anna/Tom.jpg"));
        Assert.False(new ImmichFilter().LeavesOut("/library/a.jpg"));
    }

    [Fact]
    public void Choices_AreCombined()
    {
        var f = Build(ImmichFilter.Parse("{\"type\":\"VIDEO\",\"favorite\":true,\"rating\":\"4\",\"people\":[\"" + A + "\",\"" + B + "\",\"x' OR 1\"],\"peopleAll\":true,\"notTags\":[\"" + A + "\"],\"folder\":\" 2024\\\\x \",\"cameras\":[\"X100\"],\"names\":{\"ignored\":\"1\"}}"));
        Assert.Equal("VIDEO", (string?)f["type"]!["eq"]);
        Assert.True((bool)f["isFavorite"]!["eq"]!);
        Assert.Equal(4, (int)f["rating"]!["gte"]!);
        Assert.Equal(2, f["personIds"]!["all"]!.AsArray().Count);
        Assert.Equal(new[] { A, R }, f["tagIds"]!["none"]!.AsArray().Select(n => (string?)n));
        Assert.Equal("2024/x", (string?)f["originalPath"]!["like"]);
        Assert.Equal("X100", (string?)f["model"]!["in"]![0]);
    }

    [Fact]
    public void ARange_IncludesItsLastDay_InLocalTime()
    {
        var f = Build(new ImmichFilter { DateMode = "range", From = "2024-07-01", To = "2024-07-31" });
        Assert.Equal("2024-06-30T22:00:00.000Z", (string?)f["takenAt"]!["gte"]);
        Assert.Equal("2024-07-31T22:00:00.000Z", (string?)f["takenAt"]!["lt"]);
        Assert.False(f.ContainsKey("or"));
    }

    [Fact]
    public void AnImpossibleRange_ShowsNothing_InsteadOfEverything()
    {
        var f = Build(new ImmichFilter { DateMode = "range", From = "2024-07-31", To = "2024-07-01" });
        Assert.StartsWith("0001", (string?)f["takenAt"]!["lt"]);
        f = Build(new ImmichFilter { DateMode = "years", Months = new[] { 7 } }); // no photos, so no years
        Assert.StartsWith("0001", (string?)f["takenAt"]!["lt"]);
    }

    [Fact]
    public void Years_AreJoined_AndMonthsAppliedToEach()
    {
        var whole = new ImmichFilter { DateMode = "years", Years = new[] { 2021, 2020, 2023 } }.DateRanges(Array.Empty<int>(), Today)!;
        Assert.Equal(new (DateTime?, DateTime?)[] { (new(2020, 1, 1), new(2022, 1, 1)), (new(2023, 1, 1), new(2024, 1, 1)) }, whole);
        var summers = new ImmichFilter { DateMode = "years", Months = new[] { 7, 8, 13 } };
        Assert.True(summers.NeedsYears);
        Assert.Equal(new (DateTime?, DateTime?)[] { (new(2020, 7, 1), new(2020, 9, 1)), (new(2021, 7, 1), new(2021, 9, 1)) }, summers.DateRanges(new[] { 2021, 2020 }, Today)!);
    }

    [Fact]
    public void AroundToday_CrossesNewYear_AndHandles29February()
    {
        var f = new ImmichFilter { DateMode = "day", DayWindow = 3 };
        var newYear = f.DateRanges(new[] { 2020 }, new DateTime(2026, 1, 1))!;
        Assert.Contains((new DateTime(2019, 12, 29), new DateTime(2020, 1, 5)), newYear);
        Assert.Contains((new DateTime(2020, 12, 29), new DateTime(2021, 1, 5)), newYear);
        // Only earlier years: not last week, nor this year's date
        Assert.DoesNotContain(f.DateRanges(new[] { 2025, 2026 }, new DateTime(2026, 1, 1))!, r => r.to > new DateTime(2025, 6, 1));
        Assert.Equal(new (DateTime?, DateTime?)[] { (new(2024, 5, 30), new(2024, 6, 4)), (new(2025, 5, 30), new(2025, 6, 4)) },
            new ImmichFilter { DateMode = "day" }.DateRanges(new[] { 2025, 2026 }, new DateTime(2026, 6, 1))!);
        var leap = new ImmichFilter { DateMode = "day", DayWindow = 0 }.DateRanges(new[] { 2023 }, new DateTime(2024, 2, 29))!;
        Assert.Contains((new DateTime(2023, 2, 28), new DateTime(2023, 3, 1)), leap);
        Assert.NotEqual(f.Fingerprint(Today), f.Fingerprint(Today.AddDays(1)));
        Assert.Equal(new ImmichFilter().Fingerprint(Today), new ImmichFilter().Fingerprint(Today.AddDays(1)));
    }

    [Fact]
    public void PlacesAndDates_ShareTheOneOrListImmichAllows()
    {
        var f = Build(new ImmichFilter { Countries = new[] { "Italy" }, Cities = new[] { "Paris", "Lyon" }, DateMode = "years", Years = new[] { 2020, 2022 } });
        var or = f["or"]!.AsArray();
        Assert.Equal(4, or.Count);
        Assert.All(or, b => Assert.True(b!.AsObject().ContainsKey("takenAt")));
        Assert.Equal(2, or.Count(b => b!.AsObject().ContainsKey("country")));
        Assert.False(f.ContainsKey("country"));
        Assert.Equal("Italy", (string?)Build(new ImmichFilter { Countries = new[] { "Italy" } })["country"]!["in"]![0]);
    }
}
