using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>Transitions: new entries in effects.json reach upgraded settings, and the easing setting.</summary>
    public class TransitionTests {
        static string ResolveEasing(string setting) =>
            (string)typeof(Config).GetMethod("resolveEasing", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { setting })!;

        static string[] Easings =>
            (string[])typeof(Config).GetField("TransitionEasings", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        static string EffectsJsonPath() {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "RPS 5", "data", "js", "effects.json"))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            return Path.Combine(dir!, "RPS 5", "data", "js", "effects.json");
        }

        [Fact]
        public void Easing_setting_is_passed_through_only_when_known() {
            Assert.Equal("easeOutBounce", ResolveEasing("easeOutBounce"));
            Assert.Equal("swing", ResolveEasing(null!));
            Assert.Equal("swing", ResolveEasing("\"); alert(1); //"));
            Assert.Contains(ResolveEasing("random"), Easings);
        }

        [Fact]
        public void Every_easing_on_the_settings_page_is_known() {
            string html = File.ReadAllText(Path.Combine(Path.GetDirectoryName(EffectsJsonPath())!, "..", "config.html"));
            int start = html.IndexOf("<select id=\"transitionEasing\">", StringComparison.Ordinal);
            string select = html.Substring(start, html.IndexOf("</select>", start, StringComparison.Ordinal) - start);
            var values = System.Text.RegularExpressions.Regex.Matches(select, "value=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(Easings.Concat(new[] { "random" }).OrderBy(v => v), values.OrderBy(v => v));
        }

        [Fact]
        public void New_transitions_are_added_to_saved_settings_unticked_and_saved_choices_kept() {
            jsonFolder defaults = JsonConvert.DeserializeObject<jsonFolder>(File.ReadAllText(EffectsJsonPath()))!;
            // Settings saved by an earlier version: only fade (unticked by the user) and slide
            var saved = new jsonFolder { children = new List<jsonFolder> {
                new jsonFolder("Fade in") { key = "fade", selected = false },
                new jsonFolder("Slide") { key = "slide", selected = true },
            } };

            saved.mergeChildren(defaults);

            Assert.False(saved.hasChild("fade")!.selected);
            Assert.Equal(1, saved.children.Count(c => c.key == "slide"));
            Assert.NotNull(saved.hasChild("explode"));
            Assert.False(saved.hasChild("explode")!.selected);
            Assert.False(saved.hasChild("size")!.selected);
            Assert.Equal(defaults.children.Count, saved.children.Count);
        }
    }
}
