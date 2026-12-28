#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace RPS {
    /// <summary>
    /// Collage slides (Settings > Slideshow): which layout a monitor shows and when the next one starts. js/collage.js
    /// draws them. Photos are added one by one; with several layouts chosen they take turns.
    /// </summary>
    public sealed class CollagePlan {
        /// <summary>Setting "slideStyle": "single" (default) or "collage".</summary>
        public const string Setting = "slideStyle";
        public const string SettingValue = "collage";
        /// <summary>While a layout has empty places, the next photo comes after this time at the latest.</summary>
        public const int FillInterval = 3000;

        /// <summary>The checkbox of each layout, its name in js/collage.js and the number of photos it has room for.</summary>
        public static readonly IReadOnlyList<(string setting, string layout, int places)> Layouts = new[] {
            ("collageTable", "table", 6), ("collagePile", "pile", 5), ("collageGrid", "grid", 6), ("collageStrip", "strip", 4), ("collageFeatured", "featured", 5),
        };

        readonly Random random;
        int photos;
        bool interrupted = true;

        public CollagePlan(Random? random = null) { this.random = random ?? Random.Shared; }

        public string? Layout { get; private set; }
        /// <summary>Changes when the page has to start with an empty layout.</summary>
        public int Board { get; private set; }

        /// <summary>The chosen layouts; all of them when none is ticked.</summary>
        public static IReadOnlyList<string> Chosen(Func<string, bool> ticked) {
            var chosen = Layouts.Where(l => ticked(l.setting)).Select(l => l.layout).ToList();
            return chosen.Count > 0 ? chosen : Layouts.Select(l => l.layout).ToList();
        }

        static int Places(string layout) => Layouts.First(l => l.layout == layout).places;

        // Filled, and then every photo replaced once
        bool StartsNew(IReadOnlyList<string> chosen) =>
            this.interrupted || this.Layout == null || !chosen.Contains(this.Layout) || chosen.Count > 1 && this.photos >= 2 * Places(this.Layout);

        /// <summary>Whether there will still be empty places after the next photo.</summary>
        public bool FillsAfterNext(IReadOnlyList<string> chosen) => this.StartsNew(chosen) || this.photos + 1 < Places(this.Layout!);

        /// <summary>Another photo is added: sets <see cref="Layout"/> and <see cref="Board"/> for it.</summary>
        public void Next(IReadOnlyList<string> chosen) {
            if (this.StartsNew(chosen)) {
                var others = chosen.Where(l => l != this.Layout).ToList();
                if (others.Count > 0) this.Layout = others[this.random.Next(others.Count)];
                this.Board++;
                this.photos = 0;
                this.interrupted = false;
            }
            this.photos++;
        }

        /// <summary>A video, which fills the screen, came in between; the next photo starts a new layout.</summary>
        public void Interrupt() { this.interrupted = true; }
    }
}
