using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace RPS {
    /// <summary>
    /// The Immich part of the Photos tab (js/immich.js). The methods the page calls return at once; the server is asked
    /// in the background and the answer goes to a function of the page. The API key never goes to the page.
    /// </summary>
    public partial class Config {
        /// <summary>JSON {connected, server, running}: running is the photo source of the slideshow behind the settings, if any.</summary>
        public string jsImmichStatus() {
            ImmichConnection connection = ImmichConnection.Load(ImmichSource.DefaultConnectionFile);
            string running = this.screensaver.fileNodes == null ? null : this.screensaver.fileNodes.immich != null ? "immich" : "folders";
            return JsonConvert.SerializeObject(new { connected = connection != null, server = connection?.Server, running });
        }

        /// <summary>Tries the address and key, and saves them if they work; page function immichConnected.</summary>
        public void jsImmichConnect(string server, string key) {
            this.immichRequest("immichConnected", async () => {
                try {
                    ImmichConnection saved = ImmichConnection.Load(ImmichSource.DefaultConnectionFile);
                    if (string.IsNullOrWhiteSpace(key) && saved != null) {
                        // The saved key is only used for the server it was entered for
                        if (ImmichClient.NormalizeServer(server) != saved.Server) return new { ok = false, message = "Paste the API key again to use it with another address" };
                        key = saved.Key;
                    }
                    var (connection, version, permissions) = await ImmichSource.TestAsync(server, key);
                    connection.Save(ImmichSource.DefaultConnectionFile);
                    IReadOnlyList<string> missing = ImmichSource.MissingPermissions(permissions);
                    string message = "Connected to Immich " + version + ".";
                    if (missing.Count > 0) message += missing.Count == 1 ? " The key lacks 1 permission, marked below." : " The key lacks " + missing.Count + " permissions, marked below.";
                    if (connection.Server.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) message += " The address starts with http, so the key and photos aren't encrypted on the way: fine at home, not over the internet.";
                    this.immichConnectionChanged();
                    return new { ok = true, connected = true, server = connection.Server, message, missing, granted = permissions };
                } catch (Exception e) when (e is ImmichException || e is ArgumentException || e is IOException || e is UnauthorizedAccessException) {
                    return new { ok = false, message = e.Message, granted = (e as ImmichException)?.Granted };
                }
            });
        }

        public void jsImmichDisconnect() {
            try {
                ImmichConnection.Forget(ImmichSource.DefaultConnectionFile);
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                Debug.WriteLine("jsImmichDisconnect " + e.Message);
            }
            this.immichConnectionChanged();
        }

        /// <summary>A slideshow behind the settings uses the new connection straight away.</summary>
        void immichConnectionChanged() {
            if (this.screensaver.fileNodes == null || this.screensaver.fileNodes.immich == null) return;
            this.screensaver.fileNodes.immich.Reload();
            try {
                this.BeginInvoke(new Action(() => this.screensaver.fileNodes.restartBackgroundWorkerImageFolder()));
            } catch (InvalidOperationException) { }
        }

        /// <summary>People, albums, tags, places, cameras and years to choose from; page function immichOptions.</summary>
        public void jsImmichOptions() {
            this.immichRequest("immichOptions", async () => {
                using (var source = new ImmichSource()) {
                    if (source.Client == null) return new { error = source.Problem };
                    ImmichClient c = source.Client;
                    // A list the key isn't allowed to read stays empty; the rest still works
                    async Task<IReadOnlyList<T>> Try<T>(Task<IReadOnlyList<T>> request) {
                        try { return await request; } catch (ImmichException e) when (!e.Unreachable) { return new List<T>(); }
                    }
                    try {
                        var people = Try(c.PeopleAsync()); var albums = Try(c.AlbumsAsync()); var tags = Try(c.TagsAsync());
                        var countries = Try(c.SuggestionsAsync("country")); var states = Try(c.SuggestionsAsync("state")); var cities = Try(c.SuggestionsAsync("city"));
                        var cameras = Try(c.SuggestionsAsync("camera-model")); var years = Try(c.YearsAsync());
                        var granted = Try(c.PermissionsAsync());
                        await Task.WhenAll(people, albums, tags, countries, states, cities, cameras, years, granted);
                        object Options(IEnumerable<ImmichOption> list) => list.Select(o => new { id = o.Id, name = o.Name, count = o.Count });
                        object Values(IEnumerable<string> list) => list.Select(v => new { id = v, name = v });
                        return new {
                            granted = granted.Result,
                            people = Options(people.Result), albums = Options(albums.Result),
                            tags = Options(tags.Result.Where(t => !t.Name.Equals(ImmichTags.Retire, StringComparison.OrdinalIgnoreCase))),
                            countries = Values(countries.Result), states = Values(states.Result), cities = Values(cities.Result), cameras = Values(cameras.Result),
                            folders = FileDatabase.ImmichFoldersFromFile(FileDatabase.StorePath(true)).Select(f => new { id = f.Key, name = f.Key, count = f.Value }),
                            years = years.Result.Select(y => new { id = y.Key, name = y.Key.ToString(), count = y.Value }),
                        };
                    } catch (ImmichException e) {
                        return new { error = e.Message };
                    }
                }
            });
        }

        // Cancels the previous count when the filter is changed again
        CancellationTokenSource immichCount;

        /// <summary>How many photos the filter shows ("" when filters are off); page function immichCounted.</summary>
        public void jsImmichCount(int id, string filterJson) {
            this.immichCount?.Cancel();
            CancellationToken cancel = (this.immichCount = new CancellationTokenSource()).Token;
            this.immichRequest("immichCounted", async () => {
                using (var source = new ImmichSource()) {
                    if (source.Client == null) return new { id, error = source.Problem };
                    try {
                        ImmichFilter filter = ImmichFilter.Parse(filterJson);
                        string retireTag = null;
                        try {
                            retireTag = (await source.Client.TagsAsync(cancel)).FirstOrDefault(t => t.Name.Equals(ImmichTags.Retire, StringComparison.OrdinalIgnoreCase))?.Id;
                        } catch (ImmichException e) when (!e.Unreachable) { }
                        Task<long> total = source.Client.CountAsync(ImmichFilter.Base(retireTag), cancel);
                        long count = await ImmichIndexer.CountAsync(source.Client, filter, retireTag, cancel);
                        // The content search puts every photo in order of likeness; the best ones are shown
                        if (filter.HasSearch) count = Math.Min(count, Math.Clamp(filter.SearchLimit, 1, 10000));
                        return new { id, count, total = await total, best = filter.HasSearch };
                    } catch (ImmichException e) {
                        return new { id, error = e.Message };
                    }
                }
            });
        }

        /// <summary>Runs the request in the background and passes its result, as JSON, to the page's function.</summary>
        void immichRequest(string pageFunction, Func<Task<object>> request) {
            Task.Run(async () => {
                string json;
                try {
                    json = JsonConvert.SerializeObject(await request());
                } catch (OperationCanceledException) {
                    return;
                } catch (Exception e) {
                    json = JsonConvert.SerializeObject(new { ok = false, error = e.Message, message = e.Message });
                }
                try {
                    if (!this.IsDisposed && this.IsHandleCreated) this.BeginInvoke(new Action(() => this.browser.PostScript(pageFunction, json)));
                } catch (InvalidOperationException) {
                    // Settings window closed meanwhile
                }
            });
        }
    }
}
