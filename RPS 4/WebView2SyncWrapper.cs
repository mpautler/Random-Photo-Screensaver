using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;

namespace RPS
{
    /// <summary>
    /// Synchronous wrapper for WebView2 to provide compatibility with legacy WebBrowser code.
    /// This allows minimal code changes during migration from WebBrowser to WebView2.
    /// 
    /// WARNING: Each call waits for WebView2 while processing UI messages (see WaitPumpingMessages), so
    /// other UI events can run during the call. For production code, gradually refactor to async/await.
    /// </summary>
    public class WebView2SyncWrapper
    {
        /// <summary>
        /// Waits for a WebView2 task without deadlocking the UI thread.
        /// WebView2 completes its async calls through the UI thread's message loop, so blocking that thread
        /// with task.GetAwaiter().GetResult() never returns. Like the legacy WebBrowser control's synchronous
        /// COM calls, keep processing window messages until the task completes.
        /// </summary>
        internal static void WaitPumpingMessages(Task task)
        {
            if (SynchronizationContext.Current is WindowsFormsSynchronizationContext)
            {
                var handle = ((IAsyncResult)task).AsyncWaitHandle;
                var started = System.Diagnostics.Stopwatch.StartNew();
                while (!task.IsCompleted)
                {
                    Application.DoEvents();
                    if (!task.IsCompleted) handle.WaitOne(1);
                    // Safety net: a call made from inside a WebView2 event handler or a synchronous host object call
                    // into the same page can never complete. Fail instead of freezing the app forever.
                    if (!task.IsCompleted && started.Elapsed > SyncCallTimeout)
                        throw new TimeoutException($"WebView2 call did not complete within {SyncCallTimeout.TotalSeconds}s. " +
                            "Synchronous WebView2 calls must not be made from inside WebView2 event handlers or host object calls; use BeginInvoke.");
                }
            }
            task.GetAwaiter().GetResult(); // completed (or not on a UI thread): rethrow exceptions unwrapped
        }

        internal static TimeSpan SyncCallTimeout = TimeSpan.FromSeconds(10);

        internal static T WaitPumpingMessages<T>(Task<T> task)
        {
            WaitPumpingMessages((Task)task);
            return task.GetAwaiter().GetResult();
        }

        private readonly WebView2 _webView;
        private readonly WebView2Helper _helper;
        private bool _isInitialized = false;

        public WebView2SyncWrapper(WebView2 webView)
        {
            _webView = webView ?? throw new ArgumentNullException(nameof(webView));
            _helper = new WebView2Helper(_webView);
        }

        /// <summary>
        /// Initialize WebView2 asynchronously
        /// </summary>
        public async Task InitializeAsync(object hostObject = null, string hostObjectName = "config")
        {
            if (_isInitialized) return;

            try
            {
                await _helper.InitializeAsync(hostObject, hostObjectName);
                _isInitialized = true;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"WebView2 initialization failed: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Initialize WebView2 synchronously (blocks until complete)
        /// </summary>
        public void Initialize(object hostObject = null, string hostObjectName = "config")
        {
            if (_isInitialized) return;

            try
            {
                WaitPumpingMessages(_helper.InitializeAsync(hostObject, hostObjectName));
                _isInitialized = true;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"WebView2 initialization failed: {ex.Message}", ex);
            }
        }

        public bool IsInitialized => _isInitialized;

        /// <summary>
        /// Adds a script that runs in every page before the page's own scripts. Call before navigating.
        /// </summary>
        public Task AddScriptOnDocumentCreatedAsync(string script) => _helper.AddScriptOnDocumentCreatedAsync(script);

        /// <summary>
        /// Navigate to URL synchronously
        /// </summary>
        public void Navigate(string url)
        {
            if (!_isInitialized)
                throw new InvalidOperationException("WebView2 must be initialized before navigation");

            _helper.Navigate(url);
        }

        /// <summary>
        /// Execute JavaScript synchronously
        /// </summary>
        public string ExecuteScript(string script)
        {
            if (!_isInitialized)
                throw new InvalidOperationException("WebView2 must be initialized before executing scripts");

            return WaitPumpingMessages(_helper.ExecuteScriptAsync(script));
        }

        /// <summary>
        /// Invoke JavaScript function synchronously (replaces browser.Document.InvokeScript)
        /// </summary>
        public object InvokeScript(string functionName, params string[] args)
        {
            if (!_isInitialized) return null;

            try
            {
                var result = WaitPumpingMessages(_helper.InvokeScriptAsync(functionName, args));
                // ExecuteScriptAsync returns the result JSON-encoded. The legacy WebBrowser.InvokeScript returned the
                // JavaScript value itself, so decode strings (otherwise "abc" comes back as "\"abc\"").
                if (result == null || result == "null" || result == "undefined") return null;
                if (result.StartsWith("\"")) return JsonConvert.DeserializeObject<string>(result);
                return result;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"InvokeScript error: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Calls a page function without waiting for it, for calls whose result is not needed. WebView2 runs scripts
        /// in the order they are sent, so posted calls and later synchronous calls keep their order. Unlike
        /// InvokeScript, the UI thread does not process other messages (keys, timers) in the middle of the call.
        /// </summary>
        public void PostScript(string functionName, params string[] args)
        {
            PostRaw(WebView2Helper.BuildCall(functionName, args));
        }

        /// <summary>Runs a script without waiting for it (see PostScript).</summary>
        public void PostRaw(string script)
        {
            if (!_isInitialized) return;
            CoreWebView2 core = _webView.IsDisposed ? null : _webView.CoreWebView2;
            if (core == null) return;
            Task<string> task;
            try
            {
                task = core.ExecuteScriptAsync(script);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"PostScript error: {ex.Message}");
                return;
            }
            task.ContinueWith(t => System.Diagnostics.Debug.WriteLine($"PostScript error: {t.Exception?.GetBaseException().Message}"),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        /// <summary>
        /// Set innerHTML synchronously
        /// </summary>
        public void SetInnerHTML(string elementId, string html)
        {
            if (!_isInitialized) return;
            WaitPumpingMessages(_helper.SetInnerHTMLAsync(elementId, html));
        }

        /// <summary>
        /// Get innerHTML synchronously
        /// </summary>
        public string GetInnerHTML(string elementId)
        {
            if (!_isInitialized) return null;
            return WaitPumpingMessages(_helper.GetInnerHTMLAsync(elementId));
        }

        /// <summary>
        /// Set innerText synchronously
        /// </summary>
        public void SetInnerText(string elementId, string text)
        {
            if (!_isInitialized) return;
            WaitPumpingMessages(_helper.SetInnerTextAsync(elementId, text));
        }

        /// <summary>
        /// Get element value synchronously
        /// </summary>
        public string GetElementValue(string elementId)
        {
            if (!_isInitialized) return null;
            return WaitPumpingMessages(_helper.GetElementValueAsync(elementId));
        }

        /// <summary>
        /// Set element value synchronously
        /// </summary>
        public void SetElementValue(string elementId, string value)
        {
            if (!_isInitialized) return;
            WaitPumpingMessages(_helper.SetElementValueAsync(elementId, value));
        }

        /// <summary>
        /// Get element attribute synchronously
        /// </summary>
        public string GetElementAttribute(string elementId, string attributeName)
        {
            if (!_isInitialized) return null;
            return WaitPumpingMessages(_helper.GetElementAttributeAsync(elementId, attributeName));
        }

        /// <summary>
        /// Set element attribute synchronously
        /// </summary>
        public void SetElementAttribute(string elementId, string attributeName, string value)
        {
            if (!_isInitialized) return;
            WaitPumpingMessages(_helper.SetElementAttributeAsync(elementId, attributeName, value));
        }

        /// <summary>
        /// Get a DOM property of an element synchronously (null if the element or property is missing)
        /// </summary>
        public string GetElementProperty(string elementId, string propertyName)
        {
            if (!_isInitialized) return null;
            return WaitPumpingMessages(_helper.GetElementPropertyAsync(elementId, propertyName));
        }

        /// <summary>
        /// Set a DOM property of an element synchronously
        /// </summary>
        public void SetElementProperty(string elementId, string propertyName, object value)
        {
            if (!_isInitialized) return;
            WaitPumpingMessages(_helper.SetElementPropertyAsync(elementId, propertyName, value));
        }

        /// <summary>
        /// Get element by ID synchronously. Like the legacy Document.GetElementById, returns null if there is no
        /// such element (callers rely on that, e.g. setDomValue for settings that are not on the page).
        /// </summary>
        public WebView2Element GetElementById(string elementId)
        {
            if (!_isInitialized) return null;
            if (!WaitPumpingMessages(_helper.ElementExistsAsync(elementId))) return null;
            return new WebView2Element(this, elementId);
        }

        /// <summary>
        /// Get elements by tag name synchronously
        /// </summary>
        public WebView2ElementCollection GetElementsByTagName(string tagName)
        {
            if (!_isInitialized) return new WebView2ElementCollection(this, new string[0]);

            // Get all element IDs with this tag name
            var script = $@"
                (function() {{
                    var elements = document.getElementsByTagName({JsonConvert.SerializeObject(tagName)});
                    var ids = [];
                    for (var i = 0; i < elements.length; i++) {{
                        if (!elements[i].id) {{
                            elements[i].id = 'auto_id_' + i + '_' + Date.now();
                        }}
                        ids.push(elements[i].id);
                    }}
                    return ids;
                }})();
            ";

            var result = ExecuteScript(script);
            var ids = JsonConvert.DeserializeObject<string[]>(result);
            return new WebView2ElementCollection(this, ids);
        }

        /// <summary>
        /// Get document HTML synchronously
        /// </summary>
        public string GetDocumentHTML()
        {
            if (!_isInitialized) return null;
            return WaitPumpingMessages(_helper.GetDocumentHTMLAsync());
        }

        /// <summary>
        /// Get checked state of checkbox/radio synchronously
        /// </summary>
        public bool GetElementChecked(string elementId)
        {
            if (!_isInitialized) return false;
            return WaitPumpingMessages(_helper.GetElementCheckedAsync(elementId));
        }

        /// <summary>
        /// Get radio button value synchronously
        /// </summary>
        public string GetRadioValue(string containerElementId)
        {
            if (!_isInitialized) return null;
            return WaitPumpingMessages(_helper.GetRadioValueAsync(containerElementId));
        }

        /// <summary>
        /// Access to underlying WebView2 control
        /// </summary>
        public WebView2 WebView => _webView;

        /// <summary>
        /// Access to CoreWebView2
        /// </summary>
        public CoreWebView2 CoreWebView2 => _webView?.CoreWebView2;
    }

    /// <summary>
    /// Wrapper to emulate HtmlElement for WebView2
    /// </summary>
    public class WebView2Element
    {
        private readonly WebView2SyncWrapper _wrapper;
        private readonly string _elementId;

        public WebView2Element(WebView2SyncWrapper wrapper, string elementId)
        {
            _wrapper = wrapper;
            _elementId = elementId;
        }

        public string Id => _elementId;

        /// <summary>Like the legacy HtmlElement.GetAttribute: an empty string (not null) if the attribute is missing.</summary>
        public string GetAttribute(string attributeName)
        {
            return _wrapper.GetElementAttribute(_elementId, attributeName) ?? "";
        }

        /// <summary>
        /// Like the legacy (IE) HtmlElement.SetAttribute, "checked" and "value" change the live state of the control,
        /// not only its initial HTML attribute (which Chromium ignores once the user has changed the control).
        /// For "checked", an empty string or "false" unchecks.
        /// </summary>
        public void SetAttribute(string attributeName, string value)
        {
            switch (attributeName)
            {
                case "checked":
                    _wrapper.SetElementProperty(_elementId, "checked", !string.IsNullOrEmpty(value) && value != "false");
                    break;
                case "value":
                    _wrapper.SetElementProperty(_elementId, "value", value ?? "");
                    break;
                default:
                    _wrapper.SetElementAttribute(_elementId, attributeName, value);
                    break;
            }
        }

        public string InnerText
        {
            get => _wrapper.GetElementProperty(_elementId, "innerText");
            set => _wrapper.SetInnerText(_elementId, value);
        }

        public string InnerHtml
        {
            get => _wrapper.GetInnerHTML(_elementId);
            set => _wrapper.SetInnerHTML(_elementId, value);
        }

        // DOM properties, not attributes (getAttribute("tagName") is always null)
        public string OuterHtml => _wrapper.GetElementProperty(_elementId, "outerHTML");

        public string TagName => _wrapper.GetElementProperty(_elementId, "tagName");
    }

    /// <summary>
    /// Wrapper to emulate HtmlElementCollection for WebView2
    /// </summary>
    public class WebView2ElementCollection : System.Collections.IEnumerable
    {
        private readonly WebView2SyncWrapper _wrapper;
        private readonly string[] _elementIds;

        public WebView2ElementCollection(WebView2SyncWrapper wrapper, string[] elementIds)
        {
            _wrapper = wrapper;
            _elementIds = elementIds ?? new string[0];
        }

        public int Count => _elementIds.Length;

        public WebView2Element this[int index]
        {
            get
            {
                if (index < 0 || index >= _elementIds.Length)
                    throw new IndexOutOfRangeException();
                return new WebView2Element(_wrapper, _elementIds[index]);
            }
        }

        public System.Collections.IEnumerator GetEnumerator()
        {
            foreach (var id in _elementIds)
            {
                yield return new WebView2Element(_wrapper, id);
            }
        }
    }
}
