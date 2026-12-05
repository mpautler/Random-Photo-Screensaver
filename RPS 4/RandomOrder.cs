#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace RPS {
    /// <summary>
    /// Photos shown recently on any monitor, in the order shown: the slideshow history of this session plus the
    /// history remembered from earlier sessions ("Remember last ... images"). Random order uses it to avoid
    /// showing the same photos again soon.
    /// </summary>
    public sealed class RecentlyShown {
        readonly Dictionary<long, long> lastShown = new Dictionary<long, long>();
        readonly Queue<(long id, long seq)> order = new Queue<(long id, long seq)>();
        long seq = 0;

        /// <summary>The most showings kept; older ones are forgotten.</summary>
        public int Capacity { get; set; }

        public RecentlyShown(int capacity) {
            this.Capacity = Math.Max(1, capacity);
        }

        /// <summary>Number of different photos among the remembered showings.</summary>
        public int Count { get { return this.lastShown.Count; } }

        public void Add(long id) {
            this.seq++;
            this.lastShown[id] = this.seq;
            this.order.Enqueue((id, this.seq));
            while (this.order.Count > this.Capacity) {
                var oldest = this.order.Dequeue();
                // Only forget the photo if this was its latest showing
                if (this.lastShown.TryGetValue(oldest.id, out long s) && s == oldest.seq) this.lastShown.Remove(oldest.id);
            }
        }

        public void AddRange(IEnumerable<long> ids) {
            foreach (long id in ids) this.Add(id);
        }

        /// <summary>
        /// Whether the photo was among the last <paramref name="window"/> showings. The window is capped at half the
        /// photos available, so a small library still gets the least recently shown photos instead of none.
        /// </summary>
        public bool ShownWithin(long id, long window) {
            return window > 0 && this.lastShown.TryGetValue(id, out long s) && s > this.seq - window;
        }

        /// <summary>Window of showings to avoid for <paramref name="available"/> photos: all remembered, at most half of them.</summary>
        public long WindowFor(long available) {
            return Math.Min(this.order.Count, available / 2);
        }

        public void Clear() {
            this.lastShown.Clear();
            this.order.Clear();
        }
    }

    /// <summary>
    /// "Show every photo once before repeating": the photos not yet shown this round, in random order.
    /// </summary>
    public sealed class ShuffleDeck {
        readonly List<long> deck = new List<long>();

        public int Remaining { get { return this.deck.Count; } }

        /// <summary>
        /// Deals the photos in <paramref name="available"/> that are not in <paramref name="shown"/>, shuffled.
        /// Returns false if every available photo has been shown (the round is complete).
        /// </summary>
        public bool Deal(IEnumerable<long> available, ISet<long> shown, Random random) {
            this.deck.Clear();
            this.deck.AddRange(available.Where(id => !shown.Contains(id)));
            Shuffle(this.deck, random);
            return this.deck.Count > 0;
        }

        /// <summary>
        /// Starts a new round with all <paramref name="available"/> photos. Photos shown most recently go to the
        /// end, so a new round doesn't start with what was just on screen.
        /// </summary>
        public void NewRound(IEnumerable<long> available, Func<long, bool> shownRecently, Random random) {
            var fresh = new List<long>();
            var recent = new List<long>();
            foreach (long id in available) (shownRecently(id) ? recent : fresh).Add(id);
            Shuffle(fresh, random);
            Shuffle(recent, random);
            this.deck.Clear();
            // Next() takes from the end of the list: recent photos first in the list are dealt last
            this.deck.AddRange(recent);
            this.deck.AddRange(fresh);
        }

        /// <summary>The next photo, or null when the deck is empty.</summary>
        public long? Next() {
            if (this.deck.Count == 0) return null;
            long id = this.deck[this.deck.Count - 1];
            this.deck.RemoveAt(this.deck.Count - 1);
            return id;
        }

        static void Shuffle(List<long> list, Random random) {
            for (int i = list.Count - 1; i > 0; i--) {
                int j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }

    /// <summary>Navigation in a monitor's slideshow history.</summary>
    public static class SlideHistory {
        /// <summary>
        /// Removes entries at <paramref name="pointer"/> whose photo is gone (deleted, re-indexed or outside the
        /// filter), so Previous/Next skip them. Moving back (<paramref name="direction"/> &lt; 0) continues with the
        /// entry before; moving forward with the entry after, which moves into the same index.
        /// <paramref name="current"/> is the monitor's own position, kept on the same entry when entries before it go.
        /// Returns false when no valid entry is left in that direction (pointer is then outside the list when
        /// moving forward, or the list is empty).
        /// </summary>
        public static bool SkipMissing(List<long> history, ref int pointer, int direction, Func<long, bool> exists, ref int current) {
            while (pointer >= 0 && pointer < history.Count) {
                if (exists(history[pointer])) return true;
                history.RemoveAt(pointer);
                if (pointer < current) current--;
                if (direction < 0) {
                    if (pointer > 0) pointer--;
                    else if (history.Count == 0) return false;
                    // At the start: the next entry moved into index 0
                }
            }
            return false;
        }

        public const string DefaultRememberLast = "1000";
        const string OldDefaultRememberLast = "10";

        /// <summary>
        /// "Remember last ... images" still at the old default of 10 becomes 1,000: remembered history now also keeps
        /// those photos from repeating soon after a restart, and 10 was too few for that. A value the user changed is kept.
        /// </summary>
        public static bool UpgradeHistorySettings(IDictionary<string, object> settings) {
            if (settings.TryGetValue("rememberLast", out object? value) && value != null && Convert.ToString(value)?.Trim() == OldDefaultRememberLast) {
                settings["rememberLast"] = DefaultRememberLast;
                return true;
            }
            return false;
        }

        /// <summary>The last <paramref name="count"/> entries, to remember for the next session.</summary>
        public static List<long> LastEntries(List<long> history, int count) {
            if (count <= 0 || history.Count == 0) return new List<long>();
            int start = Math.Max(0, history.Count - count);
            return history.GetRange(start, history.Count - start);
        }
    }
}
