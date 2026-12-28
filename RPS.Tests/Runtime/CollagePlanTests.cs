using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    public class CollagePlanTests {
        [Fact]
        public void One_layout_goes_on_without_starting_again() {
            var plan = new CollagePlan(new Random(1));
            for (int i = 0; i < 40; i++) plan.Next(new[] { "table" });
            Assert.Equal(("table", 1), (plan.Layout, plan.Board));
        }

        [Fact]
        public void Several_layouts_take_turns_each_filled_and_refreshed_once() {
            var plan = new CollagePlan(new Random(1));
            var chosen = CollagePlan.Chosen(_ => true);
            var boards = new List<(int board, string layout)>();
            for (int i = 0; i < 300; i++) { plan.Next(chosen); boards.Add((plan.Board, plan.Layout!)); }
            var groups = boards.GroupBy(b => b).ToList();
            Assert.Equal(5, groups.Select(g => g.Key.layout).Distinct().Count());
            Assert.All(groups.SkipLast(1), g => Assert.Equal(2 * CollagePlan.Layouts.Single(l => l.layout == g.Key.layout).places, g.Count()));
            Assert.All(groups.Zip(groups.Skip(1)), p => Assert.NotEqual(p.First.Key.layout, p.Second.Key.layout));
        }

        [Fact]
        public void Photos_come_quickly_only_until_the_layout_is_full() {
            var plan = new CollagePlan(new Random(1));
            var chosen = new[] { "table" }; // 6 places
            var quick = new List<bool>();
            for (int i = 0; i < 8; i++) { quick.Add(plan.FillsAfterNext(chosen)); plan.Next(chosen); }
            Assert.Equal(new[] { true, true, true, true, true, false, false, false }, quick);
        }

        [Fact]
        public void A_video_or_another_choice_starts_a_new_layout() {
            var plan = new CollagePlan(new Random(1));
            plan.Next(new[] { "table" });
            plan.Interrupt();
            plan.Next(new[] { "table" });
            Assert.Equal(("table", 2), (plan.Layout, plan.Board));
            plan.Next(new[] { "grid" });
            Assert.Equal(("grid", 3), (plan.Layout, plan.Board));
        }

        [Fact]
        public void Nothing_ticked_means_all_and_the_page_has_every_layout() {
            Assert.Equal(5, CollagePlan.Chosen(_ => false).Count);
            Assert.Equal(new[] { "grid" }, CollagePlan.Chosen(s => s == "collageGrid"));
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(dir!.FullName, "RPS 5", "data", "config.html"))) dir = dir.Parent;
            string data = Path.Combine(dir.FullName, "RPS 5", "data");
            string html = File.ReadAllText(Path.Combine(data, "config.html"), Encoding.Latin1), js = File.ReadAllText(Path.Combine(data, "js", "collage.js"));
            foreach (var (setting, layout, _) in CollagePlan.Layouts) {
                Assert.Contains("id=\"" + setting + "\"", html);
                Assert.Contains("\t\t" + layout + ": {", js);
            }
        }
    }
}
