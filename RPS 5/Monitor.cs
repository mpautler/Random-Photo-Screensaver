using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Collections;
using Newtonsoft.Json;
using System.Security.Principal;
using Microsoft.VisualBasic;

namespace RPS {
    // Note: ComVisible removed - WebView2 host objects should use dedicated COM-visible classes
    // instead of marking the entire Form as COM visible, which causes issues in .NET Core/.NET 10
    public partial class Monitor : Form {
        static Random rnd = new Random();
        private int id;
        private Screensaver screensaver;

        // WebView2 wrapper for browser operations
        internal WebView2SyncWrapper browser;
        private bool _isInitializing = false; // Guard against double Load event

        public string info = "";
        private string priorityInfo = "";
        /// <summary>The message on screen was shown without fading, so the next slide clears it.</summary>
        private bool infoPersistent = false;
        /// <summary>The file the current slide was loaded from: the photo, or its converted copy (RAW, HEIC).</summary>
        private string shownFile;
        /// <summary>The address the page loaded it from.</summary>
        internal string shownUrl;
        /// <summary>Layouts of the collage, when the slides are shown in one.</summary>
        private readonly CollagePlan collagePlan = new CollagePlan();

        // Random photo history
        public List<long> history;
        public int historyPointer = -1;
        //public int historyOffset = 0;

        // Random image id of which offset is calculated
        public long seedImageId;

        public int offset = 0;

        public bool paused = false;

        public bool panoramaPart = false;

        public DataRow currentImage;
        private int resetFilterCount = 0;
        //string metadata;
        public MetadataTemplate quickMetadata;
        Hashtable imageSettings = new Hashtable();
        /// <summary>Whether quickMetadata belongs to the current photo, and what went wrong reading it.</summary>
        private bool hasMetadata = false;
        private string metadataMessage;

        #region Win32 API functions

        [DllImport("user32.dll")]
        public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        static extern bool GetClientRect(IntPtr hWnd, out Rectangle lpRect);

        #endregion

        /// <summary>URL the monitor page loads a photo or video from (served by PhotoServer, any drive or network share)</summary>
        private string ConvertFilePathToVirtualUrl(string filePath) {
            if (string.IsNullOrEmpty(filePath) || !Path.IsPathFullyQualified(filePath) && !ImmichPath.Is(filePath)) return filePath;
            return PhotoServer.UrlFor(filePath);
        }

        public bool RunningFromRPS() {
            return true;
        }

        public Monitor(int id, Screensaver screensaver) {
            InitializeComponent();

            // Initialize WebView2 wrapper
            browser = new WebView2SyncWrapper(this.webView);

            this.screensaver = screensaver;
            this.id = id;
            this.screenNumber = id + 1;
            this.Text = "Monitor " + Convert.ToString(this.id+1) + " " + AppSettings.Name;
            this.history = new List<long>();

            // Use Load event instead of Shown - Shown doesn't fire reliably in screensaver mode
            this.Load += Monitor_Load;
        }

        private async void Monitor_Load(object sender, EventArgs e) {
            // Guard against double Load event firing
            if (_isInitializing) {
                Debug.WriteLine($"[Monitor {this.id}] Monitor_Load already in progress, ignoring duplicate call");
                return;
            }

            _isInitializing = true;
            Debug.WriteLine($"[Monitor {this.id}] Monitor_Load event fired");

            // Small delay to let form finish initializing
            await Task.Delay(50);

            Debug.WriteLine($"[Monitor {this.id}] Starting WebView2 initialization");
            try {
                await PerformWebView2Initialization();
            } catch (Exception ex) when (this.IsPreviewGone()) {
                Debug.WriteLine($"[Monitor {this.id}] Preview closed during initialization: {ex.Message}");
                if (!this.IsDisposed) this.Close();
            } catch (Exception ex) when (this.IsClosing()) {
                Debug.WriteLine($"[Monitor {this.id}] Closed during initialization: {ex.Message}");
            } catch (Exception ex) {
                Debug.WriteLine($"[Monitor {this.id}] Init exception: {ex.Message}");
                MessageBox.Show($"Error initializing Monitor: {ex.Message}\n\n{ex.StackTrace}");
            }
        }

        private async Task PerformWebView2Initialization() {
            try {
                Debug.WriteLine($"[Monitor {this.id}] ======== PerformWebView2Initialization START ========");
                Debug.WriteLine($"[Monitor {this.id}] Call stack:\n{Environment.StackTrace}");

                this.webView.CoreWebView2InitializationCompleted += (s, args) => {
                    Debug.WriteLine($"[Monitor {this.id}] CoreWebView2InitializationCompleted - IsSuccess: {args.IsSuccess}");
                    if (!args.IsSuccess) {
                        Debug.WriteLine($"[Monitor {this.id}] CoreWebView2 init error: {args.InitializationException?.Message}");
                    }
                };

                // Initialize WebView2 asynchronously with a COM-visible host object
                var hostObject = new MonitorHostObject(this);
                await browser.InitializeAsync(hostObject, "monitor");
                Debug.WriteLine($"[Monitor {this.id}] WebView2 initialized");

                // DON'T await anything else - just set up and navigate synchronously from here
                Debug.WriteLine($"[Monitor {this.id}] CoreWebView2 null? {this.webView.CoreWebView2 == null}");
                Debug.WriteLine($"[Monitor {this.id}] WebView Handle: {this.webView.Handle}");
                Debug.WriteLine($"[Monitor {this.id}] Current Source: {this.webView.CoreWebView2?.Source}");

                #if DEBUG
                // Enable DevTools in debug builds
                // Access via edge://inspect or right-click context menu
                this.webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
                this.webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                Debug.WriteLine($"[Monitor {this.id}] DevTools enabled - right-click to open or navigate to edge://inspect");

                // Optionally auto-open DevTools on first monitor
                if (this.id == 0) {
                    this.webView.CoreWebView2.OpenDevToolsWindow();
                    Debug.WriteLine($"[Monitor {this.id}] DevTools window opened automatically");
                }
                #endif

                // Set up virtual host name mapping for local files
                string monitorHtmlPath = Constants.getDataFolder(Constants.MonitorHtmlFile);
                string dataFolder = Path.GetDirectoryName(monitorHtmlPath);
                Debug.WriteLine($"[Monitor {this.id}] Monitor HTML full path: {monitorHtmlPath}");
                Debug.WriteLine($"[Monitor {this.id}] Data folder: {dataFolder}");
                Debug.WriteLine($"[Monitor {this.id}] File exists: {File.Exists(monitorHtmlPath)}");

                this.webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    $"rps-monitor{this.id}.local",  // Unique virtual host per monitor
                    dataFolder, 
                    Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                Debug.WriteLine($"[Monitor {this.id}] Virtual host mapping set: rps-monitor{this.id}.local -> {dataFolder}");

                // Photos and videos are served by PhotoServer (WebView2 blocks file:// URLs)
                PhotoServer.Register(this.webView.CoreWebView2);

                // The user's custom.monitor.css, after monitor.css so it overrides it
                string customCss = Constants.findCustomMonitorCss();
                if (customCss != null) {
                    this.webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                        "rps-custom.local", Path.GetDirectoryName(customCss), Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                    await browser.AddScriptOnDocumentCreatedAsync(CustomCssScript("https://rps-custom.local/" + Uri.EscapeDataString(Constants.CustomMonitorCssFile)));
                }

                // Recreate IE's window.external before monitor.js runs
                await browser.AddScriptOnDocumentCreatedAsync(WebView2Helper.BuildExternalShimScript("monitor", typeof(MonitorHostObject)));

                // Keyboard and mouse input goes to WebView2's own window (in the browser process), so the form's
                // PreviewKeyDown and the application's mouse message filter never see it. Forward it from the page.
                await browser.AddScriptOnDocumentCreatedAsync(InputForwardingScript);
                this.webView.CoreWebView2.WebMessageReceived += WebView_WebMessageReceived;
                // Stop the browser acting on its own shortcuts (F5 reload, Ctrl+P print, ...) in the slideshow
                this.webView.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;

                // Use the WinForms control's NavigationCompleted event (like Config does)
                this.webView.NavigationCompleted += WebView_NavigationCompleted;
                Debug.WriteLine($"[Monitor {this.id}] NavigationCompleted handler attached");


                Debug.WriteLine($"[Monitor {this.id}] About to navigate...");

                // Navigate using unique virtual host name (this is the correct approach for WebView2)
                string url = $"https://rps-monitor{this.id}.local/{Constants.MonitorHtmlFile}";
                Debug.WriteLine($"[Monitor {this.id}] Navigating to: {url}");

                try {
                    this.webView.CoreWebView2.Navigate(url);
                    Debug.WriteLine($"[Monitor {this.id}] Navigation initiated via CoreWebView2.Navigate()");
                } catch (Exception navEx) {
                    Debug.WriteLine($"[Monitor {this.id}] Navigation failed: {navEx.Message}");
                    throw;
                }

                Debug.WriteLine($"[Monitor {this.id}] PerformWebView2Initialization complete, will wait for NavigationCompleted event");
            }
            catch (Exception ex) when (this.IsPreviewGone()) {
                // The preview box closed while WebView2 was starting: nothing to report, just exit
                Debug.WriteLine($"[Monitor {this.id}] Preview closed during initialization: {ex.Message}");
                if (!this.IsDisposed) this.Close();
            }
            catch (Exception ex) when (this.IsClosing()) {
                // A key or a moving mouse ended the screensaver while WebView2 was starting, which then fails with
                // E_ABORT. Nothing to report: a dialog here would also keep the program running
                Debug.WriteLine($"[Monitor {this.id}] Closed during initialization: {ex.Message}");
            }
            catch (Exception ex) {
                Debug.WriteLine($"[Monitor {this.id}] ERROR: {ex.Message}");
                Debug.WriteLine($"[Monitor {this.id}] Stack trace: {ex.StackTrace}");
                if (this.previewParent != IntPtr.Zero) {
                    // Inside another program's window (/t): never put a dialog over it
                    if (!this.IsDisposed) this.Close();
                    return;
                }
                MessageBox.Show($"Failed to initialize WebView2: {ex.Message}\n\nPlease ensure WebView2 Runtime is installed.",
                    "WebView2 Initialization Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        public Monitor(Rectangle Bounds, int id, Screensaver screensaver): this(Bounds, id, id + 1, screensaver) {
        }

        /// <param name="id">Position among the monitors showing photos (0 leads: sync, same image, panoramas).</param>
        /// <param name="screenNumber">The screen's number in Windows' order (1 = first screen); its settings are stored under it.</param>
        public Monitor(Rectangle Bounds, int id, int screenNumber, Screensaver screensaver): this(id, screensaver) {
            this.screenBounds = Bounds;
            this.Bounds = Bounds;
            this.screenNumber = screenNumber;
            this.Text = "Monitor " + screenNumber + " " + AppSettings.Name;
        }

        /// <summary>
        /// The screen this monitor shows photos on, 1 for Windows' first screen. Per-monitor settings (clockM2, historyM1,
        /// ...) and the number shown by I and 1-9 use it. It differs from id + 1 when a screen before it shows no photos
        /// (see <see cref="MonitorDisplay"/>).
        /// </summary>
        public int screenNumber;

        /// <summary>The screen this monitor covers in the screensaver (empty for the preview box).</summary>
        private Rectangle screenBounds = Rectangle.Empty;

        /// <summary>
        /// Windows are created at the main display's scale. On a screen with another scale (e.g. 150% beside 100%),
        /// Windows sends a DPI change and WinForms resizes the window by the scale difference, so it became larger than
        /// the screen and the photo was off centre and cut off. Every resize goes through here, so keep it covering
        /// exactly its screen.
        /// </summary>
        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified) {
            if (this.screenBounds.IsEmpty) base.SetBoundsCore(x, y, width, height, specified);
            else base.SetBoundsCore(this.screenBounds.X, this.screenBounds.Y, this.screenBounds.Width, this.screenBounds.Height, BoundsSpecified.All);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            base.OnDpiChanged(e);
            // In case the new size was applied without SetBoundsCore
            if (!this.screenBounds.IsEmpty && this.Bounds != this.screenBounds) this.Bounds = this.screenBounds;
        }

        public Monitor(IntPtr previewHwnd, int id, Screensaver screensaver): this(id, screensaver) {
            SetParent(this.Handle, previewHwnd);
            SetWindowLong(this.Handle, -16, new IntPtr(GetWindowLong(this.Handle, 0) | 0x40000000));

            // Place our window inside the parent
            Rectangle ParentRect;
            GetClientRect(previewHwnd, out ParentRect);
            Size = ParentRect.Size;

            // Close when the preview box goes away. Closing the box destroys this window with it, but only once it is
            // attached; if the box closed while RPS was starting (e.g. clicking through screensavers in Screen Saver
            // Settings), SetParent fails and RPS would otherwise keep running unseen.
            this.previewParent = previewHwnd;
            this.previewWatchdog = new System.Windows.Forms.Timer { Interval = 250 };
            this.previewWatchdog.Tick += (s, e) => {
                if (IsWindow(this.previewParent)) return;
                this.previewWatchdog.Stop();
                Debug.WriteLine($"[Monitor {this.id}] Preview window gone, closing");
                if (!this.IsDisposed) this.Close();
            };
            this.previewWatchdog.Start();
            this.FormClosed += (s, e) => this.previewWatchdog.Dispose();
        }

        /// <summary>True in preview mode once the preview box (the parent window) no longer exists.</summary>
        private bool IsPreviewGone() {
            return this.previewParent != IntPtr.Zero && (this.IsDisposed || !IsWindow(this.previewParent));
        }

        /// <summary>True once this window is closed or the whole program is closing.</summary>
        private bool IsClosing() {
            return this.IsDisposed || this.Disposing || this.screensaver.applicationClosing;
        }

        private IntPtr previewParent;
        private System.Windows.Forms.Timer previewWatchdog;

        [DllImport("user32.dll")]
        static extern bool IsWindow(IntPtr hWnd);

        OnScreenLayout onScreenLayout() {
            Config config = this.screensaver.config;
            return OnScreenLayout.Parse(config.hasPersistantKey(OnScreenLayout.SettingKey) ? config.getPersistantString(OnScreenLayout.SettingKey) : null);
        }

        /// <summary>The current photo's details for the layout: item id and HTML (see showItems in monitor.js).</summary>
        Dictionary<string, string> onScreenValues() {
            if (!this.hasMetadata) return new Dictionary<string, string>();
            Config config = this.screensaver.config;
            OnScreenLayout layout = this.onScreenLayout();
            var values = QuickMetadataItems.Values(this.quickMetadata.metadata, layout.Details, config.hasPersistantKey("quickMetadataDateFormat") ? config.getPersistantString("quickMetadataDateFormat") : null);
            if (layout.Has(OnScreenLayout.Template)) values[OnScreenLayout.Template] = this.quickMetadata.fillTemplate(Utils.HtmlDecode(config.getPersistantString("quickMetadata")));
            return values;
        }

        /// <summary>Shows the layout and the current photo's details again after a change in the settings.</summary>
        public void refreshOnScreen() {
            this.PostScript("setLayout", this.onScreenLayout().ToJson());
            this.PostScript("showItems", JsonConvert.SerializeObject(this.onScreenValues()), this.metadataMessage ?? "");
        }

        public void defaultShowHide() {
            this.PostScript("setLayout", this.onScreenLayout().ToJson());
            this.PostScript("setBackgroundColour", new string[] { Convert.ToString(this.screensaver.config.getPersistant("backgroundColour")) });
            this.PostScript("toggle", new string[] { "#quickMetadata", Convert.ToString(this.screensaver.config.getPersistantBool("showQuickMetadataM" + this.screenNumber)) });
            this.PostScript("toggle", new string[] { "#filename", Convert.ToString(this.screensaver.config.getPersistantBool("showFilenameM" + this.screenNumber)) });
            this.PostScript("toggle", new string[] { "#filename .root", Convert.ToString(this.screensaver.config.getPersistantBool("showPathRoot")) });
            this.PostScript("toggle", new string[] { "#filename .subfolders", Convert.ToString(this.screensaver.config.getPersistantBool("showPathSubfolders")) });
            this.PostScript("toggle", new string[] { "#filename .filename", Convert.ToString(this.screensaver.config.getPersistantBool("showPathFilename")) });
            this.PostScript("toggle", new string[] { "#filename .extension", Convert.ToString(this.screensaver.config.getPersistantBool("showPathExtension")) });
            this.PostScript("toggle", new string[] { "#indexprogress", Convert.ToString(this.screensaver.config.getPersistantBool("showIndexProgressM" + this.screenNumber)) });

            string clockType = this.screensaver.config.getPersistantString("clockM" + this.screenNumber);
            if (clockType == null) clockType = "none";
            this.PostScript("toggle", new string[] { "#clock", Convert.ToString(!clockType.Equals("none")) });
            this.PostScript("setClockType", new string[] { clockType });
            this.PostScript("setClockFormat", new string[] { this.screensaver.config.getPersistantString("clockFormatM" + this.screenNumber) });
        }

        /// <summary>
        /// Posts keyboard and mouse input from the page to WebView_WebMessageReceived.
        /// </summary>
        internal const string InputForwardingScript = WebView2Helper.KeyForwardingScript + @"
(function() {
    var webview = window.chrome && window.chrome.webview;
    if (!webview) return;
    function post(message) { try { webview.postMessage(message); } catch (e) { } }
    window.addEventListener('mousemove', function() { post({ type: 'mousemove' }); }, true);
    window.addEventListener('mouseup', function(e) { post({ type: 'mouseup', button: e.button }); }, true);
})();
";

        /// <summary>Adds a stylesheet at the end of the page head (after the page's own stylesheets).</summary>
        internal static string CustomCssScript(string href) {
            return "document.addEventListener('DOMContentLoaded', function() { var l = document.createElement('link'); " +
                "l.rel = 'stylesheet'; l.href = " + JsonConvert.SerializeObject(href) + "; document.head.appendChild(l); });";
        }

        private void WebView_WebMessageReceived(object sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e) {
            string json = e.WebMessageAsJson;
            // Handlers may call back into the pages synchronously, so run them after this WebView2 event returns
            this.BeginInvoke(new Action(() => this.onPageInput(json)));
        }

        private void onPageInput(string json) {
            if (WebView2Helper.TryParseKeyDown(json, out Keys key)) {
                this.screensaver.KeyDownFromPage(key);
                return;
            }
            Newtonsoft.Json.Linq.JObject message;
            try {
                message = Newtonsoft.Json.Linq.JObject.Parse(json);
            } catch (Newtonsoft.Json.JsonException) {
                return;
            }
            switch ((string)message["type"]) {
                case "mousemove":
                    // Same as the application's mouse message filter: compare real screen positions
                    this.screensaver.MouseMove(this, new MouseEventArgs(MouseButtons.None, 0, Control.MousePosition.X, Control.MousePosition.Y, 0));
                    break;
                case "mouseup":
                    MouseButtons button = (int)message["button"] == 2 ? MouseButtons.Right : MouseButtons.Left;
                    this.screensaver.MouseClickFromPage(new MouseEventArgs(button, 1, Control.MousePosition.X, Control.MousePosition.Y, 0));
                    break;
            }
        }

        private void WebView_NavigationCompleted(object sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e) {
            // WebView2 holds back its callbacks while one of its event handlers is running, so the synchronous
            // browser calls in onPageLoaded would deadlock here. Run them right after this handler returns.
            bool isSuccess = e.IsSuccess;
            var webErrorStatus = e.WebErrorStatus;
            this.BeginInvoke(new Action(() => {
                // The window can close before or during page setup (e.g. the Screen Saver Settings preview is closed or
                // restarted while the page loads); there is nothing left to set up then.
                if (this.IsWindowGone()) return;
                try {
                    this.onPageLoaded(isSuccess, webErrorStatus);
                } catch (Exception ex) when (this.IsWindowGone()) {
                    Debug.WriteLine($"[Monitor {this.id}] Window closed during page setup: {ex.Message}");
                }
            }));
        }

        private bool IsWindowGone() {
            return this.IsDisposed || this.Disposing || this.webView == null || this.webView.IsDisposed || this.webView.CoreWebView2 == null;
        }

        private void onPageLoaded(bool isSuccess, Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus webErrorStatus) {
            Debug.WriteLine($"[Monitor {this.id}] WebView_NavigationCompleted - IsSuccess: {isSuccess}");

            if (!isSuccess) {
                Debug.WriteLine($"[Monitor {this.id}] Navigation failed: {webErrorStatus}");
                MessageBox.Show($"Navigation failed: {webErrorStatus}", "Navigation Error");
                return;
            }

            Debug.WriteLine($"[Monitor {this.id}] Navigation succeeded, Source: {this.webView.Source}");

            // window.external is installed before the page's scripts run (see PerformWebView2Initialization)

            // Check if correct document loaded (not about:blank)
            if (this.webView.Source != null && this.webView.Source.Segments.Last().Equals(Constants.MonitorHtmlFile)) {
                Debug.WriteLine($"[Monitor {this.id}] Correct document loaded: {Constants.MonitorHtmlFile}");

                string classes = "monitor" + this.screenNumber;
                if (this.screensaver.monitors.Length > 1) classes += " multimonitor";
                if (this.screensaver.readOnly) classes += " readonly";
                Debug.WriteLine($"[Monitor {this.id}] Setting body classes: {classes}");

                // Set body classes using the Config helper
                this.screensaver.config.SetWebViewBodyClasses(this.browser, this.screensaver.action, classes);

                // Set identify element
                browser.PostRaw("var e = document.getElementById(\"identify\"); if (e) e.innerText = " + JsonConvert.SerializeObject(Convert.ToString(this.screenNumber)) + ";");

                // Focus webView to ensure key strokes are captured
                this.webView.Focus();

                // Remove form's PreviewKeyDown to avoid duplicated keys
                this.PreviewKeyDown -= this.screensaver.PreviewKeyDown;

                // Set defaults for monitor.html
                if (this.screensaver.config.persistantLoaded()) {
                    Debug.WriteLine($"[Monitor {this.id}] Calling defaultShowHide()");
                    this.defaultShowHide();
                }

                Debug.WriteLine($"[Monitor {this.id}] Calling showImage(true)");
                this.showImage(true);

                // NOW start the timer after everything is ready
                Debug.WriteLine($"[Monitor {this.id}] Starting timer with interval 1ms");
                this.timer.Interval = 1;
                this.startTimer();

                Debug.WriteLine($"[Monitor {this.id}] WebView_NavigationCompleted complete");
            } else {
                Debug.WriteLine($"[Monitor {this.id}] Wrong document loaded or null source");
            }
        }

        public void startTimer() {
            if (this.id == 0 || !this.screensaver.config.syncMonitors()) this.timer.Start();
            this.paused = false;
        }

        public string showInfoOnMonitor(string info) {
            return this.showInfoOnMonitor(info, false, true);
        }

        public string showInfoOnMonitor(string info, bool highPriority) {
            return this.showInfoOnMonitor(info, highPriority, true);
        }

        public string showInfoOnMonitor(string info, bool highPriority, bool fade) {
            string previousInfo;
            if (highPriority) {
                previousInfo = this.priorityInfo;
                this.priorityInfo = info;
                try {
                    this.browser.PostScript("showPriorityInfo", info, Convert.ToString(fade));
                } catch (Exception e) {
                    Debug.WriteLine("showInfoOnMonitor " + e.Message);
                    // TODO: log to debug file?
                    Debug.WriteLine(info);
                }
            } else {
                previousInfo = this.info;
                this.info = info;
                this.infoPersistent = !fade && !string.IsNullOrEmpty(info);
                this.browser.PostScript("showInfo", info, Convert.ToString(fade));
            }
            return previousInfo;
        }

        public void downloadProgressIndicator(int i) {
            this.browser.PostScript("downloadProgressIndicator", Convert.ToString(i));
        }

        public void hideUpdateInfo() {
            this.browser.PostScript("hideUpdateInfo");
        }

        public void showUpdateInfo(string info) {
            this.browser.PostScript("showUpdateInfo", info);
        }

        public long imageId() {
            if (this.currentImage != null) {
                return Convert.ToInt32(this.currentImage["id"]);
            }
            return -1;
        }

        public string imagePath() {
            if (this.currentImage != null) {
                return Convert.ToString(this.currentImage["path"]);
            }
            return null;
        }
/*
        public void showMetadataOnMonitor(string metadata) {
            this.quickMetadata = new MetadataTemplate(metadata, Convert.ToString(this.screensaver.config.getPersistant("quickMetadata")));
            string md = this.quickMetadata.fillTemplate();
            if (md != null || md != "") {
                if (this.browser.InvokeRequired) {
                    this.browser.InvokeScript("showMetadata", Convert.ToString(md));
                } else {
                    this.browser.InvokeScript("showMetadata", Convert.ToString(md));
                }

            }
        }*/

        public Object InvokeScript(string script, params string[] parameters) {
            return this.browser.InvokeScript(script, parameters);
        }

        /// <summary>Calls a monitor page function without waiting (see WebView2SyncWrapper.PostScript).</summary>
        public void PostScript(string script, params string[] parameters) {
            this.browser.PostScript(script, parameters);
        }

        public bool backupImageCheck(bool backItUp) {
            bool backedUp = true; // default to true to enable save without backup option
            if (backItUp) {
                if (!File.Exists(Convert.ToString(this.currentImage["path"]) + ".bak")) {
                    try {
                        // Copy if file doesn't exists
                        File.Copy(Convert.ToString(this.currentImage["path"]), Convert.ToString(this.currentImage["path"]) + ".bak");
                    } catch (Exception e) {
                        this.showInfoOnMonitor(e.Message, true);
                        backedUp = false;
                    }
                }
            }
            return backedUp;
        }

        public void rotateImage(int deg) {
            //deg = ;
            //Console.WriteLine("exifRotate: " + this.imageSettings["exifRotate"]);
            this.imageSettings["exifRotate"] = (deg + Convert.ToInt32(this.imageSettings["exifRotate"])) % 360;
            this.resizeRatio(Convert.ToInt32(this.imageSettings["exifRotate"]));
            this.browser.PostScript("setImageRotation", Convert.ToString(this.imageSettings["exifRotate"]), this.imageSettings["resizeRatio"].ToString());

            // Photos in Immich are only turned on the screen: RPS has no access to their files
            if (this.screensaver.config.getPersistantBool("saveExifOnRotation") && !ImmichPath.Is(this.imagePath())) {
                bool backedUp = backupImageCheck(this.screensaver.config.getPersistantBool("backupExifOnRotation"));

                if (backedUp) {
                    int[] rotate90 = { 1, 8, 3, 6, 1, 0, 2, 7, 4, 5, 2 };
                    int[] rotate180 = { 1, 3, 1, 2, 4, 2, 5, 7, 5, 6, 8, 6 };
                    int orientation = 1;
                    // Try reading orientation from file to ensure it's up to date
                    try {
                        orientation = Convert.ToByte(this.screensaver.fileNodes.exifToolCommand(Convert.ToString(this.currentImage["path"]) + "\n-Orientation#").Replace("Orientation\t", ""));
                    } catch (Exception) {
                        orientation = 1;
                        if (this.quickMetadata.metadata.ContainsKey("orientation#")) {
                            orientation = Convert.ToByte(this.quickMetadata.metadata["orientation#"]);
                        }
                    }

                    int i = 0;
                    int newOrientation = orientation;
                    if (deg == 180) {
                        while (rotate180[i] != orientation) i++;
                        newOrientation = rotate180[i + 1];
                    } else {
                        while (rotate90[i] != orientation) i++;
                        if (deg == 90) i--; else i++;
                        if (i < 0) i = 3;
                        newOrientation = rotate90[i];
                    }
                    try {
                        // Save orientation to file
                        this.screensaver.fileNodes.exifToolCommand(Convert.ToString(this.currentImage["path"]) + "\n-P\n-overwrite_original\n-n\n-Orientation=" + newOrientation);
                        if (this.imageSettings.ContainsKey("rawCached")) {
                            File.Delete(Convert.ToString(this.imageSettings["rawCached"]));
                        } else {
                            // Update metadata in DB
                            string meta = this.screensaver.fileNodes.exifToolGetMetadata(Convert.ToString(this.currentImage["path"]) + Constants.ExifToolMetadataOptions, Convert.ToInt32(this.currentImage["id"]));
                            this.screensaver.fileNodes.addMetadataToDB(Convert.ToInt32(this.currentImage["id"]), meta);
                        }
                    } catch (Exception e) {
                        this.showInfoOnMonitor(e.Message, true);
                        backedUp = false;
                    }
                    this.showInfoOnMonitor(this.info + "<br/>File saved", true);
                }
            }
        }

        public void rateImage(int rating) {
            if (ImmichPath.Is(this.imagePath())) {
                this.showInfoOnMonitor(rating > 0 ? "Rating the photo in Immich..." : "Removing the rating in Immich...");
                this.screensaver.changeImmichPhoto(this.id, Convert.ToInt64(this.currentImage["id"]), this.imagePath(), rating);
                return;
            }
            //deg = ;
            if (this.screensaver.config.getPersistantBool("saveExifRating")) {
                bool backedUp = backupImageCheck(this.screensaver.config.getPersistantBool("backupOnExifRating"));

                if (backedUp) {
                    try {
                        int ratingPercent = 0;
                        switch (rating) {
                            case 1: ratingPercent = 1; break;
                            case 2: ratingPercent = 25; break;
                            case 3: ratingPercent = 50; break;
                            case 4: ratingPercent = 75; break;
                            case 5: ratingPercent = 99; break;
                        }
                        // Save orientation to file
                        this.screensaver.fileNodes.exifToolCommand(Convert.ToString(this.currentImage["path"]) + "\n-P\n-overwrite_original\n-n\n-RatingPercent=" + ratingPercent + "\n-Rating=" + rating);
                        if (this.imageSettings.ContainsKey("rawCached")) {
                            File.Delete(Convert.ToString(this.imageSettings["rawCached"]));
                        } else {
                            // Update metadata in DB
                            string meta = this.screensaver.fileNodes.exifToolGetMetadata(Convert.ToString(this.currentImage["path"]) + Constants.ExifToolMetadataOptions, Convert.ToInt32(this.currentImage["id"]));
                            this.screensaver.fileNodes.addMetadataToDB(Convert.ToInt32(this.currentImage["id"]), meta);
                        }
                        this.showInfoOnMonitor("Star rating set to<br/><div class='rating r" + rating + "'>" + rating + " stars</div>", true);
                    } catch (Exception e) {
                        this.showInfoOnMonitor(e.Message, true);
                        backedUp = false;
                    }
                } else {
                    this.showInfoOnMonitor("Backup failed<br/>Star rating not set", true);
                }
            } else {
                this.showInfoOnMonitor("Ratings not enabled in settings<br/>[S > Metadata > Image rating]", true);
            }
        }

        public double resizeRatio(int rotate) {
            this.imageSettings["resizeRatio"] = 1;
            if (this.quickMetadata != null && this.quickMetadata.metadata.ContainsKey("imagewidth") && this.quickMetadata.metadata.ContainsKey("imageheight")) {
                int width;
                int height;
                try {
                    width = Convert.ToInt32(Regex.Match(this.quickMetadata.metadata["imagewidth"], @"\d+").Value);
                    height = Convert.ToInt32(Regex.Match(this.quickMetadata.metadata["imageheight"], @"\d+").Value);
                } catch (Exception e) {
                    this.showInfoOnMonitor("Error determining width/height of media:" + Environment.NewLine + e.Message);
                    return 1;
                }

                Rectangle newR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(width, height)), this.Bounds, false, false);
                Rectangle oldR;
                Rectangle coverR;
                if (rotate == 90 || rotate == 270) {
                    // The page fits the image into the boundaries before the CSS rotate transform is applied
                    // Swap width, height values
                    // Determine size ratio between un-rotated and rotated image
                    this.imageSettings["resizeRatioCover"] = null;

                    // Set reseizeRatioCover for non stretched images
                    //if (!this.screensaver.config.getPersistantBool("stretchSmallImages")) {
                        oldR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(height, width)), this.Bounds, true, false);
                        coverR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(width, height)), this.Bounds, true, true);
                        this.imageSettings["resizeRatioCover"] = (float)coverR.Width / oldR.Height;
                    //} 

                            //oldR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(height, width)), this.Bounds, false, false);
                    //coverR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(width, height)), this.Bounds, false, true);
                    // Set reseizeRatioCover for stretched images
                    //if (this.imageSettings["resizeRatioCover"] == null) this.imageSettings["resizeRatioCover"] = (float)coverR.Width / oldR.Height;

                    this.quickMetadata.metadata["imagewidth"] = Convert.ToString(height);
                    this.quickMetadata.metadata["imageheight"] = Convert.ToString(width);
                    int temp = height;
                    height = width;
                    width = temp;
                    if (width > this.Bounds.Width || height > this.Bounds.Height) {
                        if (this.screensaver.config.getPersistantString("fitTo") == "cover") this.imageSettings["resizeRatio"] = this.imageSettings["resizeRatioCover"];
                        else this.imageSettings["resizeRatio"] = (float)oldR.Height / (float)newR.Width;
                    }
                } else {
                }
                if (this.screensaver.config.getPersistantBool("stretchSmallImages") && width < this.Bounds.Width && height < this.Bounds.Height) {
                    // Check if the page will resize the image before rotation
                    float ratio = 1;
                    if ((rotate == 90 || rotate == 270) && (height < this.Bounds.Width || width < this.Bounds.Height)) {
                        newR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(height, width)), this.Bounds, false, false);
                        if (newR.Width != height) {
                            ratio = ((float)newR.Width / height);
                        }
                    }
                    //oldR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(width, height)), this.Bounds, true, false);
                    //newR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(width, height)), this.Bounds, true, true);
                    //this.imageSettings["resizeRatio"] = (float)newR.Width / width;
                    //   oldR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(width, height)), this.Bounds, true, false);
                    newR = Constants.FitIntoBounds(new Rectangle(this.Bounds.Location, new Size(width, height)), this.Bounds, true, false);
                    this.imageSettings["resizeRatio"] = ((float)newR.Width / width) / ratio;
                }
            }
            return Convert.ToDouble(this.imageSettings["resizeRatio"]);
        }

        public void readMetadataImage() {
            if (this.currentImage != null) {
                //string metadata = "";
                string rawMetadata = null;

                this.imageSettings.Clear();
                this.hasMetadata = false;
                this.metadataMessage = null;

                string path = Convert.ToString(this.currentImage["path"]);
                bool immich = ImmichPath.Is(path);
                if (immich) path = QuickMetadataItems.EncodeHtml(ImmichPath.Display(path), true); // shown as HTML; Linux allows < and & in names
                string root = "";
                string filename = Path.GetFileNameWithoutExtension(path);
                string extension = Path.GetExtension(path);
                List<string> folders = Utils.stringToList(Convert.ToString(this.screensaver.config.getPersistant("folders")));
                foreach (string folder in folders) {
                    if (path.StartsWith(folder)) {
                        root = folder;
                        break;
                    }
                }
                // Whatever is leftover are the subfolders
                string subfolders = path.Substring(root.Length, path.Length - root.Length - filename.Length - extension.Length);

                this.imageSettings["path.root"] = root;
                this.imageSettings["path.subfolders"] = subfolders;
                this.imageSettings["path.filename"] = filename;
                this.imageSettings["path.extension"] = extension;

                if (this.currentImage.Table.Columns.Contains("all")) {
                    rawMetadata = Convert.ToString(this.currentImage["all"]);
                }
                if (rawMetadata == null || rawMetadata == "") {
                    rawMetadata = this.screensaver.fileNodes.getMetadataById(Convert.ToInt32(this.currentImage["id"]));
                    if (rawMetadata == null && !immich) {
                        try {
                            rawMetadata = this.screensaver.fileNodes.exifToolGetMetadata(Convert.ToString(this.currentImage["path"]) + Constants.ExifToolMetadataOptions, Convert.ToInt32(this.currentImage["id"]));
                        } catch (System.IO.FileNotFoundException) {
                            this.metadataMessage = "ExifTool not found: '" + this.screensaver.config.getPersistant("exifTool") + "'";
                        } catch (Exception e) {
                            this.metadataMessage = e.Message;
                        }
                    }
                }
                if (rawMetadata != null && rawMetadata != "") {
                    this.quickMetadata = new MetadataTemplate(rawMetadata);
                    this.hasMetadata = true;
                }
                this.imageSettings["items"] = this.onScreenValues();
                this.imageSettings["metadataMessage"] = this.metadataMessage ?? "";
                this.imageSettings["mediatype"] = "image";
                if (immich) {
                    // Videos WebView2 can't play (.avi, .3gp) are shown as the still picture Immich has of them
                    if (MediaFormats.BrowserVideoExtensions.Contains(extension)) this.imageSettings["mediatype"] = "video";
                    // Full size photos come as they are in the file: the page turns them upright
                    else this.imageSettings["upright"] = true;
                } else if (MediaFormats.HasExtension(Convert.ToString(this.screensaver.config.getPersistant("videoExtensions")), Convert.ToString(this.currentImage["path"]))) {
                    this.imageSettings["mediatype"] = "video";
                }
                // IE played .wmv/.avi through the Windows Media Player ActiveX control ("object"); WebView2 plays
                // what Chromium can decode and the page reports anything else through jsMediaFailed.
                switch (Convert.ToString(this.imageSettings["mediatype"])) {
                    case "image":
                        this.imageSettings["stretchSmallImages"] = this.screensaver.config.getPersistantBool("stretchSmallImages");
                        int rotate = 0;
                        if (this.screensaver.config.getPersistantBool("exifRotate")) {
                            if (this.quickMetadata != null && this.quickMetadata.metadata.ContainsKey("orientation#")) {
                                switch (Convert.ToInt32(this.quickMetadata.metadata["orientation#"])) {
                                    case (int)Constants.Orientation.Rotate_180: rotate = 180; break;
                                    case (int)Constants.Orientation.Rotate_90_CW: 
                                    case (int)Constants.Orientation.Mirror_Horizontal_Rotate_90_CW: 
                                        rotate = 90; 
                                    break;
                                    case (int)Constants.Orientation.Rotate_270_CW:
                                    case (int)Constants.Orientation.Mirror_Horizontal_Rotate_270_CW: 
                                        rotate = 270; 
                                    break;
                                }
                            }
                            this.resizeRatio(rotate);
                            if (rotate != 0) {
                                this.imageSettings["exifRotate"] = rotate;
                            }
                        }
                        if (this.quickMetadata != null && this.quickMetadata.metadata.ContainsKey("imagewidth") && this.quickMetadata.metadata.ContainsKey("imageheight")) {
                            int width;
                            int height;
                            try { 
                                width = Convert.ToInt32(Regex.Match(this.quickMetadata.metadata["imagewidth"], @"\d+").Value);
                                height = Convert.ToInt32(Regex.Match(this.quickMetadata.metadata["imageheight"], @"\d+").Value);
                            } catch (Exception e) {
                                this.showInfoOnMonitor("Error determining width/height of media:" + Environment.NewLine + e.Message);
                                return;
                            }

                            float imgRatio = (float)width / (float)height;
                            this.imageSettings["width"] = width;
                            this.imageSettings["height"] = height;
                            this.imageSettings["ratio"] = imgRatio;
                            this.imageSettings["backgroundImage"] = this.screensaver.config.getPersistantBool("backgroundImage");
                            this.imageSettings["imageShadow"] = this.screensaver.config.getPersistantBool("imageShadow");
                            this.imageSettings["fitTo"] = this.screensaver.config.getPersistantString("fitTo");

                            bool fitToDimensionHeight;
                            if ((double)this.Bounds.Width / (double)this.Bounds.Height < (double)width / (double)height) {
                                //this.imageSettings["fitToDimension"] = "height";
                                fitToDimensionHeight = true;
                            } else {
                                //this.imageSettings["fitToDimension"] = "width";
                                fitToDimensionHeight = false;
                            }

                            if (fitToDimensionHeight) this.imageSettings["fitToDimension"] = "height";
                            else this.imageSettings["fitToDimension"] = "width";
/*
                            this.imageSettings["smallUnstretchedImage"] = false;
                            if (!this.screensaver.config.getPersistantBool("stretchSmallImages") && width < this.Bounds.Width && height < this.Bounds.Height) {
                                this.imageSettings["smallUnstretchedImage"] = true;

                            }*/

                            if (rotate != 90 && rotate != 270 && this.collageLayouts() == null && this.screensaver.getNrMonitors() > 1 && this.screensaver.config.getPersistantBool("stretchPanoramas") && imgRatio >= (this.screensaver.desktopRatio * (1 - Convert.ToDouble(this.screensaver.config.getPersistant("stretchPanoramaTolerance"))/100))) {
                                if (this.screensaver.config.getPersistantBool("stretchSmallImages") || width > this.Bounds.Width || height > this.Bounds.Height) {
                                    //this.imageSettings["fitToDimension"] = "width";
                                    this.imageSettings["pano"] = true;
                                    Rectangle pano, cover;
                                    pano = Constants.FitIntoBounds(new Rectangle(0, 0, width, height), this.screensaver.Desktop, this.screensaver.config.getPersistantBool("stretchSmallImages"), this.screensaver.config.getPersistantString("fitTo") == "cover");
                                    cover = Constants.FitIntoBounds(new Rectangle(0, 0, width, height), this.screensaver.Desktop, this.screensaver.config.getPersistantBool("stretchSmallImages"), true);
                                    if (this.id != 0 && this.Bounds.Height != this.screensaver.monitors[0].Bounds.Height) {
                                        this.imageSettings["pano.top"] = (this.Bounds.Height - pano.Height) / 2;
                                        this.imageSettings["pano.cover.top"] = (this.Bounds.Height - cover.Height) / 2;
                                    } else {
                                        this.imageSettings["pano.top"] = pano.Y - this.Bounds.Y;
                                        this.imageSettings["pano.cover.top"] = cover.Y - this.Bounds.Y;
                                    }
                                    this.imageSettings["pano.width"] = pano.Width;
                                    this.imageSettings["pano.left"] = pano.X - this.Bounds.X;
                                    this.imageSettings["pano.height"] = pano.Height;
                                    this.imageSettings["pano.cover.width"] = cover.Width;
                                    this.imageSettings["pano.cover.left"] = cover.X - this.Bounds.X;
                                    this.imageSettings["pano.cover.height"] = cover.Height;
                                }
                            } else {
                                for (int i = 0; i < this.screensaver.monitors.Length; i++) {
                                    this.screensaver.monitors[i].panoramaPart = false;
                                }
                            }
                        }
                    break;
                    case "video":
                        this.imageSettings["stretchSmallVideos"] = this.screensaver.config.getPersistantBool("stretchSmallVideos");
                        this.imageSettings["showcontrols"] = this.screensaver.config.getPersistantBool("showControls");
                        this.imageSettings["loop"] = this.screensaver.config.getPersistantBool("videosLoop");
                        this.imageSettings["mute"] = this.screensaver.config.getPersistantBool("videosMute");
                        this.imageSettings["videosPlay"] = this.screensaver.config.getPersistantString("videosPlay");
                    break;
                }
            }
        }

        /// <summary>The chosen collage layouts, or null when photos are shown one at a time.</summary>
        private IReadOnlyList<string> collageLayouts() {
            Config config = this.screensaver.config;
            if (!config.hasPersistantKey(CollagePlan.Setting) || config.getPersistantString(CollagePlan.Setting) != CollagePlan.SettingValue) return null;
            return CollagePlan.Chosen(setting => config.hasPersistantKey(setting) && config.getPersistantBool(setting));
        }

        /// <param name="byUser">Shown because of a key: in a collage, the photo then stands out from the others</param>
        public void showImage(bool animated, bool byUser = false) {
            Debug.WriteLine($"[Monitor {this.id}] showImage START - currentImage: {(this.currentImage != null ? "not null" : "null")}");
            if (this.currentImage != null) {
                Debug.WriteLine($"[Monitor {this.id}] showImage - path: {Convert.ToString(this.currentImage["path"])}");
                this.imageSettings["play.interval"] = this.timer.Interval;
                this.imageSettings["animated"] = Convert.ToString(animated).ToLower();
                if (animated) {
                    this.imageSettings["effect"] = this.screensaver.config.getRandomEffect();
                }
                bool isImage = Convert.ToString(this.imageSettings["mediatype"]) == "image";
                IReadOnlyList<string> layouts = isImage ? this.collageLayouts() : null;
                if (layouts != null) {
                    this.collagePlan.Next(layouts);
                    this.imageSettings["collage.layout"] = this.collagePlan.Layout;
                    this.imageSettings["collage.board"] = this.collagePlan.Board;
                    this.imageSettings["byUser"] = byUser;
                    this.imageSettings["effect"] = null;
                } else this.collagePlan.Interrupt();
                bool panzoom = animated && Convert.ToString(this.imageSettings["effect"]).IndexOf("panzoom") > 0;
                // Where the faces are, for zoom and pan and for photos cropped in a collage
                bool useFaces = isImage && (layouts != null || panzoom && !Convert.ToBoolean(this.imageSettings["pano"])) && this.screensaver.fileNodes.immich != null
                    && this.screensaver.config.hasPersistantKey("followFaces") && this.screensaver.config.getPersistantBool("followFaces");
                ImmichFaces faces = null;
                try {
                    var bgw = new BackgroundWorker();
                    if (this.screensaver.config.getPersistantBool("rawUseConverter") && MediaFormats.HasExtension(Convert.ToString(this.screensaver.config.getPersistant("rawExtensions")), Convert.ToString(this.currentImage["path"]))) {
                        this.info = this.showInfoOnMonitor("Converting from RAW to JPEG <span class='wait'></span>", false, false);
                    }
                    bgw.DoWork += (object sender, DoWorkEventArgs e) => {
                        try {
                            e.Result = this.screensaver.fileNodes.checkImageCache(Convert.ToString(this.currentImage["path"]), this.id, ref this.imageSettings);
                            if (useFaces) faces = this.screensaver.fileNodes.immich.GetFacesAsync(Convert.ToString(this.currentImage["path"])).GetAwaiter().GetResult();
                        } catch (Exception f) when (f is ImmichException || f is IOException && this.screensaver.fileNodes.immich != null) {
                            e.Result = f; // skipped below, on the UI thread
                        } catch (Exception f) {
                            // Error message is never displayed?!?
                            this.screensaver.monitors[this.id].showInfoOnMonitor(f.Message, true);
                        }
                    };
                    bgw.RunWorkerCompleted += (object sender, RunWorkerCompletedEventArgs e) => {
                        if (e.Result is Exception problem) {
                            this.immichPhotoFailed(problem);
                            return;
                        }
                        if (this.imageSettings.ContainsKey("raw") && Convert.ToBoolean(this.imageSettings["raw"])) {
                            this.imageSettings["exifRotate"] = 0;
                            this.imageSettings["resizeRatio"] = 1;
                            this.imageSettings["rawCached"] = e.Result;
                        }
                        ImmichFace heads = FaceMotion.Heads(faces);
                        if (heads != null) {
                            this.imageSettings["focus.x"] = (heads.Left + heads.Right) / 2;
                            this.imageSettings["focus.y"] = (heads.Top + heads.Bottom) / 2;
                        }
                        if (panzoom && heads != null) {
                            var (from, to) = FaceMotion.Plan(faces.Ratio, heads, (double)this.Bounds.Width / this.Bounds.Height, rnd);
                            this.imageSettings["panzoom.interval"] = this.timer.Interval / 1000 + 2;
                            this.imageSettings["panzoom.from"] = from.Css;
                            this.imageSettings["panzoom.to"] = to.Css;
                        } else if (panzoom) {
                            try {
                                Rectangle covered = Constants.FitIntoBounds(new Rectangle(new Point(0, 0), new Size(Convert.ToInt32(this.imageSettings["width"]), Convert.ToInt32(this.imageSettings["height"]))), this.Bounds, true, false);
                                Rectangle fit = Constants.FitIntoBounds(new Rectangle(new Point(0, 0), new Size(Convert.ToInt32(this.imageSettings["width"]), Convert.ToInt32(this.imageSettings["height"]))), this.Bounds, true, true);
                                double ratio = Constants.ratioFitIntoBounds(covered, this.Bounds, true, true);
                                //this.imageSettings["resizeRatioCover"] = ;

                                double scaleFrom = (1 + rnd.NextDouble() * 0.5);
                                double scaleTo = (1 + rnd.NextDouble() * 0.5);

                                int horizontal = (this.Bounds.X - fit.X);
                                int vertical = (this.Bounds.Y - fit.Y);
                                /*
                                int translateFromX = rnd.Next(horizontal * -1, horizontal);
                                int translateFromY = rnd.Next(vertical * -1, vertical);
                                int translateToX = rnd.Next(horizontal * -1, horizontal);
                                int translateToY = rnd.Next(vertical * -1, vertical);
                                */
                                int translateFromX = rnd.Next(Convert.ToInt32((horizontal * -1) / (ratio * scaleFrom)), Convert.ToInt32(horizontal / (ratio * scaleFrom)));
                                int translateFromY = rnd.Next(Convert.ToInt32((vertical * -1) / (ratio * scaleFrom)), Convert.ToInt32(vertical / (ratio * scaleFrom)));
                                int translateToX = rnd.Next(Convert.ToInt32((horizontal * -1) / (ratio * scaleTo)), Convert.ToInt32(horizontal / (ratio * scaleTo)));
                                int translateToY = rnd.Next(Convert.ToInt32((vertical * -1) / (ratio * scaleTo)), Convert.ToInt32(vertical / (ratio * scaleTo)));

                                this.imageSettings["panzoom.interval"] = this.timer.Interval / 1000 + 2;
                                this.imageSettings["panzoom.scale.from"] = ratio * scaleFrom;
                                this.imageSettings["panzoom.scale.to"] = ratio * scaleTo;
                                this.imageSettings["panzoom.offset.from"] = "";
                                this.imageSettings["panzoom.offset.to"] = "";
                                this.imageSettings["panzoom.rotate"] = "";

                                if (this.screensaver.config.getPersistantBool("exifRotate") && Convert.ToInt16(this.imageSettings["exifRotate"]) != 0) this.imageSettings["panzoom.rotate"] = " rotate(" + this.imageSettings["exifRotate"] + "deg)";

                                this.imageSettings["panzoom.offset.from"] = "translate(" + translateFromX + "px, " + translateFromY + "px)";
                                this.imageSettings["panzoom.offset.to"] = "translate(" + translateToX + "px, " + translateToY + "px)";
                                /*
                                this.imageSettings["metadata"] =
                                    "horz/vert: " + horizontal + ", " + vertical + "<br/>" +
                                    "from: " + this.imageSettings["panzoom.offset.from"] + "<br/>" +
                                    "to: " + this.imageSettings["panzoom.offset.to"] + "<br/>" +
                                    "scale from: " + this.imageSettings["panzoom.scale.from"] + "<br/>" +
                                    "scale to: " + this.imageSettings["panzoom.scale.to"] + "<br/>" +
                                    this.imageSettings["metadata"];*/
                            } catch (Exception) {
                                this.imageSettings["effect"] = null;
                            }
                        }
                        // A message left up without fading ("Converting from RAW...", "Randomising") goes with the slide.
                        // Messages that fade are not shown again: re-showing the last one put e.g. "Skipped 'x.jpg'"
                        // back up on every slide.
                        if (this.infoPersistent) this.showInfoOnMonitor("", false, true);
                        try {
                            // Convert file path to virtual host URL for WebView2
                            this.shownFile = Convert.ToString(e.Result);
                            string imageUrl = ConvertFilePathToVirtualUrl(this.shownFile);
                            this.shownUrl = imageUrl;
                            string displayPath = Convert.ToString(this.currentImage["path"]);
                            if (ImmichPath.Is(displayPath)) displayPath = QuickMetadataItems.EncodeHtml(ImmichPath.Display(displayPath), true);

                            Debug.WriteLine($"[Monitor {this.id}] Calling showImage with URL: {imageUrl}");
                            this.browser.PostScript("showImage", imageUrl, "<span class='folder'>" + displayPath + "</span>", JsonConvert.SerializeObject(this.imageSettings));
                        } catch (Exception f) {
                            this.showInfoOnMonitor(f.Message, true);
                        }
                    };
                    string path = "";
                    object[] prms = new object[] { path };
                    bgw.RunWorkerAsync(prms);
                } catch (Exception e) {
                    this.showInfoOnMonitor(e.Message, true);
                }
            }
        }

        public string saveDebug() {
            string filename = "_M" + this.screenNumber + "_" + DateTime.Now.ToString("yyyyMMddhhmmss") + ".html";
            string path = this.webView.Source.LocalPath.Replace(Constants.MonitorHtmlFile, filename);
            try {
                string log;
                log = "<!--" + Environment.NewLine + JsonConvert.SerializeObject(this.currentImage) + Environment.NewLine + "-->";
                string html = this.browser.GetDocumentHTML();
                File.WriteAllText(path, html + Environment.NewLine + log);
            } catch (Exception) {
                path = Path.Combine(Constants.getProgramDataFolder(), Constants.DataFolder, filename);
                try {
                    string html = this.browser.GetDocumentHTML();
                    File.WriteAllText(path, html);
                } catch (Exception e) {
                    this.showInfoOnMonitor("Error exporting HTML to '" + path + "'" + Environment.NewLine + e.Message, false, true);
                    return null;
                }
            }
            this.info = this.showInfoOnMonitor("HTML exported to " + path, false, false);
            return path;
        }

        public void renameFile() {
            if (ImmichPath.Is(this.imagePath())) {
                this.showInfoOnMonitor("Photos in Immich can't be renamed from RPS");
                return;
            }
            this.Focus();
            string input = Microsoft.VisualBasic.Interaction.InputBox("New name", "Rename", Path.GetFileName(Convert.ToString(this.currentImage["path"])));
            if (input != "" && input != Path.GetFileName(Convert.ToString(this.currentImage["path"]))) {
                string target = Path.Combine(Path.GetDirectoryName(Convert.ToString(this.currentImage["path"])), input);
                if (File.Exists(target)) {
                    MessageBox.Show("Can't rename file to" + Environment.NewLine + "'" + target + "'" + Environment.NewLine + "Already exists!", "File exists", MessageBoxButtons.OK, MessageBoxIcon.Error);
                } else {
                    try {
                        System.IO.File.Move(Convert.ToString(this.currentImage["path"]), target);
                        this.screensaver.fileNodes.updatePath(Convert.ToInt32(this.currentImage["id"]), target);
                    } catch (Exception e) {
                        MessageBox.Show(e.Message, "Error renaming file", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        public static string NoImagesFoundMessage(bool readOnly) {
            if (readOnly) return Constants.NoImagesFound + Constants.CloseOtherVersions + Constants.PressSForSetup;
            else return Constants.NoImagesFound + Constants.PressSForSetup;
        }

        /**
         * Check whether 
         *      file exists and 
         *      is not hidden if hidden files are ignore
         * If it doesn't exists 
         *      delete from DB and 
         *      set currentImage to null
         * Return true if file exists otherwise false
         **/
        public bool fileExistsOnDisk(DataRow dr) {
            if (dr == null || ImmichPath.Is(Convert.ToString(dr["path"]))) return true;

            bool delete = false;
            if (!File.Exists(Convert.ToString(dr["path"]))) delete = true;
            else {
                FileInfo fi = new FileInfo(Convert.ToString(dr["path"]));
                delete = !(!this.screensaver.config.getPersistantBool("ignoreHiddenFiles") || (this.screensaver.config.getPersistantBool("ignoreHiddenFiles") && (fi.Attributes & FileAttributes.Hidden) != FileAttributes.Hidden));
            }
            if (delete) {
                this.screensaver.fileNodes.deleteFromDB(Convert.ToInt32(dr["id"]));

                this.currentImage = null;
                this.resetFilterCount++;
                if (this.resetFilterCount > 10) {
                    this.resetFilterCount = 0;
                    this.screensaver.fileNodes.resetFilter();
                }
                if (this.screensaver.fileNodes.getNrImagesFilter() == 0) {
                    this.screensaver.showInfoOnMonitors(Monitor.NoImagesFoundMessage(this.screensaver.readOnly), true);
                }
                return false;
            }
            return true;
        }

        public DataRow offsetImage(int i) {
            if (this.screensaver.config.getOrder() == Config.Order.Random) {
                if (this.id == 0 || !this.isMonitor0PanoramaImage(true)) {
                    this.offset += i;
                    //this.seedImage = this.currentImage;
                    this.currentImage = this.screensaver.fileNodes.getImageById(Convert.ToInt32(this.seedImageId), this.offset);
                }
                this.readMetadataImage();
                return this.currentImage;
            } else {
                // this.readMetadataImage() called in methods below;
                if (i > 0) return this.nextImage(1, false);
                // ToDo check for panoramaShown bugs
                else return this.previousImage(1, false);
            }
        }


        public void historyAdd(long id) {
            this.history.Add(id);
            this.screensaver.recentlyShown.Add(id);
            long max = Convert.ToInt32(this.screensaver.config.getPersistant("maxHistory"));
            if (max > 0) while (this.history.Count() > max) {
                    // Decrease historyPointer first to be on the safe side
                    this.historyPointer--;
                    this.history.RemoveAt(0);
                }
        }

        /// <summary>History remembered from the last session. Its step count (historyOffsetM*) isn't restored: the
        /// first slide is a new random photo, and Up/Down count from that.</summary>
        public void setHistory(List<long> history) {
            this.history = history;
            this.historyPointer = history.Count;
            this.offset = 0;
        }

        /// <summary>
        /// The last entries to remember for the next session. Before, only entries up to the current position were
        /// kept, so stepping back with Previous before exiting lost the newer ones.
        /// </summary>
        public List<long> historyLastEntries(int count) {
            return SlideHistory.LastEntries(this.history, count);
        }
/*
        public int getPanoramaOffset() {
            return getPanoramaOffset(false);
        }

        public int getPanoramaOffset(bool isInitial) {
            if (this.id > 0 && this.screensaver.monitors[0].imageSettings != null && Convert.ToBoolean(this.screensaver.monitors[0].imageSettings["pano"])) {
                //if (!isInitial) return 0;//
                return this.screensaver.monitors[0].offset;
                //else return this.screensaver.monitors[0].offset*-1;
                //return 0;
                //this.showInfoOnMonitor("Panorama not stretched as offset not 0<br/>Offset monitor 1: " + this.screensaver.monitors[0].offset + "; Offset monitor " + (this.id + 1) + ": " + this.offset);
            }
            return this.offset;
        }
        */
/*        public DataRow previousImage() {
            return this.previousImage(1);
        }*/

        public bool isMonitor0PanoramaImage(bool setAsCurrent) {
            if (this.screensaver.monitors[0].imageSettings != null && Convert.ToBoolean(this.screensaver.monitors[0].imageSettings["pano"])) {
                this.panoramaPart = true;
                if (setAsCurrent) this.currentImage = this.screensaver.monitors[0].currentImage;
                return true;
            }
            return false;
        }

        /**
         * Note step parameter for prevoiusImage is always positive unlike offset which indicates direction.
         **/
        public DataRow previousImage(int step, bool panoramaShownPreviously) { 
            return this.previousImage(step, panoramaShownPreviously, true); 
        }
        public DataRow previousImage(int step, bool panoramaShownPreviously, bool setCurrentImage) {
            DataRow currentImage = this.currentImage;
            long seedImageId = this.seedImageId;
            int historyPointer = this.historyPointer;
            bool movedInHistory = false;

            if (this.screensaver.config.getOrder() == Config.Order.Random) {
                if (this.id == 0 || this.id > 0 && !panoramaShownPreviously) {
                    historyPointer -= step;
                    if (historyPointer < 0) {
                        historyPointer = 0;
                        this.showInfoOnMonitor("You've reached the first image");
                    }
                    if (!setCurrentImage && this.history.Count <= historyPointer) {
                        historyPointer = this.history.Count-1;
                        this.showInfoOnMonitor("You've reached the last image");
                    }
                    // Skip photos that can't be shown now (deleted, re-indexed or outside the filter); before, they
                    // showed the first photo of the library instead
                    int requested = historyPointer;
                    if (SlideHistory.SkipMissing(this.history, ref historyPointer, -1, this.screensaver.fileNodes.imageExists)) {
                        if (historyPointer > requested) this.showInfoOnMonitor("You've reached the first image");
                        // The random photo itself: Up/Down count from it again (as in nextImage)
                        long imageId = this.history[historyPointer];
                        currentImage = this.screensaver.fileNodes.getImageById(imageId, 0);
                        seedImageId = imageId;
                        movedInHistory = true;
                    } else {
                        // Nothing in the history can be shown: stay on the current photo
                        historyPointer = this.historyPointer;
                        this.showInfoOnMonitor("You've reached the first image");
                    }
                }
                isMonitor0PanoramaImage(true);
            } else {
                if (this.id == 0 && currentImage != null) {
                    // Previous navigation is flawwed only possible fix is keep record of which images shown
                    // If panorama found, there is no way to tell whether it was shown on screen 2 only or across screens 1 + 2

                    // Optimised panoramas 
                    //this.currentImage = this.screensaver.fileNodes.getSequentialImage(Convert.ToInt32(this.currentImage["id"]), (step * -1));
                    // Optimised for displaying regular images (skips some panoramas)
                    int nrMonitors = this.screensaver.monitors.Length;
                    if (this.screensaver.currentMonitor != Screensaver.CM_ALL) nrMonitors = 1;
                    int stepBy = (step + nrMonitors - 1) * -1;
                    if (this.screensaver.config.getPersistantString("mmImages") == "same" || (setCurrentImage && this.screensaver.config.getPersistantString("mmImages") == "slide")) {
                        stepBy = step * -1;
                    }
                    currentImage = this.screensaver.fileNodes.getSequentialImage(Convert.ToInt32(currentImage["id"]), stepBy, !setCurrentImage);
                } else {
                    if (!isMonitor0PanoramaImage(true)) {
                        currentImage = this.screensaver.fileNodes.getSequentialImage(1, !setCurrentImage);
                    }
                }
            }
            if (!fileExistsOnDisk(currentImage)) return this.previousImage(1, panoramaShownPreviously, setCurrentImage);
            if (setCurrentImage) {
                this.currentImage = currentImage;
                this.seedImageId = seedImageId;
                this.historyPointer = historyPointer;
                if (movedInHistory) this.offset = 0;
                this.readMetadataImage();
                return this.currentImage;
            } else {
                return currentImage;
            }
            
        }

        public DataRow nextImage(int step, bool panoramaShownPreviously) {
            if (this.id != 0) {
                // Note check for same / slide previousImage is performed in RPS.cs
                if (this.screensaver.config.getPersistantString("mmImages") == "same") {
                    this.currentImage = this.screensaver.monitors[0].currentImage;
                    this.readMetadataImage();
                    return this.currentImage;
                }
                if (this.screensaver.config.getPersistantString("mmImages") == "slide") {
                    int extra;
                    if (this.screensaver.config.getOrder() == Config.Order.Random) extra = 0; else extra = -1;
                    this.currentImage = this.screensaver.monitors[0].previousImage(this.id + extra, panoramaShownPreviously, false);
                    this.readMetadataImage();
                    return this.currentImage;
                }
            }
            if (this.id == 0 || !this.isMonitor0PanoramaImage(true)) {
                if (this.screensaver.fileNodes == null) return null;
                if (this.screensaver.config.getOrder() == Config.Order.Random) {
                    this.historyPointer += step;
                    if (this.historyPointer < this.history.Count() &&
                        SlideHistory.SkipMissing(this.history, ref this.historyPointer, 1, this.screensaver.fileNodes.imageExists)) {
                        // Each slide shows the random photo itself, and Up/Down count from it again. Before, the
                        // step count stayed on (every later slide was that many photos past its random pick), and
                        // here the start photo became the already-stepped one, so Down after Left/Right jumped.
                        this.offset = 0;
                        this.seedImageId = this.history[this.historyPointer];
                        this.currentImage = this.screensaver.fileNodes.getImageById(this.seedImageId, 0);
                    } else {
                        this.historyPointer = this.history.Count();
                        this.offset = 0;
                        this.currentImage = this.screensaver.fileNodes.getNextRandomImage();
                        if (this.currentImage != null) {
                            this.historyAdd(Convert.ToInt32(this.currentImage["id"]));
                            this.seedImageId = Convert.ToInt32(this.currentImage["id"]);
                        }
                    }
                } else {
                    this.currentImage = this.screensaver.fileNodes.getSequentialImage(step);
                }
                if (!fileExistsOnDisk(this.currentImage)) return this.nextImage(step, panoramaShownPreviously);
            }
            if (this.currentImage != null) { 
                this.screensaver.appendDebugFile(this.id, Convert.ToString(this.currentImage["path"]));
                this.readMetadataImage();
            }
            return this.currentImage;
        }

        public bool trySetNextImage(long seedImageId) {
            if (this.screensaver.config.getOrder() == Config.Order.Random) {
                if (this.historyPointer == this.history.Count()-1) {
                    this.historyAdd(seedImageId);
                    return true;
                } else return false;
            } else {
                this.panoramaPart = true;
            }

            return false;
        }

        public void jsOverrideTimerInterval(float duration) {
            duration *= 1000;
            if (duration > this.timer.Interval && this.screensaver.config.getPersistantString("videosPlay") == "entire") {
                int monitorID = this.id;
                if (this.screensaver.config.syncMonitors()) monitorID = Screensaver.CM_ALL;
                for (int i = 0; i < this.screensaver.monitors.Length; i++) {
                    if (this.screensaver.monitors[i] != null) {
                        if (monitorID == Screensaver.CM_ALL || monitorID == i) {
                            this.screensaver.monitors[i].timer.Stop();
                            if (i <= this.id || this.screensaver.monitors[i].timer.Interval < Convert.ToInt32(duration)) this.screensaver.monitors[i].timer.Interval = Convert.ToInt32(duration);
                            this.screensaver.monitors[i].timer.Start();
                        }
                    }
                }
            }
        }

        /// <summary>Unsupported media skipped in a row; reset by a normal slide change so a library of only
        /// unsupported files can't make the monitor skip endlessly.</summary>
        private int skippedMedia = 0;
        internal const int MaxSkippedMedia = 10;

        /// <summary>A photo didn't arrive from Immich: say why and go on with the next one, a few times at most.</summary>
        private void immichPhotoFailed(Exception problem) {
            if (this.IsDisposed || this.currentImage == null) return;
            if (problem is ImmichException e && (e.Status == System.Net.HttpStatusCode.NotFound || e.Status == System.Net.HttpStatusCode.BadRequest)) {
                // Removed in Immich since the last update
                this.screensaver.fileNodes.deleteFromDB(Convert.ToInt64(this.currentImage["id"]));
            }
            this.showInfoOnMonitor(QuickMetadataItems.EncodeHtml(problem.Message, true), true);
            if (++this.skippedMedia > MaxSkippedMedia) return;
            this.nextImage(1, false);
            if (this.currentImage != null) this.showImage(true);
        }

        /// <summary>
        /// Called by monitor.js when the browser can't decode the shown media (e.g. .avi/.wmv/.mpg videos, which IE
        /// played through the Windows Media Player ActiveX control, or JPEG XR images): skip to the next item
        /// instead of leaving a blank slide up for the whole interval.
        /// </summary>
        public void jsMediaFailed(string source) {
            if (this.IsDisposed || this.currentImage == null) return;
            string path = Convert.ToString(this.currentImage["path"]);
            // Ignore late errors for media that is no longer the current item
            // (the file shown may be a converted copy: RAW, HEIC)
            string failedFile = PhotoServer.PathFromUrl(source);
            if (!string.Equals(failedFile, path, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(failedFile, this.shownFile, StringComparison.OrdinalIgnoreCase)) return;
            if (++this.skippedMedia > MaxSkippedMedia) {
                this.showInfoOnMonitor("Can't display '" + Path.GetFileName(path) + "' (format not supported)");
                return;
            }
            bool noServer = ImmichPath.Is(path) && this.screensaver.fileNodes.immich != null && this.screensaver.fileNodes.immich.Problem != null;
            this.showInfoOnMonitor("Skipped '" + Path.GetFileName(path) + "' (" + (noServer ? "Immich can't be reached" : "format not supported") + ")");
            bool timerRunning = this.timer.Enabled;
            this.timer.Stop();
            this.nextImage(1, false);
            this.showImage(true);
            if (timerRunning) {
                this.setTimerInterval();
                this.timer.Start();
            }
        }

        public void setTimerInterval() {
            if (this.id == 0 || !this.screensaver.config.syncMonitors()) {
                int timeout;
                try {
                    timeout = Convert.ToInt32(this.screensaver.config.getPersistant("timeout")) * 1000;
                } catch (Exception) {
                    timeout = 10;
                }
                if (timeout < 1) timeout = 1000;
                if (this.screensaver.config.getPersistantBool("variableTimeout")) {
                    int min;
                    int max;
                    rnd.Next();
                    try {
                        min = Math.Min(timeout, Convert.ToInt32(this.screensaver.config.getPersistant("timeoutMax")) * 1000);
                    } catch (Exception) {
                        min = 10;
                    }
                    try {
                        max = Math.Max(timeout, Convert.ToInt32(this.screensaver.config.getPersistant("timeoutMax")) * 1000);
                    } catch (Exception) {
                        max = 20;
                    }
                    if (min < 1000) min = 1000;
                    if (max < min) max = min;
                    timeout = rnd.Next(min, max);
                }
                // An empty collage fills up quickly
                if (this.collageLayouts() is IReadOnlyList<string> layouts && Convert.ToString(this.imageSettings["mediatype"]) == "image" && this.collagePlan.FillsAfterNext(layouts)) {
                    timeout = Math.Min(timeout, CollagePlan.FillInterval);
                }
                this.timer.Interval = timeout;
            }
            if (this.screensaver.config.syncMonitors() && this.id == 0) {
                for (int i = 0; i < this.screensaver.monitors.Length; i++) {
                    if (this.screensaver.monitors[i] != null) {
                        this.screensaver.monitors[i].timer.Interval = this.screensaver.monitors[0].timer.Interval;
                    }
                }
            }
        }

        public void timer_Tick(object sender, EventArgs e) {
            Debug.WriteLine($"[Monitor {this.id}] timer_Tick START");
            this.skippedMedia = 0;
            bool panoramaShownPreviously = this.isMonitor0PanoramaImage(true);
            this.nextImage(1, panoramaShownPreviously);
            Debug.WriteLine($"[Monitor {this.id}] nextImage called, currentImage: {(this.currentImage != null ? "not null" : "null")}");
            if (this.currentImage == null || Convert.ToString(this.currentImage["path"]) == "") {
                Debug.WriteLine($"[Monitor {this.id}] No current image, doubling interval");
                this.timer.Interval *= 2;
                if (this.screensaver.config.persistantLoaded() && this.timer.Interval > Convert.ToInt32(this.screensaver.config.getPersistant("timeout")) * 1000) {
                    this.setTimerInterval();
                }
            } else {
                Debug.WriteLine($"[Monitor {this.id}] Have image, path: {Convert.ToString(this.currentImage["path"])}");
                this.setTimerInterval();
                this.showImage(true);
                if (this.id == 0 && this.screensaver.config.syncMonitors()) {
                    for (int i = 1; i < this.screensaver.monitors.Length; i++) {
                        if (this.screensaver.currentMonitor == Screensaver.CM_ALL || this.screensaver.currentMonitor == i) {
                            this.screensaver.monitors[i].timer.Stop();
                            this.screensaver.monitors[i].nextImage(1, panoramaShownPreviously);
                            this.screensaver.monitors[i].showImage(true);
                        }
                    }
                }
            }
        }
    }
}
