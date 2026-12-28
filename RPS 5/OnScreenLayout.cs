#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RPS {
    /// <summary>
    /// What is shown in which corner of the slides (the On screen tab, setting "onScreen"): a list of items, each with
    /// a corner and whether it goes on the same line as the item before it in that corner. One layout for all
    /// monitors; what is switched on differs per monitor (showFilenameM1, showQuickMetadataM1, clockM1 ...).
    /// Written and read by onscreen.js (settings page) and monitor.js (slides) too.
    /// </summary>
    public sealed class OnScreenLayout {
        public sealed class Entry {
            [JsonProperty("id")] public string Id { get; }
            [JsonProperty("at")] public string At { get; }
            [JsonProperty("join")] public bool Join { get; }
            public Entry(string id, string at, bool join) { Id = id; At = at; Join = join; }
        }

        public const string SettingKey = "onScreen";
        public const string Filename = "filename", Clock = "clock", Status = "status", Template = "template";
        public const string TopLeft = "topLeft", TopRight = "topRight", BottomLeft = "bottomLeft", BottomRight = "bottomRight";
        public static readonly IReadOnlyList<string> Corners = new[] { TopLeft, TopRight, BottomLeft, BottomRight };

        /// <summary>
        /// Items that always have a place, because they are switched on and off per monitor (also with the F and T keys).
        /// These are the corners they had before they could be chosen.
        /// </summary>
        static readonly Entry[] Fixed = { new Entry(Filename, TopLeft, false), new Entry(Clock, TopRight, false), new Entry(Status, BottomLeft, false) };

        public IReadOnlyList<Entry> Entries { get; }

        OnScreenLayout(List<Entry> entries) { this.Entries = entries; }

        public static bool IsKnown(string id) => id == Template || Fixed.Any(f => f.Id == id) || QuickMetadataItems.All.Any(i => i.Id == id);

        /// <summary>
        /// The saved layout. Items and corners this version doesn't know and items listed twice are left out; anything
        /// that isn't a layout gives the default one.
        /// </summary>
        public static OnScreenLayout Parse(string? json) {
            JArray? list = null;
            try { list = string.IsNullOrWhiteSpace(json) ? null : JToken.Parse(json) as JArray; } catch (JsonException) { }
            if (list == null) return From(QuickMetadataItems.Selected(_ => null), false);
            var entries = new List<Entry>();
            foreach (JObject o in list.OfType<JObject>()) {
                string id = Text(o["id"]), at = Text(o["at"]);
                if (!IsKnown(id) || !Corners.Contains(at) || entries.Any(e => e.Id == id)) continue;
                entries.Add(new Entry(id, at, o["join"]?.Type == JTokenType.Boolean && (bool)o["join"]!));
            }
            foreach (Entry f in Fixed) if (!entries.Any(e => e.Id == f.Id)) entries.Add(f);
            return new OnScreenLayout(entries);
        }

        static string Text(JToken? t) => t?.Type == JTokenType.String ? (string)t! : "";

        /// <summary>The layout before corners could be chosen: photo details on one line, bottom right.</summary>
        static OnScreenLayout From(IEnumerable<string> details, bool template) {
            var entries = new List<Entry>(Fixed);
            if (template) entries.Add(new Entry(Template, BottomRight, false));
            else entries.AddRange(details.Select((id, i) => new Entry(id, BottomRight, i > 0)));
            return new OnScreenLayout(entries);
        }

        public bool Has(string id) => this.Entries.Any(e => e.Id == id);

        /// <summary>The photo details in the layout, for <see cref="QuickMetadataItems.Values"/>.</summary>
        public IEnumerable<string> Details => this.Entries.Select(e => e.Id).Where(id => QuickMetadataItems.Find(id) != null);

        public string ToJson() => JsonConvert.SerializeObject(this.Entries);

        /// <summary>
        /// For settings saved before the On screen tab: makes the layout that shows the same as before (after
        /// <see cref="QuickMetadataItems.UpgradeSettings"/>, which decides between items and template). The old
        /// settings stay, so an earlier version still finds them. Returns whether the setting was added.
        /// </summary>
        public static bool UpgradeSettings(IDictionary<string, object?> settings) {
            if (settings.TryGetValue(SettingKey, out object? saved) && !string.IsNullOrWhiteSpace(Convert.ToString(saved))) return false;
            string? Get(string key) => settings.TryGetValue(key, out object? v) && v != null ? Convert.ToString(v) : null;
            bool? Ticked(string key) {
                switch ((Get(key) ?? "").ToLowerInvariant()) {
                    case "1": case "true": return true;
                    case "0": case "false": return false;
                    default: return null;
                }
            }
            settings[SettingKey] = From(QuickMetadataItems.Selected(Ticked), Get("quickMetadataMode") == "template").ToJson();
            return true;
        }
    }
}
