using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;

namespace RPS
{
    /// <summary>
    /// Helper class for WebView2 operations to replace legacy WebBrowser functionality
    /// </summary>
    public class WebView2Helper
    {
        private readonly WebView2 _webView;
        private TaskCompletionSource<bool> _initializationTcs;
        private bool _isInitialized = false;

        public bool IsInitialized => _isInitialized;

        /// <summary>
        /// For the unit tests: a WebView2 data folder of their own, so they never use (or collide with) the one of an
        /// installed copy that is running. Null in the program.
        /// </summary>
        public static string UserDataFolderOverride { get; set; }

        /// <summary>How long to keep trying while another process holds the WebView2 data folder.</summary>
        public static TimeSpan FolderInUseWait { get; set; } = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan FolderInUseRetryDelay = TimeSpan.FromMilliseconds(250);

        /// <summary>
        /// HRESULT_FROM_WIN32(ERROR_INVALID_STATE): the data folder is in use by a WebView2 browser that another process
        /// started (with other options, or still shutting down).
        /// </summary>
        public static bool IsFolderInUse(Exception ex)
        {
            for (var e = ex; e != null; e = e.InnerException)
            {
                if (e.HResult == unchecked((int)0x8007139F)) return true;
            }
            return false;
        }

        public WebView2Helper(WebView2 webView)
        {
            _webView = webView ?? throw new ArgumentNullException(nameof(webView));
            _initializationTcs = new TaskCompletionSource<bool>();
        }

        /// <summary>
        /// Initialize WebView2 with host object for JavaScript interop
        /// </summary>
        public async Task InitializeAsync(object hostObject, string hostObjectName = "host")
        {
            if (_isInitialized)
                return;

            try
            {
                // Create custom environment for WebView2 to avoid permission issues in screensaver mode
                var userDataFolder = UserDataFolderOverride ?? Constants.getUserCacheFolder("WebView2");

                Debug.WriteLine($"WebView2 UserDataFolder: {userDataFolder}");
                Directory.CreateDirectory(userDataFolder);

                var options = new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions();
                // Test runs (RPS_DATA_FOLDER set) pass browser arguments such as the remote debugging port through
                // WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS. WebView2 reads that variable itself on most PCs, but not on
                // every Windows install (it was dropped on the GitHub Actions runner), so hand it over explicitly.
                if (Constants.DataFolderOverride != null)
                {
                    string testArguments = Environment.GetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS");
                    if (!string.IsNullOrWhiteSpace(testArguments)) options.AdditionalBrowserArguments = testArguments;
                }

                // Another copy of RPS that is still closing, or a screensaver preview that Windows left running when it
                // opened the settings, can hold the data folder for a few seconds; WebView2 then refuses it with
                // ERROR_INVALID_STATE. Wait for it rather than fail (it used to show "WebView2 Initialization Error").
                var deadline = Stopwatch.StartNew();
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        var environment = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(
                            null, // browser executable folder (null = auto-detect)
                            userDataFolder,
                            options);
                        await _webView.EnsureCoreWebView2Async(environment);
                        break;
                    }
                    catch (Exception ex) when (IsFolderInUse(ex) && deadline.Elapsed < FolderInUseWait)
                    {
                        Debug.WriteLine($"WebView2 data folder in use (attempt {attempt}), retrying: {ex.Message}");
                        await Task.Delay(FolderInUseRetryDelay);
                    }
                }
                Debug.WriteLine("WebView2 EnsureCoreWebView2Async completed successfully");

                // Add host object for JavaScript to C# communication
                if (hostObject != null)
                {
                    _webView.CoreWebView2.AddHostObjectToScript(hostObjectName, hostObject);
                }

                // Configure WebView2 settings
                _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                _webView.CoreWebView2.Settings.AreDevToolsEnabled = true; // Enable for debugging
                _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                _webView.CoreWebView2.Settings.IsScriptEnabled = true; // Ensure JavaScript is enabled
                _webView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = true; // Allow alert/confirm dialogs
                _webView.CoreWebView2.Settings.IsWebMessageEnabled = true; // Enable web messaging

                _isInitialized = true;
                _initializationTcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                _initializationTcs.TrySetException(ex);
                throw;
            }
        }

        /// <summary>
        /// Adds a script that runs in every page before the page's own scripts (and before window.onload).
        /// </summary>
        public async Task AddScriptOnDocumentCreatedAsync(string script)
        {
            if (!_isInitialized)
                throw new InvalidOperationException("WebView2 must be initialized before adding scripts");
            await _webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(script);
        }

        /// <summary>
        /// Builds a script that recreates the legacy IE <c>window.external</c> object on top of a WebView2 host object.
        /// Uses the SYNCHRONOUS host object proxy, because the existing page scripts use return values directly
        /// (e.g. <c>JSON.parse(window.external.getInitialFoldersJSON(0))</c>); the async proxy returns Promises.
        /// While a synchronous call runs, the page's script is blocked, so a host method must not make
        /// synchronous WebView2 calls back into the same page (defer those with BeginInvoke).
        /// </summary>
        /// <param name="hostObjectName">Name passed to AddHostObjectToScript.</param>
        /// <param name="hostObjectType">Host object type; all its public instance methods are exposed.</param>
        /// <param name="overridesJs">Optional JS statements run with <c>ext</c> (the shim) and <c>host</c> in scope.</param>
        public static string BuildExternalShimScript(string hostObjectName, Type hostObjectType, string overridesJs = null)
        {
            var methods = new System.Collections.Generic.SortedSet<string>(StringComparer.Ordinal);
            foreach (var m in hostObjectType.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (!m.IsSpecialName) methods.Add(m.Name);
            }
            return $@"
(function() {{
    var webview = window.chrome && window.chrome.webview;
    if (!webview || !webview.hostObjects) return;
    var host = webview.hostObjects.sync[{JsonConvert.SerializeObject(hostObjectName)}];
    var ext = {{}};
    {JsonConvert.SerializeObject(methods)}.forEach(function(name) {{
        ext[name] = function() {{ return host[name].apply(host, arguments); }};
    }});
    {overridesJs ?? ""}
    Object.defineProperty(window, 'external', {{ value: ext, configurable: true, writable: true }});
}})();
";
        }

        /// <summary>
        /// Page script that posts every keydown to the host (WebMessageReceived), because key presses go to
        /// WebView2's own window and the form's PreviewKeyDown never sees them. Parse with <see cref="TryParseKeyDown"/>.
        /// </summary>
        public const string KeyForwardingScript = @"
(function() {
    var webview = window.chrome && window.chrome.webview;
    if (!webview) return;
    window.addEventListener('keydown', function(e) {
        try { webview.postMessage({ type: 'keydown', keyCode: e.keyCode, ctrl: e.ctrlKey, shift: e.shiftKey, alt: e.altKey }); } catch (ex) { }
    }, true);
})();
";

        /// <summary>
        /// Converts a 'keydown' message from <see cref="KeyForwardingScript"/> to WinForms key data (key code plus modifiers).
        /// Returns false for any other message.
        /// </summary>
        public static bool TryParseKeyDown(string json, out Keys keyData)
        {
            keyData = Keys.None;
            Newtonsoft.Json.Linq.JObject message;
            try
            {
                message = Newtonsoft.Json.Linq.JObject.Parse(json);
            }
            catch (JsonException)
            {
                return false;
            }
            if ((string)message["type"] != "keydown" || message["keyCode"] == null) return false;
            keyData = (Keys)(int)message["keyCode"];
            if ((bool?)message["ctrl"] == true) keyData |= Keys.Control;
            if ((bool?)message["shift"] == true) keyData |= Keys.Shift;
            if ((bool?)message["alt"] == true) keyData |= Keys.Alt;
            return true;
        }

        /// <summary>
        /// Wait for initialization to complete
        /// </summary>
        public Task WaitForInitializationAsync(int timeoutMs = 10000)
        {
            return Task.WhenAny(_initializationTcs.Task, Task.Delay(timeoutMs)).ContinueWith(t =>
            {
                if (!_initializationTcs.Task.IsCompleted)
                    throw new TimeoutException("WebView2 initialization timed out");
                return _initializationTcs.Task;
            }).Unwrap();
        }

        /// <summary>
        /// Navigate to a URL
        /// </summary>
        public void Navigate(string url)
        {
            if (!_isInitialized)
                throw new InvalidOperationException("WebView2 must be initialized before navigation");

            _webView.CoreWebView2.Navigate(url);
        }

        /// <summary>
        /// Execute JavaScript and return the result
        /// </summary>
        public async Task<string> ExecuteScriptAsync(string script)
        {
            if (!_isInitialized)
                throw new InvalidOperationException("WebView2 must be initialized before executing scripts");

            try
            {
                return await _webView.CoreWebView2.ExecuteScriptAsync(script);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ExecuteScriptAsync error: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Invoke a JavaScript function with parameters
        /// </summary>
        public async Task<string> InvokeScriptAsync(string functionName, params string[] args)
        {
            if (!_isInitialized)
                throw new InvalidOperationException("WebView2 must be initialized before invoking scripts");

            return await ExecuteScriptAsync(BuildCall(functionName, args));
        }

        /// <summary>JavaScript that calls a page function with string arguments.</summary>
        public static string BuildCall(string functionName, params string[] args)
        {
            var jsonArgs = args != null ? string.Join(",", Array.ConvertAll(args, JsonConvert.SerializeObject)) : "";
            return $"{functionName}({jsonArgs})";
        }

        /// <summary>
        /// Set innerHTML of an element by ID
        /// </summary>
        public async Task SetInnerHTMLAsync(string elementId, string html)
        {
            var escapedHtml = JsonConvert.SerializeObject(html);
            var script = $"document.getElementById({JsonConvert.SerializeObject(elementId)}).innerHTML = {escapedHtml};";
            await ExecuteScriptAsync(script);
        }

        /// <summary>
        /// Get innerHTML of an element by ID
        /// </summary>
        public async Task<string> GetInnerHTMLAsync(string elementId)
        {
            var script = $"document.getElementById({JsonConvert.SerializeObject(elementId)}).innerHTML;";
            var result = await ExecuteScriptAsync(script);
            return JsonConvert.DeserializeObject<string>(result);
        }

        /// <summary>
        /// Set innerText of an element by ID
        /// </summary>
        public async Task SetInnerTextAsync(string elementId, string text)
        {
            var escapedText = JsonConvert.SerializeObject(text);
            var script = $"document.getElementById({JsonConvert.SerializeObject(elementId)}).innerText = {escapedText};";
            await ExecuteScriptAsync(script);
        }

        /// <summary>
        /// Get value of an input element by ID
        /// </summary>
        public async Task<string> GetElementValueAsync(string elementId)
        {
            var script = $"document.getElementById({JsonConvert.SerializeObject(elementId)}).value;";
            var result = await ExecuteScriptAsync(script);
            return JsonConvert.DeserializeObject<string>(result);
        }

        /// <summary>
        /// Set value of an input element by ID
        /// </summary>
        public async Task SetElementValueAsync(string elementId, string value)
        {
            var escapedValue = JsonConvert.SerializeObject(value);
            var script = $"document.getElementById({JsonConvert.SerializeObject(elementId)}).value = {escapedValue};";
            await ExecuteScriptAsync(script);
        }

        /// <summary>
        /// Set attribute of an element
        /// </summary>
        public async Task SetElementAttributeAsync(string elementId, string attributeName, string value)
        {
            var script = $"document.getElementById({JsonConvert.SerializeObject(elementId)}).setAttribute({JsonConvert.SerializeObject(attributeName)}, {JsonConvert.SerializeObject(value)});";
            await ExecuteScriptAsync(script);
        }

        /// <summary>
        /// Get attribute of an element
        /// </summary>
        /// <summary>
        /// Gets a DOM property (e.g. tagName, outerHTML, innerText) as a string; null if the element or property is missing.
        /// </summary>
        public async Task<string> GetElementPropertyAsync(string elementId, string propertyName)
        {
            var script = $"(function(e, p) {{ return e && e[p] != null ? String(e[p]) : null; }})(document.getElementById({JsonConvert.SerializeObject(elementId)}), {JsonConvert.SerializeObject(propertyName)});";
            var result = await ExecuteScriptAsync(script);
            return result != "null" ? JsonConvert.DeserializeObject<string>(result) : null;
        }

        /// <summary>
        /// Sets a DOM property (e.g. checked, value) to a JSON-serialisable value.
        /// </summary>
        public async Task SetElementPropertyAsync(string elementId, string propertyName, object value)
        {
            var script = $"(function(e) {{ if (e) e[{JsonConvert.SerializeObject(propertyName)}] = {JsonConvert.SerializeObject(value)}; }})(document.getElementById({JsonConvert.SerializeObject(elementId)}));";
            await ExecuteScriptAsync(script);
        }

        public async Task<bool> ElementExistsAsync(string elementId)
        {
            var result = await ExecuteScriptAsync($"document.getElementById({JsonConvert.SerializeObject(elementId)}) !== null;");
            return result == "true";
        }

        public async Task<string> GetElementAttributeAsync(string elementId, string attributeName)
        {
            var script = $"document.getElementById({JsonConvert.SerializeObject(elementId)}).getAttribute({JsonConvert.SerializeObject(attributeName)});";
            var result = await ExecuteScriptAsync(script);
            return result != "null" ? JsonConvert.DeserializeObject<string>(result) : null;
        }

        /// <summary>
        /// Get checked state of a checkbox or radio button
        /// </summary>
        public async Task<bool> GetElementCheckedAsync(string elementId)
        {
            var script = $"document.getElementById({JsonConvert.SerializeObject(elementId)}).checked;";
            var result = await ExecuteScriptAsync(script);
            return result.ToLower() == "true";
        }

        /// <summary>
        /// Get value of a checked radio button in a group
        /// </summary>
        public async Task<string> GetRadioValueAsync(string containerElementId)
        {
            var script = $@"
                (function() {{
                    var container = document.getElementById({JsonConvert.SerializeObject(containerElementId)});
                    if (!container) return null;
                    var radios = container.querySelectorAll('input[type=""radio""]');
                    for (var i = 0; i < radios.length; i++) {{
                        if (radios[i].checked) return radios[i].value;
                    }}
                    return null;
                }})();
            ";
            var result = await ExecuteScriptAsync(script);
            return result != "null" ? JsonConvert.DeserializeObject<string>(result) : null;
        }

        /// <summary>
        /// Get entire document HTML
        /// </summary>
        public async Task<string> GetDocumentHTMLAsync()
        {
            var script = "document.documentElement.outerHTML;";
            var result = await ExecuteScriptAsync(script);
            return JsonConvert.DeserializeObject<string>(result);
        }
    }
}
