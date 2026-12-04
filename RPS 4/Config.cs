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
using System.Data.SQLite;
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
        private WebView2SyncWrapper webUpdateCheck;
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
        };

        public long maxMonitorDimension = 0;

        public jsonFolder effects;

        private bool checkUpdates = false;
        private bool downloadUpdates = false;
        private bool newVersionAvailable = false;

        private Stopwatch downloadProgress = new Stopwatch();

        public Config(Screensaver screensaver) {
            this.screensaver = screensaver;
            this.InitializeComponent();

            // Initialize WebView2 synchronous wrappers
            browser = new WebView2SyncWrapper(this.webView);
            webUpdateCheck = new WebView2SyncWrapper(this.webViewUpdateCheck);

            foreach (Screen screen in Screen.AllScreens) {
                this.maxMonitorDimension = Math.Max(Math.Max(this.maxMonitorDimension, screen.Bounds.Width), screen.Bounds.Height);
            }
        }

        public SQLiteConnection connectToDB() {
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
                await webUpdateCheck.InitializeAsync(null);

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
            try {
                return this.getPersistantString("filters");
            } catch(System.Collections.Generic.KeyNotFoundException e) {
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

        public void jsOpenProgramAppDataFolder() {
            if (Utils.RunTaskScheduler(@"OpenInExplorer", "explorer.exe", "\"" + Constants.selectProgramAppDataFolder("") + "\"")) {
                //this.monitors[i].showInfoOnMonitor("Opened in Explorer Window", false, true);
            }
        }

        public void SetWebViewBodyClasses(WebView2SyncWrapper wrapper, Screensaver.Actions action, string additionalClasses = null) {
            if (wrapper == null || !wrapper.IsInitialized) return;

            string classes = additionalClasses ?? "";
            switch (action) {
                case Screensaver.Actions.Preview: classes += " preview"; break;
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

            try {
                wrapper.ExecuteScript(script);
            } catch (Exception ex) {
                Debug.WriteLine($"SetWebViewBodyClasses error: {ex.Message}");
            }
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
    document.querySelectorAll('input').forEach(function(e) {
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

            // Per-monitor controls (#M2...) are added by initMonitors, which loadPersistantConfig only calls if the
            // page was already loaded (not when the settings were loaded first, e.g. pressing S in the screensaver)
            if (Screen.AllScreens.Length > 1 && this.browser.ExecuteScript("document.getElementById('M2') === null") == "true") {
                this.browser.InvokeScript("initMonitors", Convert.ToString(Screen.AllScreens.Length));
            }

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
        internal static Dictionary<string, object> readSettings(SQLiteConnection connection) {
            var settings = new Dictionary<string, object>();
            using (var command = new SQLiteCommand("SELECT key, value FROM Setting", connection)) {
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
                            // Try to get as string first, fall back to object
                            try {
                                value = reader.GetString(1);
                            } catch (InvalidCastException) {
                                value = reader.GetValue(1);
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
                addMonitorDefaults(this.persistant, Math.Max(nrMonitors, Screen.AllScreens.Length));

                object regvalue = Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\" + Constants.regkeyGPURendering, Constants.regkeyExecutable, 0);
                bool gpuRendering = (regvalue != null && (int)regvalue == 1);
                if (this.persistant.ContainsKey("gpuRendering")) this.persistant["gpuRendering"] = gpuRendering;
                else this.persistant.Add("gpuRendering", gpuRendering);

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
                    string path = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), 
                        AppSettings.Name,
                        Constants.RawCacheFolder
                    );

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
                        this.persistant["historyM" + Convert.ToString(i)] = JsonConvert.SerializeObject(this.screensaver.monitors[i].historyLastEntries(Convert.ToInt32(this.getPersistant("rememberLast"))));
                        this.persistant["historyOffsetM" + Convert.ToString(i)] = Convert.ToString(this.screensaver.monitors[i].offset);
                    }
                }

                this.connectToDB();
                SQLiteTransaction transaction = null;
                try {
                    transaction = this.dbConnector.connection.BeginTransaction();
                } catch (System.Data.SQLite.SQLiteException se) {
                    this.screensaver.showInfoOnMonitors("Error: " + se.Message, true);
                    return false;
                }
                foreach (var p in this.persistant) {
                    SQLiteCommand insertSQL = new SQLiteCommand("INSERT OR REPLACE INTO Setting (key, value) VALUES (@key, @value);", this.dbConnector.connection);
                    insertSQL.Parameters.AddWithValue("@key", p.Key);
                    insertSQL.Parameters.AddWithValue("@value", p.Value);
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
                } catch (System.Data.SQLite.SQLiteException e) {
                    this.clearFilter();
                    this.setDomValue("useFilter", "false");
                    MessageBox.Show(e.Message + Environment.NewLine + "Correct fault and re-apply filter", "Filter fault", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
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

        public bool jsSetGPURendering() {
            if (this.getPersistantBool("gpuRendering")) {
                Registry.SetValue("HKEY_CURRENT_USER\\" + Constants.regkeyGPURendering, Constants.regkeyExecutable, 1, RegistryValueKind.DWord);
                Registry.SetValue("HKEY_CURRENT_USER\\" + Constants.regkeyGPURendering, Constants.regkeyLauncher, 1, RegistryValueKind.DWord);
            } else {
                RegistryKey regKey = Registry.CurrentUser.OpenSubKey(Constants.regkeyGPURendering, true);
                if (regKey != null) {
                    regKey.DeleteValue(Constants.regkeyExecutable, false);
                    regKey.DeleteValue(Constants.regkeyLauncher, false);

                }
            }
            return false;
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
                }
                if (extraInfo != "") f.title = extraInfo + f.title;
                computer.children.Add(f);
            }

            if (this.persistant == null || this.getPersistant("folders") == null) {
                this.loadPersistantConfig();
            }

            foreach (string folder in Convert.ToString(this.getPersistant("folders")).Split(new string[] { Environment.NewLine, "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)) {
                if (folder.Substring(0, 2) == "\\\\") {
                    string[] parts = folder.Split(new string[] { "\\" }, StringSplitOptions.RemoveEmptyEntries);
                    int i = 0;
                    jsonFolder network = new jsonFolder("Network");
                    folders.Add(network);
                    jsonFolder node = network;
                    while (i < parts.Length) {
                        jsonFolder newNode = new jsonFolder(parts[i]);
                        node.children.Add(newNode);
                        i++;
                        if (i == parts.Length) {
                            newNode.selected = true;
                            jsonFolder dummy = new jsonFolder("dummy");
                            dummy.selected = false;
                            //dummy.unselectable = false;
                            dummy.extraClasses = "hidden";
                            node.children.Add(dummy);
                        }
                        node = newNode;
                    }
                } else {
                    jsonFolder node = computer;
                    string basePath = "";
                    string[] parts = folder.Split(new string[] { "\\" }, StringSplitOptions.RemoveEmptyEntries);

                    int i = 0;
                    while (i < parts.Length) {
                        string key = parts[i].ToLower();
                        if (key.IndexOf(':') > -1) key = key.ToUpper() + "\\";
                        jsonFolder newNode = node.hasChild(key);

                        if (newNode == null) {
                            // Add children if not found
                            node.children.AddRange(this.getFolder(basePath));
                            node = node.hasChild(key);
                            if (node == null) break; // Escape while loop if still not found
                        } else {
                            node = newNode;
                        }
                        //node.expanded = true;
                        node.selected = true;
                        basePath += parts[i] + "\\";
                        i++;
                    }
                    if (node != null) node.selected = true;
                }
            }
            return JsonConvert.SerializeObject(folders);

        }

        public List<jsonFolder> getFolder(string folder) {
            List<jsonFolder> children = new List<jsonFolder>();
            if (!Directory.Exists(folder)) return children;
            string[] dirs = Directory.GetDirectories(folder);
            foreach (string dir in dirs) {
                try {
                    FileInfo fi = new FileInfo(dir);
                    if ((fi.Attributes & FileAttributes.Hidden) != FileAttributes.Hidden) {
                        jsonFolder d = new jsonFolder(fi.Name.ToLower());
                        d.lazy = (Directory.GetDirectories(dir).Length > 0);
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
                break;
                case "False": case "false": case "0": 
                    return false;
                break;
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
                    break;
                    default:
                        return Config.Order.Sequential;
                    break;
                }
            } else {
                if ((Config.Order)Enum.Parse(typeof(Config.Order), this.getPersistantString("order")) == Config.Order.Random) return Config.Order.Random;
                else return Config.Order.Sequential;
            }
        }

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
                    break;
                    default:
                        return he.GetAttribute("value");
                    break;
                }
            } catch (System.Runtime.InteropServices.COMException co) {
                //this.screensaver.showInfoOnMonitors("Error getPersistant(" + id + ")\n" + Convert.ToString(co.Message));
                return null;
            }
            return null;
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
                    // Removed versionIE display (IE-specific)
                    this.browser.InvokeScript("initFancyTreeFolder");
                    this.browser.InvokeScript("initFancyTreeTransitions");
                    this.configInitialised = true;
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
            
        public bool? isUpdateNewer() {
            if (webUpdateCheck.IsInitialized) {
                WebView2Element he = webUpdateCheck.GetElementById("download");
                if (he != null) {
                    Version update = new Version(he.GetAttribute("data-version"));
                    return (this.screensaver.version.CompareTo(update) < 0);
                }
            }
            return null;
        }

        public string updateFilename() {
            if (webUpdateCheck.IsInitialized) {
                WebView2Element he = webUpdateCheck.GetElementById("download");
                if (he != null) {
                    return Convert.ToString(Path.Combine(Constants.getUpdateFolder(), Path.GetFileName(he.GetAttribute("href"))));
                }
            }
            return null;
        }

        public string updateDownloadUrl() {
            if (webUpdateCheck.IsInitialized) {
                WebView2Element he = webUpdateCheck.GetElementById("download");
                if (he != null) {
                    return he.GetAttribute("href");
                }
            }
            return null;
        }

        public string updateFileMD5() {
            if (webUpdateCheck.IsInitialized) {
                WebView2Element he = webUpdateCheck.GetElementById("download");
                if (he != null) {
                    return Convert.ToString(he.GetAttribute("data-md5"));
                }
            }
            return null;
        }
        

        public void installUpdate() {
            if (webUpdateCheck.IsInitialized) {
                WebView2Element he = webUpdateCheck.GetElementById("download");
                if (he != null) {
                    try {
                        Utils.RunTaskScheduler(@"Run" + AppSettings.Abbr + "Update", Convert.ToString(Path.Combine(Constants.getUpdateFolder(), Path.GetFileName(he.GetAttribute("href")))), null);
                        this.screensaver.OnExit();
                        this.showUpdateInfo("Running installer");
                    } catch (System.ComponentModel.Win32Exception we) {
                        this.screensaver.showInfoOnMonitors(AppSettings.Abbr + " update cancelled" + Environment.NewLine + we.Message, true, true);

                        string clickOrKey = "Press 'U' key to update";
                        if (this.getPersistantString("mouseSensitivity") == "none" || this.screensaver.action == Screensaver.Actions.Config) clickOrKey = "Click to install now";
                        this.screensaver.showUpdateInfo(AppSettings.Abbr + " " + he.GetAttribute("data-version") + " downloaded<br/><a class='exit external' target='_blank' href='file://" + Path.Combine(Constants.getUpdateFolder(), Path.GetFileName(he.GetAttribute("href"))) + "'>" + clickOrKey + "</a>.");

                        this.screensaver.resetMouseMove();
                    } 
                    return;
                }
            }
            this.showUpdateInfo("Nothing to install");
        }

        private void DownloadProgress(object sender, DownloadProgressChangedEventArgs e) {
            if (!this.downloadProgress.IsRunning) this.downloadProgress.Start();
            if (this.downloadProgress.ElapsedMilliseconds > 250) { 
                if (this.screensaver.action == Screensaver.Actions.Config) {
                    //this.downloadProgressIndicator(e.ProgressPercentage);
                } else {
                    this.screensaver.monitors[0].downloadProgressIndicator(e.ProgressPercentage);
                }
                this.downloadProgress.Reset();
                this.downloadProgress.Start();
            }
        }

        void DownloadFileCompleted(object sender, AsyncCompletedEventArgs e) {
            WebView2Element he = webUpdateCheck.GetElementById("download");
            string updatePath = Path.Combine(Constants.getUpdateFolder(), Path.GetFileName(he.GetAttribute("href")));
            if (!Utils.VerifyMD5(updatePath, he.GetAttribute("data-md5"))) {
                // <a href='" + he.GetAttribute("href") + "'>
                this.showUpdateInfo("Download " + he.GetAttribute("data-version") + " failed<br/>Please U key to start download manually.");
                return;
            }
            if (this.getPersistantString("checkUpdates") == "yes") this.installUpdate();
            else {
                string message = AppSettings.Abbr + " " + he.GetAttribute("data-version") + " downloaded<br/><a class='exit external' target='_blank' href='file://" + updatePath + "'>";
                if (this.getPersistantString("mouseSensitivity") == "none" || this.screensaver.action == Screensaver.Actions.Config) {
                    message += "Click to install now</a>";
                } else {
                    message += "Press 'U' key to update</a><div class='small'>(Ctrl + U to ignores this update)</div>";
                }
                this.screensaver.showUpdateInfo(message);
            }
        }

        public void showUpdateInfo(string info) {
            WebView2Element he = browser.GetElementById("update");
            he.InnerHtml = info.Replace("<br/>", " ");
            if (this.screensaver.action != Screensaver.Actions.Config) {
                this.screensaver.showUpdateInfo(info);
            }
        }

        private Uri getUpdateUri() {
            string param = "?v=" + Constants.getNiceVersion();
            if (this.screensaver.config.getPersistantBool("disableGoAn")) param = "?track=no";
            return new Uri(AppSettings.UpdateCheckURL + param);
        }

        public string getUpdateVersion() {
            if (webUpdateCheck.IsInitialized && webUpdateCheck.WebView.Source != null && webUpdateCheck.WebView.Source.Equals(this.getUpdateUri())) {
                WebView2Element he = webUpdateCheck.GetElementById("download");
                if (he != null) {
                    return he.GetAttribute("data-version");
                }
            }
            return null;
        }

        private void webViewUpdateCheck_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e) {
            // See WebView_NavigationCompleted: synchronous browser calls must run after the WebView2 handler returns
            if (!e.IsSuccess) return;
            this.BeginInvoke(new Action(this.onUpdateCheckPageLoaded));
        }

        private void onUpdateCheckPageLoaded() {
            if (webUpdateCheck.IsInitialized && webUpdateCheck.WebView.Source != null && webUpdateCheck.WebView.Source.Equals(this.getUpdateUri())) {
                WebView2Element he = webUpdateCheck.GetElementById("download");
                if (he != null) {
                    Version ignore = null;
                    Version compareTo = this.screensaver.version;
                    //he.Get
                    Version update;
                    try {
                        update = new Version(he.GetAttribute("data-version"));
                    } catch (Exception ex) {
                        this.screensaver.showInfoOnMonitors("Error detecting latest version" + Environment.NewLine + ex.Message, true, true);
                        return;
                    }
                    if (this.getPersistantBool("ignoreUpdate")) {
                        try {
                            ignore = new Version(this.getPersistantString("ignoreVersion"));
                        } catch (Exception) { }
                        if (ignore != null && compareTo.CompareTo(ignore) < 0) {
                            compareTo = ignore;
                        }
                    }
                    if (!this.getPersistantBool("betaVersion")) {
                        // Revision number = 0 for alpha release, 
                        // Revision number != 0 indicates beta / release candidate version
                        update = new Version(update.Major, update.Minor, update.Build);
                    }
                    this.newVersionAvailable = (compareTo.CompareTo(update) < 0);

                    if (this.newVersionAvailable) {
                        if (this.downloadUpdates) {
                            string downloadedUpdateLocalPath = Path.Combine(Constants.getUpdateFolder(), Path.GetFileName(he.GetAttribute("href")));
                            if (!File.Exists(downloadedUpdateLocalPath) || !Utils.VerifyMD5(downloadedUpdateLocalPath, he.GetAttribute("data-md5"))) {
                                if (File.Exists(downloadedUpdateLocalPath)) File.Delete(downloadedUpdateLocalPath);
                                this.showUpdateInfo("<div class='downloadProgress'><div class='downloadLabel'>Downloading update: " + update.ToString() + "</div><div class='downloadProgress' style='width: 0%'></div>");
                                Directory.CreateDirectory(Path.GetDirectoryName(downloadedUpdateLocalPath));//.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Constants.DownloadFolder));
#pragma warning disable SYSLIB0014 // WebClient is obsolete - TODO: migrate to HttpClient
                                WebClient client = new WebClient();
#pragma warning restore SYSLIB0014
                                client.DownloadFileCompleted += new AsyncCompletedEventHandler(DownloadFileCompleted);
                                client.DownloadProgressChanged += new DownloadProgressChangedEventHandler(DownloadProgress);
                                client.DownloadFileAsync(new Uri(he.GetAttribute("href")), downloadedUpdateLocalPath);
                                return;
                            } else {
                                this.DownloadFileCompleted(this, null);
                            }
                        } else {
                            this.showUpdateInfo("Update available<br/><a href='" + he.GetAttribute("href") + "'>Download " + AppSettings.Abbr + " " + he.GetAttribute("data -version-text") + "</a>");
                        }
                    } else if (this.screensaver.showUpdateStatus) {
                        this.screensaver.showAllUpToDate();
                    }
                }
            }
        }

        public void timerCheckUpdates_Tick(object sender, EventArgs e) {
            this.timerCheckUpdates.Enabled = false;

            // Only check for updates in Config mode or when browser is initialized
            if (this.screensaver.action != Screensaver.Actions.Config && 
                (this.webUpdateCheck == null || !this.webUpdateCheck.IsInitialized)) {
                Debug.WriteLine($"[Config] Skipping update check - not in Config mode and browser not initialized");
                return;
            }

            if (this.screensaver.action != Screensaver.Actions.Preview) {
                string update;
                try {
                    update = this.getPersistantString("checkUpdates");
                } catch (KeyNotFoundException knfe) {
                    // Try again in a bit
                    this.timerCheckUpdates.Interval *= 2;
                    this.timerCheckUpdates.Enabled = true;
                    return;
                }
                switch (update) {
                    case "yes":
                    case "download":
                        this.checkUpdates = true;
                        this.downloadUpdates = true;
                        break;
                    case "notify":
                        this.checkUpdates = true;
                        break;
                }
                if (this.checkUpdates && this.webUpdateCheck != null && this.webUpdateCheck.IsInitialized) {
                    webUpdateCheck.Navigate(this.getUpdateUri().ToString());
                }
            }
        }

        private void Config_VisibleChanged(object sender, EventArgs e) {
            if (this.Visible && this.screensaver.action != Screensaver.Actions.Config) {
                this.setCurrentTrackChanges();
            } else if (this.screensaver.action != Screensaver.Actions.Config) {
                // Hiding
                if (this.checkTrackChangesChanged()) {
                    if (this.trackChanges["ignoreHiddenFiles"] != this.getPersistant("ignoreHiddenFiles") || this.trackChanges["ignoreHiddenFolders"] != this.getPersistant("ignoreHiddenFolders")) {
                        this.screensaver.showInfoOnMonitors("Emptying Media Database", true, false);
                        this.screensaver.fileNodes.purgeMediaDatabase();
                        this.screensaver.showInfoOnMonitors("Media Database Emptied", true, true);
                    } else {
                        this.screensaver.showInfoOnMonitors("", true, false);
                    }
                    this.screensaver.fileNodes.restartBackgroundWorkerImageFolder();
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
        /*
        [STAThread]
        private void bgwCheckUpdate_DoWork(object sender, DoWorkEventArgs e) {
            var wbCheckUpdate = new WebBrowser();
            wbCheckUpdate.ScriptErrorsSuppressed = true;
            wbCheckUpdate.Visible = false;
            wbCheckUpdate.DocumentCompleted += wbCheckUpdate_DocumentCompleted;
            wbCheckUpdate.Url = this.getUpdateUri();
        }

        void wbCheckUpdate_DocumentCompleted(object sender, WebBrowserDocumentCompletedEventArgs e) {
            WebBrowser wbCheckUpdate = sender as WebBrowser;
            if (wbCheckUpdate.Url.Equals(this.getUpdateUri())) {
                HtmlElement he = wbCheckUpdate.Document.GetElementById("download");
                if (he != null) {
                    Version update = new Version(he.GetAttribute("data-version"));
                    this.newVersionAvailable = (this.screensaver.version.CompareTo(update) < 0);

                    if (this.newVersionAvailable) {
                        if (this.downloadUpdates) {
                            string updatePath = Path.Combine(Constants.getUpdateFolder(), Path.GetFileName(he.GetAttribute("href")));
                            if (!File.Exists(updatePath) || !this.VerifyMD5(updatePath, he.GetAttribute("data-md5"))) {
                                this.showUpdateInfo("<div class='downloadProgress'><div class='downloadLabel'>Downloading update: " + update.ToString() + "</div><div class='downloadProgress' style='width: 0%'></div>");
                                Directory.CreateDirectory(Path.GetDirectoryName(updatePath));//.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Constants.DownloadFolder));
                                WebClient client = new WebClient();
                                client.DownloadFileCompleted += new AsyncCompletedEventHandler(DownloadFileCompleted);
                                client.DownloadProgressChanged += new DownloadProgressChangedEventHandler(DownloadProgress);
                                client.DownloadFileAsync(new Uri(he.GetAttribute("href")), updatePath);
                                return;
                            } else {
                                this.DownloadFileCompleted(this, null);
                            }
                        } else {
                            this.showUpdateInfo("Update available<br/><a href='" + he.GetAttribute("href") + "'>Download " + AppSettings.Abbr + " " + he.GetAttribute("data-version-text") + "</a>");
                        }
                    }
                }
            }
        }*/
    }
}
