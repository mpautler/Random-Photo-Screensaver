using Newtonsoft.Json;

namespace RPS.Tests.EndToEnd;

/// <summary>
/// Settings round trips through the real program: edit on the settings page, save (button or closing the window),
/// read back from settings.sqlite, open the window again and compare what it shows.
/// Each test starts RPS5.exe /c (about 10 s) on its own throwaway data folder (see <see cref="TestDataFolder"/>).
/// Filters lost their lines this way (issue #12): saved correctly, not read back on the next start, then the empty
/// list was saved over them on close.
/// </summary>
[Trait("Category", "EndToEnd")]
[Collection("EndToEnd")] // one program at a time: each opens a window and a WebView2
public class SettingsRoundTripTests
{
    /// <summary>
    /// Every settings control on the page, keyed as settings are (ApplySettingsToPageScript in Config.cs): checkboxes
    /// by id (true/false), radio groups by name (the checked value), other inputs, selects and textareas by id.
    /// The filter editor's lines (saved in the filters setting), the search box and the "Add a network folder" box
    /// (it adds to the folders setting) are not settings.
    /// </summary>
    const string SnapshotScript = @"(function() {
    var r = {};
    function skip(e) { return (e.closest && e.closest('#filterLines')) || e.id === 'search' || e.id === 'networkFolderPath' || e.classList.contains('noSetting'); }
    document.querySelectorAll('input').forEach(function(e) {
        if (skip(e)) return;
        var type = (e.getAttribute('type') || '').toLowerCase();
        if (type === 'radio') { if (e.name && e.checked) r[e.name] = e.value; else if (e.name && !(e.name in r)) r[e.name] = null; }
        else if (type === 'checkbox') { if (e.id) r[e.id] = e.checked; }
        else if (e.id) r[e.id] = e.value;
    });
    document.querySelectorAll('textarea, select').forEach(function(e) { if (!skip(e) && e.id) r[e.id] = e.value; });
    return JSON.stringify(r);
})()";

    /// <summary>
    /// Changes every control a user can change to another valid value, the way the page sees it (change and keyup
    /// events). Not changed, with the reason:
    ///   folders, checkUpdates   - keep the test folder and keep the program offline (TestDataFolder seeds them)
    ///   useFilter               - applying a filter is covered by the filter tests
    ///   hidden, read-only, disabled controls, quick filter month/year boxes - not edited directly (saved through
    ///                             their hidden inputs, covered by QuickFilterTests)
    /// Returns the keys changed.
    /// </summary>
    const string ChangeEverythingScript = @"(function() {
    var keep = { folders: 1, checkUpdates: 1, useFilter: 1, search: 1, networkFolderPath: 1 };
    var changed = [];
    function editable(e) {
        if (e.closest && e.closest('#filterLines')) return false;
        if (e.disabled || e.readOnly || $(e).is('.quickMonth, .yearOption, .noSetting')) return false;
        return (e.getAttribute('type') || '').toLowerCase() !== 'hidden';
    }
    function fire(e) { $(e).trigger('change'); $(e).trigger('keyup'); }
    var radiosDone = {};
    document.querySelectorAll('input, select, textarea').forEach(function(e) {
        if (!editable(e)) return;
        var type = (e.getAttribute('type') || '').toLowerCase();
        var key = type === 'radio' ? e.name : e.id;
        if (!key || keep[key]) return;
        if (type === 'radio') {
            if (radiosDone[key]) return;
            radiosDone[key] = 1;
            var group = Array.prototype.filter.call(document.getElementsByName(key), function(x) { return editable(x); });
            var other = group.filter(function(x) { return !x.checked; })[0];
            if (!other) return;
            other.checked = true; fire(other);
        } else if (type === 'checkbox') {
            e.checked = !e.checked; fire(e);
        } else if (e.tagName === 'SELECT') {
            var option = Array.prototype.filter.call(e.options, function(o) { return o.value !== e.value && !o.disabled; })[0];
            if (!option) return;
            e.value = option.value; fire(e);
        } else if (type === 'number') {
            var v = parseFloat(e.value); if (isNaN(v)) v = 0;
            var max = e.max !== '' ? parseFloat(e.max) : NaN;
            e.value = String(!isNaN(max) && v + 1 > max ? v - 1 : v + 1); fire(e);
        } else if (/^#[0-9a-f]{6}$/i.test(e.value)) {
            e.value = e.value.toLowerCase() === '#123456' ? '#654321' : '#123456'; fire(e);
        } else {
            e.value = e.value === '' ? 'rt' : e.value + ' rt'; fire(e);
        }
        changed.push(key);
    });
    return JSON.stringify(changed);
})()";

    static Dictionary<string, object?> Snapshot(ConfigWindow window) =>
        JsonConvert.DeserializeObject<Dictionary<string, object?>>(window.Eval<string>(SnapshotScript))!;

    /// <summary>Whether a stored setting shows as this page value (checkboxes are stored as 1/0 or true/false).</summary>
    static bool StoredAs(string? stored, object? page)
    {
        if (page is bool b) return stored != null && (b ? (stored == "1" || stored.Equals("true", StringComparison.OrdinalIgnoreCase))
                                                        : (stored == "0" || stored.Equals("false", StringComparison.OrdinalIgnoreCase)));
        return (stored ?? "") == (Convert.ToString(page) ?? "");
    }

    static void AssertSame(string what, IEnumerable<string> keys, Func<string, string?> expected, Func<string, string?> actual)
    {
        var differences = keys.Where(k => expected(k) != actual(k)).Select(k => k + ": expected [" + expected(k) + "] got [" + actual(k) + "]").ToList();
        Assert.True(differences.Count == 0, what + " (" + differences.Count + "):\n" + string.Join("\n", differences));
    }

    static string? Show(Dictionary<string, object?> page, string key) => page.TryGetValue(key, out var v) ? Convert.ToString(v) : "<not on page>";

    /// <summary>
    /// Every control changed, saved with the button: stored as shown; still stored after closing; shown again the
    /// same way after reopening.
    /// </summary>
    [Fact]
    public void EveryControl_SavedWithTheButton_IsStoredAndShownAgain()
    {
        using var data = new TestDataFolder();
        Dictionary<string, object?> edited;
        List<string> changed;
        using (var window = ConfigWindow.Open(data))
        {
            changed = JsonConvert.DeserializeObject<List<string>>(window.Eval<string>(ChangeEverythingScript))!;
            Assert.True(changed.Count > 70, "controls changed: " + changed.Count); // 79 at the time of writing
            edited = Snapshot(window);
            Assert.Equal("Settings saved", window.ClickSave());

            var saved = data.ReadSettings();
            var notStored = changed.Where(k => !saved.ContainsKey(k) || !StoredAs(saved[k], edited[k]))
                .Select(k => k + ": page [" + Show(edited, k) + "] stored [" + (saved.TryGetValue(k, out var s) ? s : "<missing>") + "]").ToList();
            Assert.True(notStored.Count == 0, "Not stored as shown after Save (" + notStored.Count + "):\n" + string.Join("\n", notStored));

            window.CloseWithEscape();
            var afterClose = data.ReadSettings();
            AssertSame("Changed by closing the window", changed, k => saved.GetValueOrDefault(k), k => afterClose.GetValueOrDefault(k));
        }

        using (var window = ConfigWindow.Open(data))
        {
            var reopened = Snapshot(window);
            AssertSame("Shown differently after reopening", edited.Keys, k => Show(edited, k), k => Show(reopened, k));
        }
    }

    /// <summary>Closing the window saves too (no Save click): the next start shows the edits.</summary>
    [Fact]
    public void EveryControl_SavedByClosingTheWindow_IsShownAgain()
    {
        using var data = new TestDataFolder();
        Dictionary<string, object?> edited;
        using (var window = ConfigWindow.Open(data))
        {
            window.Eval<string>(ChangeEverythingScript);
            edited = Snapshot(window);
            window.CloseWithEscape();
        }
        var saved = data.ReadSettings();
        var notStored = edited.Where(p => saved.ContainsKey(p.Key) && !StoredAs(saved[p.Key], p.Value))
            .Select(p => p.Key + ": page [" + p.Value + "] stored [" + saved[p.Key] + "]").ToList();
        Assert.True(notStored.Count == 0, "Not stored as shown after closing (" + notStored.Count + "):\n" + string.Join("\n", notStored));

        using (var window = ConfigWindow.Open(data))
        {
            var reopened = Snapshot(window);
            AssertSame("Shown differently after reopening", edited.Keys, k => Show(edited, k), k => Show(reopened, k));
        }
    }

    /// <summary>
    /// A first start (nothing saved yet) stores the page's defaults when closed, and the next start shows the same
    /// page: no setting is lost or changed by opening and closing the window without editing.
    /// </summary>
    [Fact]
    public void OpeningAndClosing_WithoutEditing_ChangesNothing()
    {
        using var data = new TestDataFolder();
        Dictionary<string, object?> first;
        Dictionary<string, string?> storedFirst;
        using (var window = ConfigWindow.Open(data))
        {
            first = Snapshot(window);
            window.CloseWithEscape();
            storedFirst = data.ReadSettings();
        }
        using (var window = ConfigWindow.Open(data))
        {
            var second = Snapshot(window);
            AssertSame("Shown differently on the second start", first.Keys, k => Show(first, k), k => Show(second, k));
            window.CloseWithEscape();
        }
        var storedSecond = data.ReadSettings();
        // The slideshow's own state (history, start photo) may change between runs; everything else stays
        var keys = storedFirst.Keys.Where(k => !k.StartsWith("history") && k != "sequentialStartImageId");
        AssertSame("Changed by opening and closing again", keys, k => storedFirst.GetValueOrDefault(k), k => storedSecond.GetValueOrDefault(k));
    }

    const string FilterState = @"JSON.stringify(filters.filters.filter(function(f) { return f.name !== '~currentFilter~'; })
        .map(function(f) { return f.name + ': ' + f.filterLines.map(function(l) { return [l.clude, l.column, l.match, l.value, l.connect].join(' '); }).join(' / '); })
        .concat(['current: ' + filters.filters[filters.findKey('~currentFilter~')].filterLines.map(function(l) { return [l.clude, l.column, l.match, l.value, l.connect].join(' '); }).join(' / ')]))";

    /// <summary>Adds a filter line to the editor: column, match, value.</summary>
    static string AddLine(string column, string match, string value, bool or = false) => $@"(function() {{
        $('#tabs [data-tab=tabFolders]').click();
        $('#add_filter_dimension').click();
        var n = filters.editorCount;
        $('#column_' + n).val('{column}').change();
        $('#match_text_' + n + ', #match_numeral_' + n).val('{match}');
        $('#value_' + n).val('{value}').change();
        if ({(or ? "true" : "false")}) $('#connect_or_' + n).prop('checked', true);
        return n;
    }})()";

    /// <summary>Issue #12: named filters keep their lines (text and number columns, and/or) across starts.</summary>
    [Fact]
    public void Filters_KeepTheirLines_AcrossStarts()
    {
        using var data = new TestDataFolder();
        string created;
        using (var window = ConfigWindow.Open(data))
        {
            window.Eval<int>(AddLine("path", "contains", "holiday", or: true));
            window.Eval<int>(AddLine("size", "greater", "100000"));
            window.Eval<string>("$('#filterName').val('Holiday').change(); $('#saveFilter').click(); 'saved'");
            Assert.Equal("Settings saved", window.ClickSave());
            // (saving copies the editor's lines into the current filter)
            created = window.Eval<string>(FilterState);
            Assert.Contains("Holiday: include path contains holiday or / include size greater 100000 and", created);
            Assert.Contains("current: include path contains holiday or / include size greater 100000 and", created);
            // Closing from another tab: the editor's lists are hidden there
            window.Eval<string>("$('#tabs [data-tab=tabSlideshow]').click(); 'ok'");
            window.CloseWithEscape();
        }
        Assert.Contains("\"value\":\"holiday\"", data.ReadSettings()["filters"]);

        for (int start = 2; start <= 3; start++)
        {
            using var window = ConfigWindow.Open(data);
            Assert.Equal(created, window.Eval<string>(FilterState));
            Assert.Equal("Holiday", window.Eval<string>("$('#filterName').val()"));
            Assert.Equal("holiday", window.Eval<string>("$('#value_1').val()"));
            window.CloseWithEscape();
        }
    }

    /// <summary>A filter removed and the window closed stays removed.</summary>
    [Fact]
    public void Filters_Removed_StayRemoved()
    {
        using var data = new TestDataFolder();
        using (var window = ConfigWindow.Open(data))
        {
            window.Eval<int>(AddLine("filename", "begin", "IMG"));
            window.Eval<string>("$('#filterName').val('One').change(); $('#saveFilter').click(); $('#filterName').val('Two').change(); $('#saveFilter').click(); 'saved'");
            window.CloseWithEscape();
        }
        using (var window = ConfigWindow.Open(data))
        {
            Assert.Contains("One: ", window.Eval<string>(FilterState));
            window.Eval<string>("filters.remove('One'); 'removed'");
            window.CloseWithEscape();
        }
        using (var window = ConfigWindow.Open(data))
        {
            string state = window.Eval<string>(FilterState);
            Assert.DoesNotContain("One: ", state);
            Assert.Contains("Two: include filename begin IMG and", state);
        }
    }

    /// <summary>Transitions switched off in the tree stay off after reopening (the effects setting).</summary>
    [Fact]
    public void Transitions_Selection_IsKept()
    {
        using var data = new TestDataFolder();
        const string Selected = "JSON.stringify($.ui.fancytree.getTree('#transitionsFancyTree').getSelectedNodes().map(function(n) { return n.key; }).sort())";
        string before;
        using (var window = ConfigWindow.Open(data))
        {
            Assert.True(window.Eval<bool>("!!$.ui.fancytree.getTree('#transitionsFancyTree')"), "transitions tree not found");
            before = window.Eval<string>(Selected);
            // Switch off the first selected leaf
            string off = window.Eval<string>("(function() { var n = $.ui.fancytree.getTree('#transitionsFancyTree').getSelectedNodes().filter(function(n) { return !n.hasChildren(); })[0]; n.setSelected(false); return n.key; })()");
            Assert.False(string.IsNullOrEmpty(off));
            before = window.Eval<string>(Selected);
            Assert.DoesNotContain("\"" + off + "\"", before);
            window.CloseWithEscape();
        }
        using (var window = ConfigWindow.Open(data))
        {
            Assert.Equal(before, window.Eval<string>(Selected));
        }
    }
}

[CollectionDefinition("EndToEnd", DisableParallelization = true)]
public class EndToEndCollection { }
