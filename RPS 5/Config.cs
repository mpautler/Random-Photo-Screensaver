using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using System.Diagnostics;
using System.Configuration;
using System.IO;
using Microsoft.Data.Sqlite;
using System.Linq;
using System.Collections;
using Newtonsoft.Json;
using Microsoft.Win32;
using System.Net;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
/***
 * 
 * TODO: Reflect changes made in config.html into this.persistant!!!
 * 
 * WebView2 Migration Notes:
 * - Replaced System.Windows.Forms.WebBrowser with Microsoft.Web.WebView2.WinForms.WebView2
 * - All DOM operations now use async ExecuteScriptAsync
 * - JavaScript bridge uses AddHostObjectToScript instead of ObjectForScripting
 * 
 ***/

namespace RPS {
    // Note: PermissionSet removed - Code Access Security is obsolete in modern .NET
    [System.Runtime.InteropServices.ComVisibleAttribute(true)]

    public partial class Config : Form {

        public enum Order { Random = 1, Sequential = 0 };

        private bool configInitialised = false;

        private Dictionary<string, object> persistant;
        DBConnector dbConnector;

        private Screensaver screensaver;

        // WebView2 wrappers (synchronous for compatibility during migration)
        public WebView2SyncWrapper browser;
        private bool _isWebViewInitialized = false;

        private Dictionary<string, object> trackChanges = new Dictionary<string, object>() {
           {"folders", null},
           {"excludedSubfolders", null},
           {"excludeAllSubfolders", null},
           {"ignoreHiddenFiles", null},
           {"ignoreHiddenFolders", null},
           {"imageExtensions", null},
           {"videoExtensions", null},
           {"rawExtensions", null},
           {"immichFilter", null},
           {"immichUseFilter", null},
        };

        /// <summary>The photos come from an Immich server instead of folders (Photos tab).</summary>
        public bool isImmich() {
            return this.hasPersistantKey(ImmichSource.Setting) && this.getPersistantString(ImmichSource.Setting) == ImmichSource.SettingValue;
        }

        public long maxMonitorDimension = 0;

        public jsonFolder effects;

        private bool newVersionAvailable = false;

        private Stopwatch downloadProgress = new Stopwatch();

        public Config(Screensaver screensaver) {
            this.screensaver = screensaver;
            this.InitializeComponent();

            // Initialize WebView2 synchronous wrappers
            browser = new WebView2SyncWrapper(this.webView);

            foreach (Screen screen in Screen.AllScreens) {
                this.maxMonitorDimension = Math.Max(Math.Max(this.maxMonitorDimension, screen.Bounds.Width), screen.Bounds.Height);
            }
        }

        public SqliteConnection connectToDB() {
            try {
                string dbPath = Constants.selectProgramAppDataFolder(Constants.PersistantConfigFileName);
                Debug.WriteLine($"[Config] connectToDB - Database path: {dbPath}");
                Debug.WriteLine($"[Config] connectToDB - File exists: {File.Exists(dbPath)}");

                this.dbConnector = new DBConnector(dbPath, Constants.SettingsDefinition, false);

                Debug.WriteLine($"[Config] connectToDB - Connection state: {this.dbConnector.connection?.State}");
                Debug.WriteLine($"[Config] connectToDB - Connection string: {this.dbConnector.connection?.ConnectionString}");

                return this.dbConnector.connection;
            }
            catch (Exception ex) {
                Debug.WriteLine($"[Config] connectToDB ERROR: {ex.GetType().Name}: {ex.Message}");
                Debug.WriteLine($"[Config] Stack trace: {ex.StackTrace}");
                throw;
            }
        }

        private async void Config_Load(object sender, EventArgs e) {
            try {
                // Initialize WebView2 asynchronously with a COM-visible host object
                var hostObject = new ConfigHostObject(this);
                await browser.InitializeAsync(hostObject, "config");

                #if DEBUG
                // Enable DevTools in debug builds
                this.webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
                this.webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                Debug.WriteLine("[Config] DevTools enabled - right-click to open or press F12");
                #endif

                // Set up virtual host name mapping for local files
                // This allows relative paths in HTML (js/, css/, vendor/) to work correctly
                string dataFolder = Path.GetDirectoryName(Constants.getDataFolder(Constants.ConfigHtmlFile));
                this.webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "rps.local", 
                    dataFolder, 
                    Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);

                // Recreate IE's window.external before config.js runs. Saving passes the filters from the page,
                // because C# cannot synchronously call back into a page that is blocked in a host object call.
                await browser.AddScriptOnDocumentCreatedAsync(WebView2Helper.BuildExternalShimScript("config", typeof(ConfigHostObject),
                    "ext.savePersistantConfig = function() { return host.savePersistantConfigWithFilters(typeof getJsonFilters === 'function' ? getJsonFilters() : null); };"));

                // Shortcut keys (Escape hides/closes this window): like the legacy browser's PreviewKeyDown
                await browser.AddScriptOnDocumentCreatedAsync(WebView2Helper.KeyForwardingScript);
                this.webView.CoreWebView2.WebMessageReceived += WebView_WebMessageReceived;

                // Set up navigation completed handler
                this.webView.NavigationCompleted += WebView_NavigationCompleted;

                _isWebViewInitialized = true;

                // Navigate using virtual host name
                browser.Navigate($"https://rps.local/{Constants.ConfigHtmlFile}");
            }
            catch (Exception ex) when (this.IsDisposed || this.Disposing || this.screensaver.applicationClosing) {
                // Closed while WebView2 was starting, which then fails with E_ABORT: nothing to report
                Debug.WriteLine($"[Config] Closed during initialization: {ex.Message}");
            }
            catch (Exception ex) {
                MessageBox.Show($"Failed to initialize WebView2: {ex.Message}\n\nPlease ensure WebView2 Runtime is installed.", 
                    "WebView2 Initialization Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                this.Close();
            }
        }

        private void WebView_WebMessageReceived(object sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e) {
            if (WebView2Helper.TryParseKeyDown(e.WebMessageAsJson, out Keys key)) {
                // The key handler may call back into the page synchronously, so run it after this event returns
                this.BeginInvoke(new Action(() => this.screensaver.KeyDownFromPage(key)));
            }
        }

        public void saveDebug() {
            if (!_isWebViewInitialized) return;

            string path = this.webView.Source.LocalPath.Replace(Constants.ConfigHtmlFile, "_C_" + DateTime.Now.ToString("yyyyMMddhhmmss") + ".html");
            string html = browser.GetDocumentHTML();
            File.WriteAllText(path, html);
        }

        public string jsFileBrowserDialog(string filename, string filter) {
            System.Windows.Forms.OpenFileDialog dialog = new System.Windows.Forms.OpenFileDialog();
            if (filename == null) filename = "";
            else dialog.InitialDirectory = Path.GetFullPath(filename);
            dialog.FileName = Path.GetFileName(filename);
            if (filter != null && filter.Length > 0) {
                dialog.Filter = filter;
            }
            if (dialog.ShowDialog() == DialogResult.OK) {
                return dialog.FileName;
            } else {
                return filename;
            }
        }


        /// <summary>
        /// "Add network folder" (#18): returns {path} (cleaned up) or {error} at once, and checks the folder in the
        /// background; the page's networkFolderChecked({id, path, status, message, ok}) gets the result.
        /// </summary>
        public string jsCheckNetworkFolder(string input, int id) {
            string path = NetworkFolders.Normalize(input);
            if (path == null) {
                return JsonConvert.SerializeObject(new { error = @"That isn't a folder path. Type a network folder as \\computer\share or \\computer\share\folder." });
            }
            Task.Run(() => {
                NetworkFolderCheck r = NetworkFolders.Check(path);
                string json = JsonConvert.SerializeObject(new { id, r.path, status = r.status.ToString(), r.message, r.ok });
                try {
                    if (!this.IsDisposed && this.IsHandleCreated) this.BeginInvoke(new Action(() => this.browser.PostScript("networkFolderChecked", json)));
                } catch (InvalidOperationException) {
                    // Settings window closed meanwhile
                }
            });
            return JsonConvert.SerializeObject(new { path });
        }

        public string jsFolderBrowserDialog(string path) {
            FolderBrowserDialog dialog = new System.Windows.Forms.FolderBrowserDialog();
            dialog.SelectedPath = path;
            if (dialog.ShowDialog() == DialogResult.OK) {
                return dialog.SelectedPath;
            } else {
                return path;
            }
        }

        public string jsRawConverterAvailable(string path) {
            if (File.Exists(path)) return "true";
            else return "false";
        }

        public string jsGetUFRawLocation() {
            string path = (string) Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\IntelliPoint\\AppSpecific\\ufraw.exe", "Path", null);
            path = path.Replace("ufraw.exe", "ufraw-batch.exe");
            if (path != null && path.Length > 0) {
                if (File.Exists(path)) {
                    return path;
                }
            }
            return null;
        }

        public void jsInputChanged(string id, string value) {
            this.setPersistant(id, value, false);
            // The slideshow behind the settings shows the new layout straight away
            if (id == OnScreenLayout.SettingKey || id == "quickMetadata" || id == "quickMetadataDateFormat") this.refreshOnScreen();
        }

        void refreshOnScreen() {
            if (this.InvokeRequired) { this.BeginInvoke(new Action(this.refreshOnScreen)); return; }
            if (this.screensaver.monitors != null) foreach (Monitor monitor in this.screensaver.monitors) monitor?.refreshOnScreen();
        }

        public void jsSetSelectedEffects(string jsonEffects) {
            this.effects = JsonConvert.DeserializeObject<jsonFolder>(jsonEffects);
            this.persistant["effects"] = jsonEffects;
        }

        public void jsOpenExternalLink(string href) {
            Utils.RunTaskScheduler("OpenURL", "explorer.exe", "\"" + href + "\"");
        }

        public string jsGetSelectedEffects() {
            return JsonConvert.SerializeObject(this.effects);
        }

        public string jsGetFilters() {
            // Throws (to the page) rather than returning null before the settings are loaded: null means none saved,
            // and the page would then save its empty list over the saved filters
            if (this.persistant == null) throw new InvalidOperationException("Settings not loaded yet");
            try {
                return this.getPersistantString("filters");
            } catch (System.Collections.Generic.KeyNotFoundException) {
                return null;
            }
        }

        public string jsGetFilterColumns() {
            Dictionary<string, ColumnInfo> columns;
            columns = Constants.FileNodesDefinition.columns.Union(Constants.MetadataDefinition.columns)
                .ToLookup(pair => pair.Key, pair => pair.Value)
                .ToDictionary(group => group.Key, group => group.First());
            return JsonConvert.SerializeObject(columns/*, Newtonsoft.Json.Formatting.Indented*/);
        }

        /// <summary>Years in the library with the number of photos, newest first: JSON [{"year":"2019","count":8412}, ...].</summary>
        public string jsGetYearCounts() {
            List<KeyValuePair<string, long>> counts;
            try {
                if (this.screensaver.fileNodes != null) counts = this.screensaver.fileNodes.yearCounts();
                else counts = FileDatabase.YearCountsFromFiles(FileDatabase.StorePath(false), FileDatabase.MetaPath(false));
            } catch (Exception e) {
                Debug.WriteLine("jsGetYearCounts " + e.Message);
                counts = new List<KeyValuePair<string, long>>();
            }
            return JsonConvert.SerializeObject(counts.Select(c => new { year = c.Key, count = c.Value }));
        }

        /// <summary>
        /// The summary on the Photos tab (#17): photos in the index, and how many <paramref name="filterSql"/> (the
        /// page's combined filter, empty when filters are off) shows. JSON {photos, shown} or {error}.
        /// </summary>
        public string jsGetIndexSummary(string filterSql) {
            try {
                var (photos, matching) = this.screensaver.fileNodes != null
                    ? this.screensaver.fileNodes.counts(filterSql)
                    : FileDatabase.CountsFromFiles(FileDatabase.StorePath(this.isImmich()), FileDatabase.MetaPath(this.isImmich()), filterSql);
                return JsonConvert.SerializeObject(new { photos, shown = matching });
            } catch (Exception e) {
                return JsonConvert.SerializeObject(new { error = e.Message });
            }
        }

        /// <summary>
        /// SQL for the quick filters (comma separated years and months, hide "1" to hide the selection instead of
        /// showing only it), ANDed with the custom filter lines. Empty when nothing restricts.
        /// </summary>
        /// <param name="onThisDay">"On this day": days before and after today, or empty when it is off.</param>
        public string jsQuickFilterSql(string years, string yearsHide, string months, string monthsHide, string custom, string onThisDay) {
            string sql = QuickFilterSql(years, yearsHide == "1" || yearsHide == "true", months, monthsHide == "1" || monthsHide == "true", custom);
            if (string.IsNullOrWhiteSpace(onThisDay)) return sql;
            return MetadataDates.WithOnThisDay(sql, int.TryParse(onThisDay, out int days) ? days : 2);
        }

        internal static string QuickFilterSql(string years, bool yearsHide, string months, bool monthsHide, string custom) {
            var parts = new List<string>();
            string y = MetadataDates.YearsSql((years ?? "").Split(','), yearsHide);
            string m = MetadataDates.MonthsSql((months ?? "").Split(','), monthsHide);
            if (y != null) parts.Add(y);
            if (m != null) parts.Add(m);
            if (!string.IsNullOrWhiteSpace(custom)) parts.Add(parts.Count == 0 ? custom.Trim() : "(" + custom.Trim() + ")");
            return string.Join(" AND ", parts);
        }

        public void jsOpenProgramAppDataFolder() {
            if (Utils.RunTaskScheduler(@"OpenInExplorer", "explorer.exe", "\"" + Constants.selectProgramAppDataFolder("") + "\"")) {
                //this.monitors[i].showInfoOnMonitor("Opened in Explorer Window", false, true);
            }
        }

        public void SetWebViewBodyClasses(WebView2SyncWrapper wrapper, Screensaver.Actions action, string additionalClasses = null) {
            if (wrapper == null || !wrapper.IsInitialized) return;

            string classes = additionalClasses ?? "";
            switch (action) {
                case Screensaver.Actions.Config: classes += " config"; break;
                case Screensaver.Actions.Screensaver: classes += " screensaver"; break;
                case Screensaver.Actions.Test: classes += " test"; break;
                case Screensaver.Actions.Slideshow: classes += " slideshow"; break;
            }

            // Add classes to body element
            var script = $@"
                (function() {{
                    var body = document.querySelector('body');
                    if (body) {{
                        body.className = body.className + ' {classes.Trim()}';
                    }}
                }})();
            ";

            // Not waited for: later calls still run after it (WebView2 keeps the order)
            wrapper.PostRaw(script);
        }

        /// <summary>
        /// Called with the settings (JSON object). Shows each saved setting in its control on the settings page, and
        /// returns [key, value, kind] for each control that has no saved setting, so its page default can be used.
        /// Same rules as the legacy loadPersistantConfig, which did this element by element through the IE DOM:
        /// checkboxes by id, radio groups by name, other inputs, selects and textareas by id.
        /// </summary>
        internal const string ApplySettingsToPageScript = @"(function(settings, decoded) {
    function has(key) { return key && Object.prototype.hasOwnProperty.call(settings, key) && settings[key] !== null; }
    function isTrue(v) { return v === true || /^(true|1)$/i.test(String(v)); }
    var defaults = [];
    // The filter editor's lines belong to the filters setting, not one setting per box; .noSetting aren't settings
    function editor(e) { return e.closest && (e.closest('#filterLines') || e.classList.contains('noSetting')); }
    document.querySelectorAll('input').forEach(function(e) {
        if (editor(e)) return;
        var type = (e.getAttribute('type') || '').toLowerCase();
        if (type === 'radio') {
            if (has(e.name)) { if (String(settings[e.name]) === e.value) e.checked = true; }
            else if (e.name && e.checked) defaults.push([e.name, e.value, 'radio']);
        } else if (type === 'checkbox') {
            if (has(e.id)) e.checked = isTrue(settings[e.id]);
            else if (e.id) defaults.push([e.id, e.checked, 'checkbox']);
        } else {
            if (has(e.id)) e.value = String(settings[e.id]);
            else if (e.id) defaults.push([e.id, e.value, 'input']);
        }
    });
    document.querySelectorAll('textarea').forEach(function(e) {
        if (has(e.id)) e.value = Object.prototype.hasOwnProperty.call(decoded, e.id) ? decoded[e.id] : String(settings[e.id]);
        else if (e.id) defaults.push([e.id, e.value, 'textarea']);
    });
    document.querySelectorAll('select').forEach(function(e) {
        if (editor(e)) return;
        if (has(e.id)) e.value = String(settings[e.id]);
        else if (e.id) defaults.push([e.id, e.value, 'select']);
    });
    return defaults;
})";

        /// <summary>
        /// Shows the loaded settings on the settings page and adds the page's defaults for settings never saved
        /// (legacy loadPersistantConfig did this whenever the page was loaded), then lets config.js finish
        /// (persistantConfigLoaded) and sets the body classes (config, multi, ...).
        /// </summary>
        private void applyPersistantToPage(int nrMonitors) {
            if (this.persistant == null || this.browser == null || !this.browser.IsInitialized) return;

            // initMonitors adds the per-monitor controls (#M2...) and connects the inputs to the settings, so changes
            // reach a running screensaver. loadPersistantConfig only calls it if the page was already loaded (not when
            // the settings were loaded first, e.g. pressing S in the screensaver), so call it here too, also with one
            // monitor. It only runs once per page load.
            this.browser.InvokeScript("initMonitors", Convert.ToString(Screen.AllScreens.Length));

            string pageDefaults = this.browser.ExecuteScript(ApplySettingsToPageScript + "(" +
                JsonConvert.SerializeObject(this.persistant) + ", " + JsonConvert.SerializeObject(htmlDecodedStrings(this.persistant)) + ")");
            mergePageDefaults(this.persistant, pageDefaults);

            string classes = null;
            if (nrMonitors > 1) classes += "multi ";
            if (this.screensaver.readOnly) classes += "readonly ";
            this.SetWebViewBodyClasses(this.browser, this.screensaver.action, classes);

            this.browser.InvokeScript("persistantConfigLoaded", Convert.ToString(Screen.AllScreens.Length));
        }

        /// <summary>Textareas show HTML-decoded text (legacy: Utils.HtmlDecode before setting a textarea's value).</summary>
        private static Dictionary<string, string> htmlDecodedStrings(Dictionary<string, object> settings) {
            var decoded = new Dictionary<string, string>();
            foreach (var setting in settings) {
                if (setting.Value is string s) decoded[setting.Key] = Utils.HtmlDecode(s);
            }
            return decoded;
        }

        /// <summary>
        /// Adds the defaults returned by ApplySettingsToPageScript (JSON [[key, value, kind], ...]) for settings that
        /// were never saved. Checkboxes become booleans; textarea text is HTML-decoded like the legacy code did.
        /// </summary>
        internal static void mergePageDefaults(IDictionary<string, object> settings, string pageDefaultsJson) {
            if (string.IsNullOrEmpty(pageDefaultsJson) || pageDefaultsJson == "null") return;
            var defaults = JsonConvert.DeserializeObject<List<List<object>>>(pageDefaultsJson);
            if (defaults == null) return;
            foreach (var d in defaults) {
                if (d == null || d.Count < 3 || d[0] == null) continue;
                string key = Convert.ToString(d[0]);
                if (settings.ContainsKey(key) && settings[key] != null) continue;
                switch (Convert.ToString(d[2])) {
                    case "checkbox":
                        settings[key] = Convert.ToBoolean(d[1]);
                        break;
                    case "textarea":
                        settings[key] = Utils.HtmlDecode(Convert.ToString(d[1]));
                        break;
                    default:
                        settings[key] = Convert.ToString(d[1]);
                        break;
                }
            }
        }

        /// <summary>
        /// Reads all rows of the Setting table into a dictionary. Separate from loadPersistantConfig
        /// so it can be tested without touching the user's real settings database.
        /// </summary>
        internal static Dictionary<string, object> readSettings(SqliteConnection connection) {
            var settings = new Dictionary<string, object>();
            using (var command = new SqliteCommand("SELECT key, value FROM Setting", connection)) {
                using (var reader = command.ExecuteReader()) {
                    while (reader.Read()) {
                        string key = reader.IsDBNull(0) ? null : reader.GetString(0);
                        if (string.IsNullOrEmpty(key)) {
                            Debug.WriteLine($"[Config] WARNING: Skipping row with null/empty key");
                            continue;
                        }

                        // Handle various value types
                        object value;
                        if (reader.IsDBNull(1)) {
                            value = null;
                        } else {
                            // Text values as string, anything else (integer/real/blob storage) as its own type
                            value = reader.GetValue(1);
                            if (!(value is string)) {
                                Debug.WriteLine($"[Config] Key '{key}' has non-string value type: {value?.GetType().Name ?? "null"}");
                            }
                        }

                        settings.Add(key, value);
                    }
                }
            }
            return settings;
        }

        /// <summary>
        /// Defaults of the per-monitor settings in config.html (#M1, cloned for each monitor by config.js).
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, string> MonitorSettingDefaults = new Dictionary<string, string> {
            { "showFilename", "true" },
            { "showQuickMetadata", "true" },
            { "showIndexProgress", "true" },
            { "clock", "none" },
            { "clockFormat", "HH:mm:ss" },
            { "display", MonitorDisplay.Photos },
        };

        /// <summary>
        /// Adds config.html's defaults for per-monitor settings that were never saved (e.g. a monitor added since the
        /// settings were last saved). The legacy app got these from the settings page, which it loaded hidden in every
        /// mode; outside Config mode the page is no longer loaded, so without them those monitors failed to read their settings.
        /// </summary>
        internal static void addMonitorDefaults(IDictionary<string, object> settings, int nrMonitors) {
            for (int m = 1; m <= nrMonitors; m++) {
                foreach (var setting in MonitorSettingDefaults) {
                    string key = setting.Key + "M" + m;
                    if (!settings.ContainsKey(key) || settings[key] == null) settings[key] = setting.Value;
                }
            }
        }

        static string pageDefaultsJson;

        /// <summary>Adds config.html's default for every setting never saved (see <see cref="PageDefaults"/>).</summary>
        internal static void addPageDefaults(IDictionary<string, object> settings) {
            try {
                if (pageDefaultsJson == null) {
                    string html = File.ReadAllText(Constants.getDataFolder(Constants.ConfigHtmlFile), System.Text.Encoding.Latin1); // the page is Windows-1252; ids and defaults are ASCII
                    pageDefaultsJson = JsonConvert.SerializeObject(PageDefaults.FromHtml(html));
                }
                mergePageDefaults(settings, pageDefaultsJson);
            } catch (Exception ex) {
                Debug.WriteLine($"[Config] addPageDefaults: {ex.Message}");
            }
        }

        public void loadPersistantConfig() {
            if (this.screensaver.monitors != null) this.loadPersistantConfig(this.screensaver.monitors.Length);
            else this.loadPersistantConfig(Screen.AllScreens.Length);
        }

        public void loadPersistantConfig(int nrMonitors) {
            #if (DEBUG)
                this.screensaver.debugLog.Add("loadPersistantConfig(" + nrMonitors + ")");
            #endif

            try {
                Debug.WriteLine($"[Config] loadPersistantConfig START - monitors: {nrMonitors}");

                // Connect to database
                Debug.WriteLine($"[Config] Connecting to database...");
                this.connectToDB();
                Debug.WriteLine($"[Config] Database connected: {this.dbConnector?.connection?.State}");

                // Load settings from SQLite database using raw SQL
                Debug.WriteLine($"[Config] Loading settings from database...");
                this.persistant = readSettings(this.dbConnector.connection);
                Debug.WriteLine($"[Config] Loaded {this.persistant.Count} settings from database");

                if (!this.persistant.ContainsKey("filterNrLines")) this.persistant["filterNrLines"] = 0;
                MediaFormats.UpgradeExtensionSettings(this.persistant);
                SlideHistory.UpgradeHistorySettings(this.persistant);
                QuickMetadataItems.UpgradeSettings(this.persistant); // before the page defaults: keeps a custom template
                OnScreenLayout.UpgradeSettings(this.persistant);
                addMonitorDefaults(this.persistant, Math.Max(nrMonitors, Screen.AllScreens.Length));
                addPageDefaults(this.persistant);

                // Only call browser methods if browser is initialized (Config mode)
                if (this.browser != null && this.browser.IsInitialized) {
                    Debug.WriteLine($"[Config] Calling initMonitors script...");
                    this.browser.InvokeScript("initMonitors", Convert.ToString(Screen.AllScreens.Length));
                    Debug.WriteLine($"[Config] initMonitors script called");
                } else {
                    Debug.WriteLine($"[Config] Browser not initialized, skipping initMonitors script call");
                }

                if (!this.persistant.ContainsKey("folders") || this.persistant["folders"] == null || this.getPersistantString("folders").Trim().Length == 0) {
                    string path = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) + Environment.NewLine + 
                                                            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                    if (!this.persistant.ContainsKey("folders")) {
                        this.persistant.Add("folders", path);
                    } else {
                        this.persistant["folders"] = path;
                    }
                }

                Debug.WriteLine($"[Config] loadPersistantConfig COMPLETE - Total keys: {this.persistant.Count}");
                Debug.WriteLine($"[Config] Available keys: {string.Join(", ", this.persistant.Keys.Take(20))}");

                // Continue with remaining initialization
                if (!this.persistant.ContainsKey("rawFolder") || this.persistant["rawFolder"] == null || Convert.ToString(this.persistant["rawFolder"]).Trim().Length == 0) {
                    string path = Path.Combine(Constants.getLocalAppDataFolder(), Constants.RawCacheFolder);

                    if (!this.persistant.ContainsKey("rawFolder")) {
                        this.persistant.Add("rawFolder", path);
                    } else {
                        this.persistant["rawFolder"] = path;
                    }
                }

                if (this.persistant.ContainsKey("effects") && this.persistant["effects"] != null && Convert.ToString(this.persistant["effects"]) != "null" && Convert.ToString(this.persistant["effects"]).Trim().Length > 0) {
                    this.effects = JsonConvert.DeserializeObject<jsonFolder>(Convert.ToString(this.persistant["effects"]));
                } else {
                    this.effects = new jsonFolder();
                }
                this.mergeDefaultEffects();
            }
            catch (Exception ex) {
                Debug.WriteLine($"[Config] loadPersistantConfig ERROR: {ex.GetType().Name}: {ex.Message}");
                Debug.WriteLine($"[Config] Stack trace: {ex.StackTrace}");
                if (ex.InnerException != null) {
                    Debug.WriteLine($"[Config] Inner exception: {ex.InnerException.Message}");
                }

                // Write to crash log
                try {
                    string logPath = Path.Combine(Constants.selectProgramAppDataFolder(""), "crash.log");
                    File.AppendAllText(logPath, $"\n\n=== {DateTime.Now} - Config Load Error ===\n{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n");
                } catch { }

                throw;
            }
        }

        public string jsonAllPersistant() {
            if (this.persistant != null) {
                return JsonConvert.SerializeObject(this.persistant, Newtonsoft.Json.Formatting.Indented);
            }
            return null;
        }

        public bool savePersistantConfig() {
            // Only ask the settings page for its filters if it is loaded (it is not in screensaver mode);
            // otherwise the saved filters would be overwritten with an empty value.
            string filtersJson = null;
            if (this.browser != null && this.browser.IsInitialized) {
                filtersJson = Convert.ToString(this.browser.InvokeScript("getJsonFilters"));
            }
            return this.savePersistantConfig(filtersJson);
        }

        /// <param name="filtersJson">Filters from config.js getJsonFilters(); null keeps the current value.</param>
        public bool savePersistantConfig(string filtersJson) {
            if (this.persistant != null) {
                this.persistant["effects"] = JsonConvert.SerializeObject(this.effects);
                if (filtersJson != null) this.persistant["filters"] = filtersJson;
                if (this.screensaver.action != Screensaver.Actions.Config) {
                    for (int i = 0; i < this.screensaver.monitors.Length; i++) {
                        this.persistant[this.screensaver.fileNodes.sourceKey("historyM") + (this.screensaver.monitors[i].screenNumber - 1)] = JsonConvert.SerializeObject(this.screensaver.monitors[i].historyLastEntries(Convert.ToInt32(this.getPersistant("rememberLast"))));
                        this.persistant[this.screensaver.fileNodes.sourceKey("historyOffsetM") + (this.screensaver.monitors[i].screenNumber - 1)] = Convert.ToString(this.screensaver.monitors[i].offset);
                    }
                }

                this.connectToDB();
                SqliteTransaction transaction = null;
                try {
                    transaction = this.dbConnector.connection.BeginTransaction();
                } catch (SqliteException se) {
                    this.screensaver.showInfoOnMonitors("Error: " + se.Message, true);
                    return false;
                }
                foreach (var p in this.persistant) {
                    SqliteCommand insertSQL = new SqliteCommand("INSERT OR REPLACE INTO Setting (key, value) VALUES (@key, @value);", this.dbConnector.connection);
                    insertSQL.Transaction = transaction;
                    insertSQL.Parameters.AddWithValue("@key", p.Key);
                    insertSQL.Parameters.AddWithValue("@value", SqliteCompat.ToDb(p.Value));
                    insertSQL.ExecuteNonQuery();
                }
                transaction.Commit();
            }
            return true;
        }
 
        public void Message(string Text) {
            MessageBox.Show(Text);
        }

        public WebView2ElementCollection GetElementsByTagName(string name) {
            return browser.GetElementsByTagName(name);
        }

        /****
         * Called from config.js
         ****/
        public void jsApplyFilter(string filter) {
            if (this.screensaver.fileNodes != null) {
                try { 
                    this.screensaver.fileNodes.setFilterSQL(filter);
                } catch (SqliteException e) {
                    this.clearFilter();
                    this.setDomValue("useFilter", "false");
                    MessageBox.Show(e.Message + Environment.NewLine + "Correct fault and re-apply filter", "Filter fault", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        /// <summary>
        /// "Reset photo index" (Media tab, #16): empties the photo index and metadata; settings, filters and history
        /// stay. Over a running slideshow the folders are scanned again straight away; from the settings window alone
        /// the index is rebuilt the next time the screensaver starts. Returns the message to show.
        /// </summary>
        public string jsResetIndex(string jsDummy) {
            if (this.screensaver.readOnly) {
                return "Another copy of Random Photo Screensaver is running (the screensaver or another settings window). Close it, then reset the photo index.";
            }
            try {
                if (this.screensaver.fileNodes != null) {
                    this.screensaver.fileNodes.resetIndex();
                    return this.screensaver.fileNodes.immich != null ? "The photo index is being emptied and read from Immich again in the background."
                        : "The photo index is being emptied. The folders are scanned and the photos' metadata read again in the background.";
                }
                FileDatabase.ResetIndexFiles(this.isImmich());
                return "The photo index was emptied. It is rebuilt the next time the screensaver starts.";
            } catch (Exception e) {
                return "The photo index couldn't be reset: " + e.Message;
            }
        }

        public void jsClearFilter(string jsDummy) {
            this.clearFilter();
            this.setDomValue("useFilter", "false");
        }

        public void clearFilter() {
            if (this.screensaver.fileNodes != null) this.screensaver.fileNodes.clearFilter();
        }

        public bool resetWallpaper() {
            Wallpaper wallpaper = new Wallpaper(this.screensaver);
            wallpaper.resetDefaultWallpaper();
            return true;
        }

        /****
         * Called from config.js
         * dumdum variable is used to avoid calling the function when testing with
         * if (typeof(window.external.getInitialFoldersJSON) !== "undefined") in JavaScript
         ****/
        public string getInitialFoldersJSON(bool dumdum) {
            List<jsonFolder> folders = new List<jsonFolder>();
            //MessageBox.Show("getInitialFoldersJSON()");
            //            folders.Add(new jsonFolder());
            //          folders.Add(new jsonFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)));
            /*
                        jsonFolder network = new jsonFolder("Network");
                        network.key = "\\";
                        folders.Add(network);
                        DirectoryEntry root = new DirectoryEntry("WinNT:");
                        foreach (DirectoryEntry networkComputers in root.Children) {
                            foreach (DirectoryEntry networkComputer in networkComputers.Children) {
                                if (networkComputer.Name != "Schema") {
                                    jsonFolder networked = new jsonFolder(networkComputer.Name);
                                    networked.lazy = true;
                                    network.children.Add(networked);

                                    try {
                                        ManagementObjectSearcher searcher =
                                            new ManagementObjectSearcher("root\\CIMV2",
                                            "SELECT * FROM Win32_Share");

                                        foreach (ManagementObject queryObj in searcher.Get()) {
                                            Debug.WriteLine("-----------------------------------");
                                            Debug.WriteLine("Win32_Share instance");
                                            Debug.WriteLine("-----------------------------------");
                                            Debug.WriteLine("Name: {0}", queryObj["Name"]);
                                        }
                                    } catch (ManagementException e) {
                                        MessageBox.Show("An error occurred while querying for WMI data: " + e.Message);
                                    }
                                    //textBox1.Text += computer.Name + "\r\n";
                                }
                            }
                        }
                        */
            jsonFolder computer = new jsonFolder("Computer");
            computer.expanded = true;
            folders.Add(computer);
            DriveInfo[] info = DriveInfo.GetDrives();

            foreach (DriveInfo di in info) {
                string drive = "(" + di.Name.Replace("\\", "") + ")";
                jsonFolder f = new jsonFolder(drive);
                f.lazy = true;
                f.key = di.Name;

                string extraInfo = "";
                if (di.IsReady) {
                    extraInfo += di.VolumeLabel + " ";
                } else {
                    f.unselectable = true;
                    f.extraClasses = "dim";
                }
                switch (di.DriveType) {
                    case DriveType.Removable:
                        if (extraInfo == "") extraInfo += "Removable Disk ";
                        break;
                    case DriveType.Network:
                        // Mapped drive: show where it points (#18)
                        string unc = NetworkFolders.MappedDrivePath(di.Name);
                        if (unc != null) f.title += " " + unc;
                        break;
                }
                if (extraInfo != "") f.title = extraInfo + f.title;
                computer.children.Add(f);
            }

            if (this.persistant == null || this.getPersistant("folders") == null) {
                this.loadPersistantConfig();
            }

            // One "Network" branch for all network folders (#18; it used to get one per folder)
            jsonFolder network = null;
            var loadedFolders = new HashSet<jsonFolder>();
            foreach (string folder in Convert.ToString(this.getPersistant("folders")).Split(new string[] { Environment.NewLine, "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)) {
                if (folder.StartsWith("\\\\")) {
                    string[] parts = folder.Split(new string[] { "\\" }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0) continue;
                    if (network == null) {
                        network = new jsonFolder("Network");
                        network.expanded = true;
                        folders.Add(network);
                    }
                    jsonFolder node = network;
                    for (int i = 0; i < parts.Length; i++) {
                        jsonFolder newNode = node.hasChild(parts[i].ToLower());
                        if (newNode == null) {
                            newNode = new jsonFolder(parts[i]);
                            node.children.Add(newNode);
                        }
                        if (i == parts.Length - 1) {
                            newNode.selected = true;
                            newNode.lazy = newNode.children.Count == 0; // its subfolders are listed when opened
                            if (node.hasChild("dummy") == null) {
                                // Keeps the parent from counting as selected when this is its only child
                                jsonFolder dummy = new jsonFolder("dummy");
                                dummy.selected = false;
                                dummy.extraClasses = "hidden";
                                node.children.Add(dummy);
                            }
                        }
                        node = newNode;
                    }
                } else {
                    jsonFolder node = computer;
                    string basePath = "";
                    string[] parts = folder.Split(new string[] { "\\" }, StringSplitOptions.RemoveEmptyEntries);

                    int i = 0;
                    jsonFolder parent = null;
                    while (i < parts.Length) {
                        string key = parts[i].ToLower();
                        if (key.IndexOf(':') > -1) key = key.ToUpper() + "\\";
                        parent = node;
                        jsonFolder newNode = node.hasChild(key);

                        if (newNode == null) {
                            // Add children if not found (once per folder: later saved folders may pass through it too)
                            if (loadedFolders.Add(node)) node.children.AddRange(this.getFolder(basePath));
                            newNode = node.hasChild(key);
                            if (newNode == null) {
                                // Not listed: a hidden folder (such as AppData) or one that isn't there right now.
                                // Show it anyway, or it would drop out of the folders setting as soon as the list is
                                // rebuilt from the tree.
                                newNode = new jsonFolder(key.EndsWith("\\") ? key : parts[i]);
                                newNode.key = key;
                                newNode.lazy = true;
                                node.children.Add(newNode);
                            }
                            node = newNode;
                        } else {
                            node = newNode;
                        }
                        //node.expanded = true;
                        node.selected = true;
                        basePath += parts[i] + "\\";
                        i++;
                    }
                    if (node != null) node.selected = true;
                    if (parent != null && parent != computer && parent.hasChild("dummy") == null) {
                        // Keeps the parent from counting as selected when this is its only subfolder (the folder
                        // would be saved as its parent once the list is rebuilt from the tree)
                        jsonFolder dummy = new jsonFolder("dummy");
                        dummy.extraClasses = "hidden";
                        parent.children.Add(dummy);
                    }
                }
            }
            return JsonConvert.SerializeObject(folders);

        }

        public List<jsonFolder> getFolder(string folder) {
            List<jsonFolder> children = new List<jsonFolder>();
            bool network = NetworkFolders.IsNetworkPath(folder);
            string[] dirs;
            if (network) {
                // A server that is asleep or gone mustn't hang the settings window
                dirs = NetworkFolders.GetDirectories(folder, NetworkFolders.DefaultTimeout) ?? new string[0];
            } else {
                if (!Directory.Exists(folder)) return children;
                dirs = Directory.GetDirectories(folder);
            }
            foreach (string dir in dirs) {
                try {
                    FileInfo fi = new FileInfo(dir);
                    if ((fi.Attributes & FileAttributes.Hidden) != FileAttributes.Hidden) {
                        jsonFolder d = new jsonFolder(fi.Name.ToLower());
                        // Over the network, looking inside every subfolder is slow: offer to open each one
                        d.lazy = network || (Directory.GetDirectories(dir).Length > 0);
                        children.Add(d);
                    }
                } catch (Exception e) {
                    Debug.WriteLine("getFolder " + e.Message);
                    // No access
                }
            }
            return children;
        }

        public string getFolderJSON(string folder) {
            return JsonConvert.SerializeObject(this.getFolder(folder));
        }

        public string getEffectsJSON() {
            return JsonConvert.SerializeObject(this.effects);

        }

        /// <summary>
        /// Adds transitions from data\js\effects.json that the saved list doesn't have yet (unticked unless
        /// effects.json ticks them), so a fresh install gets the default list and an upgrade sees new transitions
        /// while keeping the user's choices. The original app did this on every load.
        /// </summary>
        private void mergeDefaultEffects() {
            try {
                string jsonPath = Constants.getDataFolder(Constants.EffectsJsonFile);
                if (!File.Exists(jsonPath)) return;
                var serializerSettings = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };
                jsonFolder defaults = JsonConvert.DeserializeObject<jsonFolder>(File.ReadAllText(jsonPath), serializerSettings);
                if (defaults == null || defaults.children == null) return;
                if (this.effects == null) this.effects = new jsonFolder();
                if (this.effects.children == null) this.effects.children = new List<jsonFolder>();
                this.effects.mergeChildren(defaults);
            } catch (Exception ex) {
                Debug.WriteLine($"[Config] mergeDefaultEffects: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>jQuery UI easing names offered on the settings page ("random" picks one of them per photo).</summary>
        internal static readonly string[] TransitionEasings = {
            "swing", "linear", "easeOutQuad", "easeOutCubic", "easeOutExpo", "easeInOutSine", "easeOutBack", "easeOutElastic", "easeOutBounce"
        };

        private static readonly Random easingRandom = new Random();

        internal static string resolveEasing(string setting) {
            if (string.Equals(setting, "random", StringComparison.OrdinalIgnoreCase)) {
                lock (easingRandom) return TransitionEasings[easingRandom.Next(TransitionEasings.Length)];
            }
            foreach (string easing in TransitionEasings) {
                if (string.Equals(easing, setting, StringComparison.Ordinal)) return easing;
            }
            return "swing";
        }

        public string getRandomEffect() {
            string json = null;
            if (this.getPersistantBool("useTransitions") && this.effects != null) {
                jsonFolder effect = jsonFolder.getRandomSelected(this.effects.children);
                jsonFolder direction = null;
                if (effect == null) {
                    json = "{\"effect\":\"fade\", \"duration\":100}";
                } else {
                    json += "{\"effect\":\"" + effect.key + "\"";
                    if (effect.children.Count > 0) {
                        direction = jsonFolder.getRandomSelected(effect.children);
                        if (direction != null) json += ", \"direction\":\"" + direction.title.ToLower() + "\"";
                    }
                    if (effect.key == "explode") json += ", \"pieces\":16";
                    string easing = this.hasPersistantKey("transitionEasing") ? this.getPersistantString("transitionEasing") : null;
                    json += ", \"easing\":\"" + resolveEasing(easing) + "\"";
                    json += ", \"duration\":1000}";
                }
            }
            return json;
        }

        public string InvokeScriptOnMonitor(int monitor, string script, string parameters) {
            string s = null;
            if (this.screensaver.monitors != null) for (int i = 0; i < this.screensaver.monitors.Length; i++) {
                if (monitor == Screensaver.CM_ALL || monitor == i) {
                    s += Convert.ToString(this.screensaver.monitors[i].InvokeScript(script, parameters.Split(';')));
                }
            }
            return s;
        }

        private WebView2Element getElementById(string id) {
            try {
                return browser.GetElementById(id);
            } catch (Exception e) {
                Debug.WriteLine("getElementById" + e.Message);
                return null;
            }
        }

        /***
         * This function assumes that <div id="#name#"> encapsulates
         *  <input type="radio" name="#name# value=...> lines
         ***/
        private string getDomRadioValue(string id) {
            return browser.GetRadioValue(id);
        }

        private bool getDomCheckboxValue(string id) {
            return browser.GetElementChecked(id);
        }

        public bool persistantLoaded() {
            return this.persistant != null;
        }

        public bool hasPersistantKey(string key) {
            return this.persistant.ContainsKey(key);
        }

        public void setPersistant(string key, object value) {
            this.setPersistant(key, value, true);
        }

        public void setPersistant(string key, object value, bool updateDom) {
            if (key == null) {
                this.screensaver.showInfoOnMonitors("Invalid configuration key: null", true);
            } else { 
                this.persistant[key] = value;
                // Only update DOM if browser is initialized (Config mode)
                if (updateDom && this.browser != null && this.browser.IsInitialized) {
                    this.setDomValue(key, Convert.ToString(value));
                }
            }
        }

        public object getPersistant(string key) {
            if (this.persistant == null) {
                var ex = new KeyNotFoundException($"Configuration not loaded yet. Attempted to access key: '{key}'");
                System.Diagnostics.Debug.WriteLine($"[Config] getPersistant KeyNotFoundException: {ex.Message}");
                throw ex;
            }
            if (!this.persistant.ContainsKey(key)) {
                var ex = new KeyNotFoundException($"Configuration key not found: '{key}'. Available keys: {string.Join(", ", this.persistant.Keys.Take(10))}");
                System.Diagnostics.Debug.WriteLine($"[Config] getPersistant KeyNotFoundException: {ex.Message}");
                throw ex;
            }
            return persistant[key];
        }

        public bool getPersistantBool(string key) {
            if (this.persistant == null) {
                var ex = new KeyNotFoundException($"Configuration not loaded yet. Attempted to access key: '{key}'");
                System.Diagnostics.Debug.WriteLine($"[Config] getPersistantBool KeyNotFoundException: {ex.Message}");
                throw ex;
            }
            if (!this.persistant.ContainsKey(key)) {
                var ex = new KeyNotFoundException($"Configuration key not found: '{key}'. Available keys: {string.Join(", ", this.persistant.Keys.Take(10))}");
                System.Diagnostics.Debug.WriteLine($"[Config] getPersistantBool KeyNotFoundException: {ex.Message}");
                throw ex;
            }
            if (this.persistant[key].GetType() == typeof(bool)) {
                return (bool)this.persistant[key];
            }
            switch (Convert.ToString(this.persistant[key])) {
                case "True": case "true": case "1": 
                    return true; 
                case "False": case "false": case "0": 
                    return false;
            }
            throw new Exception("Can't cast keys '" + key + "' value " + this.persistant[key] + key + " to boolean");
        }

        public string getPersistantString(string key) {
            return Convert.ToString(this.getPersistant(key));
        }

        public bool syncMonitors() {
            if (this.persistant == null) return false;
            return this.getPersistantBool("syncScreens");
        }

        public Config.Order changeOrder() {
            if (this.getOrder() == Config.Order.Random) {
                //this.checkCheckbox("orderSequential");
                this.setPersistant("order", Config.Order.Sequential);
                return Config.Order.Sequential;
            } else {
                //this.checkCheckbox("orderRandom");
                this.setPersistant("order", Config.Order.Random);
                return Config.Order.Random;
            }
//            return null;
        }

        public Config.Order getOrder() {
            if (this.getPersistant("order").GetType() == typeof(string)) {
                switch (this.getPersistantString("order")) {
                    case "random": case "1":
                        return Config.Order.Random;
                    default:
                        return Config.Order.Sequential;
                }
            } else {
                if ((Config.Order)Enum.Parse(typeof(Config.Order), this.getPersistantString("order")) == Config.Order.Random) return Config.Order.Random;
                else return Config.Order.Sequential;
            }
        }

        /// <summary>"(.NET 10.0.1, WebView2 143.0.3650.80, x64)" for the Credits tab</summary>
        private static string getRuntimeDescription() {
            string webView2;
            try {
                webView2 = CoreWebView2Environment.GetAvailableBrowserVersionString() ?? "not found";
            } catch (Exception) {
                webView2 = "not found";
            }
            return $"(.NET {Environment.Version}, WebView2 {webView2}, {(Environment.Is64BitProcess ? "x64" : "x86")})";
        }

        /// <summary>Shows a tab of the settings page ("shortcuts", "media", ...); runs without waiting for the page.</summary>
        public void showTab(string name) {
            if (this.configInitialised) {
                this.browser.PostScript("openTab", name);
            } else {
                // The page loads when this window is first shown (in the slideshow: by this key); open the tab once it has
                this.pendingTab = name;
            }
        }

        private string pendingTab;

        public void setInnerHTML(string id, string html) {
            WebView2Element he = this.getElementById(id);
            if (he != null) {
                he.InnerHtml = html;
            }
        }

        public void setDomValue(string id, string value) {
            WebView2Element he = this.getElementById(id);
            if (he != null) {
                switch (he.TagName.ToLower()) {
                    case "textarea":
                        he.InnerHtml = Utils.HtmlDecode(value);
                    break;
                    default:
                        switch (he.GetAttribute("type").ToLower()) {
                            case "radio":
                                //he.SetAttribute("value", value);
                                if (value == "checked" || value == he.GetAttribute("value").ToLower()) {
                                    he.SetAttribute("checked", "true");
                                } else {
                                    he.SetAttribute("checked", "");
                                }
                            break;                            
                            case "checkbox":
                                if (value == "false") {
                                    he.SetAttribute("checked", "");
                                } else {
                                    he.SetAttribute("checked", "true");
                                }
                            break;
                            default:
                                he.SetAttribute("value", value);
                            break;
                        }
                    break;
                }
            }
        }

        public string getDomValue(string id) {
            WebView2Element he = this.getElementById(id);
            if (he == null) return null;
            try {
                switch (he.TagName.ToLower()) {
                    case "textarea":
                        return Utils.HtmlDecode(he.InnerHtml);
                        //return he.InnerHtml;
                    default:
                        return he.GetAttribute("value");
                }
            } catch (System.Runtime.InteropServices.COMException) {
                //this.screensaver.showInfoOnMonitors("Error getPersistant(" + id + ")\n" + Convert.ToString(co.Message));
                return null;
            }
        }


        public void Config_FormClosing(object sender, FormClosingEventArgs e) {
            if (screensaver.action == Screensaver.Actions.Config) {
                this.savePersistantConfig();
                Application.Exit();
            } else if (!this.screensaver.applicationClosing) {
                if (!this.syncMonitors()) {
                    // restart timer in-case sync option has changed.
                    for (int i = 1; i < this.screensaver.monitors.Length; i++) {
                        this.screensaver.monitors[i].timer.Start();
                    }
                }
                //Console.Beep();
                this.Hide();
                e.Cancel = true;
            } 
        }

        private void WebView_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e) {
            // WebView2 holds back its callbacks while one of its event handlers is running, so the synchronous
            // browser calls in onPageLoaded would deadlock here. Run them right after this handler returns.
            bool isSuccess = e.IsSuccess;
            var webErrorStatus = e.WebErrorStatus;
            this.BeginInvoke(new Action(() => this.onPageLoaded(isSuccess, webErrorStatus)));
        }

        private void onPageLoaded(bool isSuccess, CoreWebView2WebErrorStatus webErrorStatus) {
            if (!isSuccess) {
                Debug.WriteLine($"[Config] Navigation failed: {webErrorStatus}");
                return;
            }

            Debug.WriteLine($"[Config] WebView_NavigationCompleted - Action: {this.screensaver.action}");

            // window.external is installed before the page's scripts run (see Config_Load)

            // /w no longer loads this page (see Screensaver.Main); kept in case the page is loaded in that mode
            if (this.screensaver.action == Screensaver.Actions.Wallpaper) {
                Debug.WriteLine($"[Config] Wallpaper action - calling initForScreensaverAndWallpaper");
                this.screensaver.initForScreensaverAndWallpaper();
                Wallpaper wallpaper = new Wallpaper(this.screensaver);
                wallpaper.generateWallpaper();
                Application.Exit();
            } else {
                Debug.WriteLine($"[Config] Non-wallpaper action - initializing monitors and config");

                // Load config before initializing monitors (needed for backgroundColour and other settings)
                if (!this.persistantLoaded()) {
                    Debug.WriteLine($"[Config] Config not loaded yet, loading now...");
                    this.loadPersistantConfig();
                } else {
                    Debug.WriteLine($"[Config] Config already loaded");
                }

                if (!this.configInitialised) {
                    this.applyPersistantToPage(this.screensaver.monitors != null ? this.screensaver.monitors.Length : Screen.AllScreens.Length);
                }

                this.screensaver.initializeMonitors();

                if (!this.configInitialised) {
                    this.setInnerHTML("version", Constants.getNiceVersion());
                    this.setInnerHTML("creditsVersion", Constants.AppVersion.ToString());
                    this.setInnerHTML("creditsRuntime", WebUtility.HtmlEncode(getRuntimeDescription()));
                    // Removed versionIE display (IE-specific)
                    this.browser.InvokeScript("initFancyTreeFolder");
                    this.browser.InvokeScript("initFancyTreeTransitions");
                    this.configInitialised = true;
                }
                if (this.pendingTab != null) {
                    this.browser.PostScript("openTab", this.pendingTab);
                    this.pendingTab = null;
                }
            }

            Debug.WriteLine($"[Config] WebView_NavigationCompleted COMPLETE");
        }

        private void setCurrentTrackChanges() {
            List<string> keys = new List<string>(this.trackChanges.Keys);
            for (int i = 0; i < keys.Count; i++) {
                this.trackChanges[keys[i]] = this.getPersistant(keys[i]);
            }
        }

        private bool checkTrackChangesChanged() {
            List<string> keys = new List<string>(this.trackChanges.Keys);
            for (int i = 0; i < keys.Count; i++) {
                if (this.trackChanges[keys[i]] != this.getPersistant(keys[i])) return true;
            }
            return false;
        }
            
        // Update check: this fork's GitHub Releases over HTTPS (see UpdateChecker). Installers are only run
        // once their SHA-256 matches; a release without a checksum is offered as a link to its page.

        /// <summary>Newer release found by the last check; null if none</summary>
        public UpdateRelease availableUpdate { get; private set; }

        /// <summary>Path of the downloaded installer if it is there and still matches its SHA-256, else null</summary>
        public string verifiedUpdatePath() {
            if (this.availableUpdate == null || !this.availableUpdate.CanVerify) return null;
            string path = this.updateFilePath(this.availableUpdate);
            return UpdateChecker.VerifySha256(path, this.availableUpdate.Sha256) ? path : null;
        }

        private string updateFilePath(UpdateRelease release) {
            return Path.Combine(Constants.getUpdateFolder(), release.AssetName);
        }

        private string updateClickOrKey() {
            if (this.getPersistantString("mouseSensitivity") == "none" || this.screensaver.action == Screensaver.Actions.Config) return "Click to install now";
            return "Press 'U' key to update";
        }

        public void installUpdate() {
            string path = this.verifiedUpdatePath();
            if (path == null) {
                this.showUpdateInfo("Nothing to install");
                return;
            }
            try {
                // An .msi is not an executable: start it through Windows Installer
                if (Path.GetExtension(path).Equals(".msi", StringComparison.OrdinalIgnoreCase)) {
                    Utils.RunTaskScheduler(@"Run" + AppSettings.Abbr + "Update", "msiexec.exe", "/i \"" + path + "\"");
                } else {
                    Utils.RunTaskScheduler(@"Run" + AppSettings.Abbr + "Update", path, null);
                }
                this.screensaver.OnExit();
                this.showUpdateInfo("Running installer");
            } catch (System.ComponentModel.Win32Exception we) {
                this.screensaver.showInfoOnMonitors(AppSettings.Abbr + " update cancelled" + Environment.NewLine + we.Message, true, true);
                this.screensaver.showUpdateInfo(AppSettings.Abbr + " " + this.availableUpdate.Version + " downloaded<br/><a class='exit external' target='_blank' href='" + new Uri(path).AbsoluteUri + "'>" + this.updateClickOrKey() + "</a>.");
                this.screensaver.resetMouseMove();
            }
        }

        private void downloadProgressChanged(int percent) {
            if (!this.downloadProgress.IsRunning) this.downloadProgress.Start();
            if (this.downloadProgress.ElapsedMilliseconds > 250 || percent == 100) {
                if (this.screensaver.action != Screensaver.Actions.Config && this.screensaver.monitors != null) {
                    this.screensaver.monitors[0].downloadProgressIndicator(percent);
                }
                this.downloadProgress.Restart();
            }
        }

        private void updateDownloaded(UpdateRelease release) {
            if (this.updateSetting("checkUpdates", "download") == "yes") {
                this.installUpdate();
                return;
            }
            string path = this.updateFilePath(release);
            string message = AppSettings.Abbr + " " + release.Version + " downloaded<br/><a class='exit external' target='_blank' href='" + new Uri(path).AbsoluteUri + "'>" + this.updateClickOrKey() + "</a>";
            if (this.updateClickOrKey() != "Click to install now") message += "<div class='small'>(Ctrl + U to ignore this update)</div>";
            this.screensaver.showUpdateInfo(message);
        }

        public void showUpdateInfo(string info) {
            // The settings page is only loaded when the settings window has been shown
            WebView2Element he = this.browser.IsInitialized ? this.browser.GetElementById("update") : null;
            if (he != null) he.InnerHtml = info.Replace("<br/>", " ");
            if (this.screensaver.action != Screensaver.Actions.Config) {
                this.screensaver.showUpdateInfo(info);
            }
        }

        private bool updateCheckRunning = false;

        // Settings the user never saved fall back to config.html's defaults
        private string updateSetting(string key, string pageDefault) {
            return this.persistant != null && this.persistant.ContainsKey(key) ? this.getPersistantString(key) : pageDefault;
        }

        private bool updateSettingBool(string key) {
            return this.persistant != null && this.persistant.ContainsKey(key) && this.getPersistantBool(key);
        }

        /// <summary>
        /// Checks GitHub for a newer release, then downloads it (and installs it, for "yes") or shows a link,
        /// depending on the checkUpdates setting. <paramref name="manual"/> (U key) checks even when automatic
        /// checks are off, and reports when everything is up to date or the check failed.
        /// </summary>
        public async void checkForUpdates(bool manual) {
            if (this.updateCheckRunning) return;
            this.updateCheckRunning = true;
            UpdateRelease release = null;
            try {
                string mode = this.updateSetting("checkUpdates", "download");
                bool downloadUpdates = mode == "yes" || mode == "download";
                bool includeBeta = this.updateSettingBool("betaVersion");
                release = await UpdateChecker.GetLatestReleaseAsync(AppSettings.UpdateRepository, includeBeta);

                Version ignore = null;
                if (this.updateSettingBool("ignoreUpdate")) ignore = UpdateChecker.ParseVersion(this.updateSetting("ignoreVersion", ""));
                // A manual check (U) still offers an ignored version
                if (manual) ignore = null;

                if (release == null || !UpdateChecker.IsNewer(this.screensaver.version, release.Version, ignore, includeBeta)) {
                    this.newVersionAvailable = false;
                    this.availableUpdate = null;
                    if (manual || this.screensaver.showUpdateStatus) this.screensaver.showAllUpToDate();
                    return;
                }
                this.newVersionAvailable = true;
                this.availableUpdate = release;

                if (downloadUpdates && release.CanVerify) {
                    string path = this.updateFilePath(release);
                    if (!UpdateChecker.VerifySha256(path, release.Sha256)) {
                        this.showUpdateInfo("<div class='downloadProgress'><div class='downloadLabel'>Downloading update: " + release.Version + "</div><div class='downloadProgress' style='width: 0%'></div>");
                        // Progress<T> reports on the UI thread
                        await UpdateChecker.DownloadAsync(release, path, new Progress<int>(this.downloadProgressChanged));
                    }
                    this.updateDownloaded(release);
                } else {
                    string message = "Update available<br/><a class='exit external' target='_blank' href='" + release.PageUrl + "'>Download " + AppSettings.Abbr + " " + release.Version + "</a>";
                    if (this.screensaver.action != Screensaver.Actions.Config) message += "<div class='small'>(U opens the download page, Ctrl + U ignores this update)</div>";
                    this.showUpdateInfo(message);
                }
            } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
                Debug.WriteLine("[Config] Update check failed: " + ex);
                if (manual || this.screensaver.showUpdateStatus) {
                    try {
                        string what = release != null && this.newVersionAvailable ? "Download " + release.Version + " failed" : "Update check failed";
                        this.screensaver.showInfoOnMonitors(what + Environment.NewLine + ex.Message, true, true);
                    } catch (Exception) { }
                }
            } finally {
                this.updateCheckRunning = false;
            }
        }

        public void timerCheckUpdates_Tick(object sender, EventArgs e) {
            this.timerCheckUpdates.Enabled = false;

            if (this.persistant == null) {
                // Settings not loaded yet: try again in a bit
                this.timerCheckUpdates.Interval *= 2;
                this.timerCheckUpdates.Enabled = true;
                return;
            }
            if (this.updateSetting("checkUpdates", "download") != "no") this.checkForUpdates(false);
        }

        private void Config_VisibleChanged(object sender, EventArgs e) {
            if (this.Visible && this.screensaver.action != Screensaver.Actions.Config) {
                this.setCurrentTrackChanges();
            } else if (this.screensaver.action != Screensaver.Actions.Config) {
                // Hiding
                if (this.checkTrackChangesChanged()) {
                    if (this.trackChanges["ignoreHiddenFiles"] != this.getPersistant("ignoreHiddenFiles") || this.trackChanges["ignoreHiddenFolders"] != this.getPersistant("ignoreHiddenFolders")) {
                        // Empties the index on the scan's thread once the current scan has stopped, then scans again
                        try {
                            this.screensaver.fileNodes.resetIndex();
                            this.screensaver.showInfoOnMonitors("Photo index emptied: scanning the folders again", true, true);
                        } catch (Exception ex) {
                            this.screensaver.showInfoOnMonitors(ex.Message, true, true);
                        }
                    } else {
                        this.screensaver.showInfoOnMonitors("", true, false);
                        if (this.screensaver.fileNodes.immich != null) this.screensaver.fileNodes.applyImmichFilter();
                        this.screensaver.fileNodes.restartBackgroundWorkerImageFolder();
                    }
                }
            }
            if (this.Visible) {
                Cursor.Show();
            } else {
                Cursor.Hide();
            }
        }
        /*        
                private void Config_Resize(object sender, EventArgs e) {
                    Console.Beep();
                    if (this.WindowState == FormWindowState.Minimized) {
                        this.Hide();
                    }
                }
          */
    }
}
