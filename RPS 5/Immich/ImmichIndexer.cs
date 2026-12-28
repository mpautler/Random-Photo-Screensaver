using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace RPS {
    /// <summary>
    /// Keeps the photo index the same as Immich, in place of the folder scan. The first time it reads everything (about
    /// 40 seconds for 120,000 photos), after that what changed since. The slideshow runs meanwhile, and goes on with
    /// the index as it is when the server can't be reached.
    /// </summary>
    class ImmichIndexer {
        const string StateFull = "lastFull", StateSince = "since", StateServer = "server", StateFilter = "filter", StateRetireTag = "retireTag", StateDetails = "details";
        /// <summary>Raised when more is kept of each photo, so that everything is read again once (2: names of people).</summary>
        const string Details = "2";
        /// <summary>Everything is read again after this long: a few changes don't alter the "updated" date in Immich.</summary>
        internal static readonly TimeSpan FullEvery = TimeSpan.FromDays(7);

        readonly ImmichSource source;
        readonly FileDatabase db;
        readonly Action<string> progress;
        string retireTag;
        Dictionary<string, long> known;

        public ImmichIndexer(ImmichSource source, FileDatabase db, Action<string> progress) {
            this.source = source;
            this.db = db;
            this.progress = progress ?? (_ => { });
        }

        /// <summary>
        /// Updates the index and the photos matching <paramref name="filter"/> (null: filters are off). Throws
        /// ImmichException when the server can't be used.
        /// </summary>
        public async Task RunAsync(ImmichFilter filter, CancellationToken cancel) {
            await this.source.TryAsync(async client => {
                this.known = this.db.immichIds();
                await this.findRetireTag(client, cancel).ConfigureAwait(false);

                if (this.known.Count == 0) await this.seed(client, filter, cancel).ConfigureAwait(false);
                else if (filter != null && this.db.getImmichState(StateFilter) != filter.Fingerprint(DateTime.Today)) {
                    // The filter was changed: apply it before the update, which can take a while
                    await this.match(client, filter, cancel).ConfigureAwait(false);
                }

                // No photos at all in a library that had them is more likely a problem on the server (say, a drive that
                // isn't mounted, which marks every photo as missing): keep the index as it is
                if (this.known.Count > 0 && await count(client, ImmichFilter.Base(this.retireTag), cancel).ConfigureAwait(false) == 0) return true;

                bool full = !this.recentFull() || this.db.getImmichState(StateDetails) != Details || this.db.getImmichState(StateServer) != client.Server;
                if (!full) full = !await this.changes(client, cancel).ConfigureAwait(false);
                if (full) await this.everything(client, cancel).ConfigureAwait(false);
                if (filter != null) await this.match(client, filter, cancel).ConfigureAwait(false);
                // The index is kept in memory: write it now, so a crash later doesn't lose it
                this.db.storePersistant();
                return true;
            }).ConfigureAwait(false);
        }

        bool recentFull() => DateTime.TryParse(this.db.getImmichState(StateFull), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime last)
            && last <= DateTime.UtcNow && DateTime.UtcNow - last < FullEvery;

        /// <summary>The id of the "to retire" tag, if it exists: photos with it are left out everywhere.</summary>
        async Task findRetireTag(ImmichClient client, CancellationToken cancel) {
            this.retireTag = this.db.getImmichState(StateRetireTag);
            try {
                var tag = (await client.TagsAsync(cancel).ConfigureAwait(false)).FirstOrDefault(t => t.Name.Equals(ImmichTags.Retire, StringComparison.OrdinalIgnoreCase));
                this.retireTag = tag?.Id;
                this.db.setImmichState(StateRetireTag, this.retireTag);
            } catch (ImmichException e) when (!e.Unreachable) { } // the key can't read tags
        }

        /// <summary>
        /// For an empty index: a random selection first, so the slideshow starts within a second or so and varied,
        /// instead of with the newest photos.
        /// </summary>
        async Task seed(ImmichClient client, ImmichFilter filter, CancellationToken cancel) {
            this.progress("Getting the first photos from Immich");
            async Task<List<ImmichAsset>> First(ImmichFilter f) {
                JsonObject search = await this.searchFilter(client, f, cancel).ConfigureAwait(false);
                IReadOnlyList<ImmichAsset> assets = f.HasSearch
                    ? (await client.SmartSearchAsync(f.Search, search, Math.Clamp(f.SearchLimit, 1, 500), null, cancel, true).ConfigureAwait(false)).Assets
                    : await client.RandomAsync(search, 500, cancel).ConfigureAwait(false);
                return assets.Where(a => a.Visible && !f.LeavesOut(a.OriginalPath)).ToList();
            }
            List<ImmichAsset> first = await First(filter ?? new ImmichFilter()).ConfigureAwait(false);
            if (first.Count == 0 && filter?.WhenNoneOnThisDay() is ImmichFilter others) first = await First(others).ConfigureAwait(false);
            this.db.putImmichPhotos(first, this.known);
            if (filter != null) this.db.setImmichMatches(this.known.Values.ToList());
            this.progress(null);
        }

        async Task everything(ImmichClient client, CancellationToken cancel) {
            string since = Stamp(DateTime.UtcNow.AddMinutes(-10)); // read again next time: may have changed while reading
            long total = await count(client, ImmichFilter.Base(this.retireTag), cancel).ConfigureAwait(false) ?? 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string cursor = null, newest = "";
            do {
                ImmichPage page = await client.SearchAsync(ImmichFilter.Base(this.retireTag), true, cursor, cancel).ConfigureAwait(false);
                this.db.putImmichPhotos(page.Assets, this.known);
                foreach (ImmichAsset a in page.Assets) {
                    seen.Add(a.Id);
                    if (string.CompareOrdinal(a.Updated, newest) > 0) newest = a.Updated;
                }
                this.progress(string.Format("Reading the photo list from Immich: {0:#,0}{1}", seen.Count, total > 0 ? string.Format(" of {0:#,0}", Math.Max(total, seen.Count)) : ""));
                cursor = page.NextCursor;
            } while (cursor != null);
            // The whole list was read without an error, so what wasn't in it is gone (see RunAsync for an empty one).
            if (seen.Count > 0) {
                var gone = this.known.Where(k => !seen.Contains(k.Key)).ToList();
                this.db.removeImmichPhotos(gone.Select(k => k.Value).ToList());
                foreach (var k in gone) this.known.Remove(k.Key);
            }
            this.db.setImmichState(StateSince, newest != "" && string.CompareOrdinal(newest, since) < 0 ? newest : since);
            this.db.setImmichState(StateFull, Stamp(DateTime.UtcNow));
            this.db.setImmichState(StateServer, client.Server);
            this.db.setImmichState(StateDetails, Details);
        }

        /// <summary>What changed since the last update. False if the index then still differs from Immich.</summary>
        async Task<bool> changes(ImmichClient client, CancellationToken cancel) {
            string since = this.db.getImmichState(StateSince);
            if (string.IsNullOrEmpty(since)) return false;
            string next = since, limit = Stamp(DateTime.UtcNow.AddMinutes(-10));
            var filter = new JsonObject { ["updatedAt"] = new JsonObject { ["gte"] = since } };
            string cursor = null;
            int n = 0;
            do {
                // Without the base filter: photos that were archived, moved to the trash or went offline must be removed
                ImmichPage page = await client.SearchAsync(filter, true, cursor, cancel).ConfigureAwait(false);
                this.db.putImmichPhotos(page.Assets.Where(a => a.Visible).ToList(), this.known);
                this.remove(page.Assets.Where(a => !a.Visible).Select(a => a.Id));
                foreach (ImmichAsset a in page.Assets) if (string.CompareOrdinal(a.Updated, next) > 0) next = a.Updated;
                n += page.Assets.Count;
                if (n > 0) this.progress(string.Format("Changes from Immich: {0:#,0}", n));
                cursor = page.NextCursor;
            } while (cursor != null);

            if (this.retireTag != null) {
                var retired = ImmichFilter.Base(null);
                retired["tagIds"] = new JsonObject { ["any"] = new JsonArray(this.retireTag) };
                foreach (string id in await this.ids(client, retired, cancel).ConfigureAwait(false)) this.remove(new[] { id });
            }
            this.db.setImmichState(StateSince, string.CompareOrdinal(next, limit) < 0 ? next : limit);

            long? total = await count(client, ImmichFilter.Base(this.retireTag), cancel).ConfigureAwait(false);
            return total == null || total == this.known.Count;
        }

        void remove(IEnumerable<string> ids) {
            var rows = new List<long>();
            foreach (string id in ids) if (this.known.Remove(id, out long row)) rows.Add(row);
            this.db.removeImmichPhotos(rows);
        }

        /// <summary>Photos matching the filter; null if the key can't count.</summary>
        static async Task<long?> count(ImmichClient client, JsonObject filter, CancellationToken cancel) {
            try {
                return await client.CountAsync(filter, cancel).ConfigureAwait(false);
            } catch (ImmichException e) when (!e.Unreachable) {
                return null;
            }
        }

        async Task match(ImmichClient client, ImmichFilter filter, CancellationToken cancel) {
            DateTime today = DateTime.Today;
            this.progress("Finding the photos for the filter");
            List<string> found = await this.find(client, filter, cancel).ConfigureAwait(false);
            if (found.Count == 0 && filter.WhenNoneOnThisDay() is ImmichFilter others) found = await this.find(client, others, cancel).ConfigureAwait(false);
            this.db.setImmichMatches(found.Where(id => this.known.ContainsKey(id)).Select(id => this.known[id]).ToList());
            this.db.setImmichState(StateFilter, filter.Fingerprint(today));
            this.db.resetIfChangedFilter();
            this.progress(null);
        }

        async Task<List<string>> find(ImmichClient client, ImmichFilter filter, CancellationToken cancel) {
            List<string> found;
            JsonObject search = await this.searchFilter(client, filter, cancel).ConfigureAwait(false);
            if (filter.HasSearch) {
                found = new List<string>();
                int limit = Math.Clamp(filter.SearchLimit, 1, 10000);
                string cursor = null;
                do {
                    ImmichPage page = await client.SmartSearchAsync(filter.Search, search, Math.Min(limit - found.Count, ImmichClient.PageSize), cursor, cancel).ConfigureAwait(false);
                    found.AddRange(page.Assets.Where(a => !filter.LeavesOut(a.OriginalPath)).Select(a => a.Id));
                    cursor = page.Assets.Count > 0 ? page.NextCursor : null;
                } while (cursor != null && found.Count < limit);
            } else {
                found = await this.ids(client, search, cancel, a => !filter.LeavesOut(a.OriginalPath)).ConfigureAwait(false);
            }
            return found;
        }

        async Task<List<string>> ids(ImmichClient client, JsonObject filter, CancellationToken cancel, Func<ImmichAsset, bool> keep = null) {
            var found = new List<string>();
            string cursor = null;
            do {
                ImmichPage page = await client.SearchAsync(filter, false, cursor, cancel).ConfigureAwait(false);
                found.AddRange(page.Assets.Where(a => keep == null || keep(a)).Select(a => a.Id));
                cursor = page.NextCursor;
            } while (cursor != null);
            return found;
        }

        Task<JsonObject> searchFilter(ImmichClient client, ImmichFilter filter, CancellationToken cancel) => SearchFilterAsync(client, filter, this.retireTag, cancel);

        /// <summary>Immich's filter for the choices, with the years looked up if they are needed.</summary>
        internal static async Task<JsonObject> SearchFilterAsync(ImmichClient client, ImmichFilter filter, string retireTag, CancellationToken cancel) {
            IReadOnlyList<int> years = filter.NeedsYears ? (await client.YearsAsync(cancel).ConfigureAwait(false)).Select(y => y.Key).ToList() : new List<int>();
            return filter.Build(retireTag, years, DateTime.Today);
        }

        /// <summary>How many photos match the choices (not looking at the content search).</summary>
        internal static async Task<long> CountAsync(ImmichClient client, ImmichFilter filter, string retireTag, CancellationToken cancel) {
            async Task<long> Count(ImmichFilter f) => f == null ? 0 : await client.CountAsync(await SearchFilterAsync(client, f, retireTag, cancel).ConfigureAwait(false), cancel).ConfigureAwait(false);
            var (plus, minus) = filter.ForCounting();
            Task<long> less = Count(minus);
            return Math.Max(0, await Count(plus).ConfigureAwait(false) - await less.ConfigureAwait(false));
        }

        static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }
}
