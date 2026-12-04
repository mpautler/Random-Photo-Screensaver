using System.Text.Json;
using RPS.Characterization;

namespace RPS.Tests.Characterization;

/// <summary>
/// Compares the current (.NET 10) behaviour with a baseline recorded from the original
/// .NET Framework 4.7.2 build (commit ed592b2). A failure means behaviour changed during the upgrade:
/// either fix the regression or, if the change is intended, document it and re-record / edit the baseline.
/// </summary>
public class CharacterizationTests
{
    private static readonly Lazy<Dictionary<string, string>> Baseline = new(() =>
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Characterization", "baseline.json");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
    });

    private static readonly Lazy<SortedDictionary<string, string>> Current = new(() =>
    {
        SettingsScenarios.FixtureFile = Path.Combine(AppContext.BaseDirectory, "Characterization", SettingsScenarios.FixtureFileName);
        return Scenarios.Run();
    });

    public static TheoryData<string> ScenarioNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in Baseline.Value.Keys.Union(Current.Value.Keys).OrderBy(k => k, StringComparer.Ordinal))
            data.Add(name);
        return data;
    }

    [Theory]
    [MemberData(nameof(ScenarioNames))]
    public void MatchesOriginalBehaviour(string scenario)
    {
        Assert.True(Baseline.Value.ContainsKey(scenario), $"Scenario '{scenario}' has no baseline; re-run tools/CharacterizationRecorder.");
        Assert.True(Current.Value.ContainsKey(scenario), $"Scenario '{scenario}' is in the baseline but no longer produced.");
        Assert.Equal(Baseline.Value[scenario], Current.Value[scenario]);
    }
}
