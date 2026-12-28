using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using Newtonsoft.Json;

namespace RPS
{
    /// <summary>
    /// COM-visible host object for WebView2 JavaScript interop.
    /// This class exposes methods that can be called from JavaScript via window.chrome.webview.hostObjects.config
    /// </summary>
    [ClassInterface(ClassInterfaceType.AutoDual)]
    [ComVisible(true)]
    public class ConfigHostObject
    {
        private readonly Config _config;

        public ConfigHostObject(Config config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public void Message(string text)
        {
            MessageBox.Show(text);
        }

        public string jsFileBrowserDialog(string filename, string filter)
        {
            return _config.jsFileBrowserDialog(filename, filter);
        }

        public string jsFolderBrowserDialog(string path)
        {
            return _config.jsFolderBrowserDialog(path);
        }

        public string jsRawConverterAvailable(string path)
        {
            return _config.jsRawConverterAvailable(path);
        }

        public string jsGetUFRawLocation()
        {
            return _config.jsGetUFRawLocation();
        }

        public void jsInputChanged(string id, string value)
        {
            _config.jsInputChanged(id, value);
        }

        public void jsSetSelectedEffects(string jsonEffects)
        {
            _config.jsSetSelectedEffects(jsonEffects);
        }

        public void jsOpenExternalLink(string href)
        {
            _config.jsOpenExternalLink(href);
        }

        public string jsGetSelectedEffects()
        {
            return _config.jsGetSelectedEffects();
        }

        public string jsGetFilters()
        {
            return _config.jsGetFilters();
        }

        public string jsGetFilterColumns()
        {
            return _config.jsGetFilterColumns();
        }

        public string jsGetYearCounts()
        {
            return _config.jsGetYearCounts();
        }

        public string jsCheckNetworkFolder(string input, int id)
        {
            return _config.jsCheckNetworkFolder(input, id);
        }

        public string jsGetIndexSummary(string filterSql)
        {
            return _config.jsGetIndexSummary(filterSql);
        }

        // Immich (js/immich.js): these return at once, the page gets the answer in a function of its own

        public string jsImmichStatus(string jsDummy)
        {
            return _config.jsImmichStatus();
        }

        public void jsImmichConnect(string server, string key)
        {
            _config.jsImmichConnect(server, key);
        }

        public void jsImmichDisconnect(string jsDummy)
        {
            _config.jsImmichDisconnect();
        }

        public void jsImmichOptions(string jsDummy)
        {
            _config.jsImmichOptions();
        }

        public void jsImmichCount(int id, string filterJson)
        {
            _config.jsImmichCount(id, filterJson);
        }

        public string jsQuickFilterSql(string years, string yearsHide, string months, string monthsHide, string custom, string onThisDay)
        {
            return _config.jsQuickFilterSql(years, yearsHide, months, monthsHide, custom, onThisDay);
        }

        public void jsOpenProgramAppDataFolder()
        {
            _config.jsOpenProgramAppDataFolder();
        }

        public string jsonAllPersistant()
        {
            return _config.jsonAllPersistant();
        }

        // Methods below that update a page are deferred with BeginInvoke: JavaScript calls this object
        // synchronously, so the calling page is blocked until we return and a synchronous WebView2 call
        // back into it (e.g. setDomValue) would deadlock.

        public void jsApplyFilter(string filter)
        {
            _config.BeginInvoke(new Action(() => _config.jsApplyFilter(filter)));
        }

        public void jsClearFilter(string jsDummy)
        {
            _config.BeginInvoke(new Action(() => _config.jsClearFilter(jsDummy)));
        }

        /// <summary>"Reset photo index" (#16); returns the message for the page. Doesn't call back into the page.</summary>
        public string jsResetIndex(string jsDummy)
        {
            return _config.jsResetIndex(jsDummy);
        }

        public string getInitialFoldersJSON(bool dumdum)
        {
            return _config.getInitialFoldersJSON(dumdum);
        }

        public string getFolderJSON(string folder)
        {
            return _config.getFolderJSON(folder);
        }

        public void InvokeScriptOnMonitor(int monitor, string function, string parameters)
        {
            _config.BeginInvoke(new Action(() => _config.InvokeScriptOnMonitor(monitor, function, parameters)));
        }

        public void resetWallpaper()
        {
            _config.resetWallpaper();
        }

        public bool savePersistantConfig()
        {
            // Not used by the page (window.external.savePersistantConfig calls savePersistantConfigWithFilters):
            // asking the blocked page for its filters would deadlock, so keep the current filters.
            return _config.savePersistantConfig(null);
        }

        /// <summary>Save settings; the page passes its filters (config.js getJsonFilters()).</summary>
        public bool savePersistantConfigWithFilters(string filtersJson)
        {
            return _config.savePersistantConfig(filtersJson);
        }
    }
}
