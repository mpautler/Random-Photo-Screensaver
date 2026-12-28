using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Security.Principal;
using System.Drawing;
using Newtonsoft.Json;
using System.Management;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;
//using System.Windows.Forms.HtmlElement;

namespace RPS {
    public class Screensaver : ApplicationContext {
        [DllImport("kernel32.dll")]
        static extern int GetShortPathName(string longPath, StringBuilder buffer, int bufferSize);

        private int mouseX = -1, mouseY = -1;
        public static int CM_ALL = -1;

        private bool configInitialised = false;
        public bool applicationClosing = false;
        public bool clipboardReady = false;
        private IntPtr[] hwnds;
        private System.Windows.Forms.Keys previousKey;
        public bool configHidden = false;

        #if (DEBUG)
            public List<string> debugLog;
        #endif

        public int currentMonitor = CM_ALL;

        public enum Actions { Config, Screensaver, Slideshow, Test, Wallpaper };
        public Actions action;
        public Config config;
        public Monitor[] monitors;
        public Rectangle Desktop;
        public float desktopRatio;
        public FileNodes fileNodes;
        /// <summary>Photos shown recently on any monitor, including history remembered from earlier sessions.</summary>
        public RecentlyShown recentlyShown = new RecentlyShown(10000);
        public bool readOnly;

        public Version version;
        public bool showUpdateStatus = false;

        private System.Windows.Forms.Timer mouseMoveTimer;

        #region Win32 API functions
        [DllImport("user32.dll")]
        public static extern void SwitchToThisWindow(IntPtr hWnd, bool turnon);
        #endregion

        private Screensaver(Actions action, bool readOnly, IntPtr[] hwnds) {
            #if (DEBUG)
                this.debugLog = new List<string>();
            #endif

            this.version = Constants.AppVersion;
            this.readOnly = readOnly;
            this.action = action;
            this.hwnds = hwnds;
            this.config = new Config(this);
            this.config.PreviewKeyDown += new System.Windows.Forms.PreviewKeyDownEventHandler(this.PreviewKeyDown);

            // WebView2: Navigation happens in Config_Load after initialization
            // this.config.browser.Navigate() is now called after WebView2 is initialized

            if (this.action == Actions.Config) {
                this.config.Show();
            }
            else {
                // For non-config modes (screensaver, wallpaper), 
                // load persistent config immediately without showing the form
                Debug.WriteLine($"[Screensaver] Non-config mode detected, loading config directly...");
                int nrMonitors = this.getNrMonitors();
                this.config.loadPersistantConfig(nrMonitors);
                Debug.WriteLine($"[Screensaver] Config loaded: {this.config.persistantLoaded()}");

                // Initialize monitors now that config is loaded
                Debug.WriteLine($"[Screensaver] Initializing monitors...");
                this.initializeMonitors();

                if (this.action != Actions.Wallpaper) {
                    this.mouseMoveTimer = new System.Windows.Forms.Timer();
                    this.mouseMoveTimer.Interval = 1500;
                    this.mouseMoveTimer.Tick += mouseMoveTimer_Tick;
                }
            }
            // Wait for config document to load to complete initialisation: Config.ConfigDocumentCompleted()
        }

        public void appendDebugFile(int monitor, string log) {
            if (this.config.getPersistantBool("debugLog")) {
                string path = Constants.selectProgramAppDataFolder("debug_" + DateTime.Now.ToString("yyyyMMdd") + ".txt");
                try {
                    File.AppendAllText(path, DateTime.Now.ToString("yyyyMMddhhmmss") + "\t" + Convert.ToString(monitor + 1) + "\t" + log + Environment.NewLine);
                } catch (Exception e) {
                    this.monitors[monitor].showInfoOnMonitor("Error writing to debug log." + Environment.NewLine + e.Message);
                }
            }
        }

        // Return the number of monitors pre initialising monitors array
        public int getNrMonitors() {
            int nrMonitors = 1;
            if (this.action == Actions.Test) {
                nrMonitors = hwnds.Length;
            } else {
                nrMonitors = ScreenBounds().Length;
            }
            return nrMonitors;
        }

        public void initForScreensaverAndWallpaper() {
            int nrMonitors = this.getNrMonitors();
            // Avoid double loading config from DB
            if (!config.persistantLoaded()) {
                this.config.loadPersistantConfig(nrMonitors);
            }
            this.configInitialised = true;
            this.fileNodes = new FileNodes(this.config, this);
            if (this.fileNodes.immich != null) {
                this.fileNodes.applyImmichFilter();
            } else if (this.config.getPersistantBool("useFilter")) {
                try {
                    this.fileNodes.setFilterSQL(this.config.getPersistantString("filter"));
                } catch (Exception) {
                    //this.showInfoOnMonitors(e.Message, true, true);
                    this.config.setPersistant("useFilter", false, true);
                    this.fileNodes.clearFilter();
                }
            }
            this.Desktop = Constants.getDesktopBounds();
            this.desktopRatio = Desktop.Width / Desktop.Height;
        }

//        private void ConfigDocumentCompleted(object sender, System.Windows.Forms.WebBrowserDocumentCompletedEventArgs e) {
        public void initializeMonitors() {
            #if (DEBUG)
                this.debugLog.Add("initializeMonitors");
            #endif

            Debug.WriteLine($"[Screensaver] initializeMonitors START - Action: {this.action}");

            //MessageBox.Show("ConfigDocumentCompleted:" + this.action.ToString());
            if (this.action != Actions.Config && this.action != Actions.Wallpaper) {
                // Complete initialisation when config.html is loaded (Config mode)
                // OR when config is already loaded (Screensaver mode)
                bool browserReady = this.config.browser.IsInitialized && 
                    this.config.browser.WebView.Source != null && 
                    this.config.browser.WebView.Source.Segments.Last().Equals(Constants.ConfigHtmlFile);
                bool configReady = this.config.persistantLoaded();

                if (!this.configInitialised && (browserReady || configReady)) {
                    Debug.WriteLine($"[Screensaver] Config ready (browser: {browserReady}, persistant: {configReady})");

                    // Only call initForScreensaverAndWallpaper if not already done
                    if (!this.configInitialised) {
                        Debug.WriteLine($"[Screensaver] Calling initForScreensaverAndWallpaper...");
                        this.initForScreensaverAndWallpaper();
                    }

                    Debug.WriteLine($"[Screensaver] Getting backgroundColour from config...");
                    System.Drawing.Color backgroundColour = System.Drawing.ColorTranslator.FromHtml(this.config.getPersistantString("backgroundColour"));
                    int i = 0;
                    if (this.action == Actions.Test) {
                        this.monitors = new Monitor[hwnds.Length];
                        for (i = 0; i < hwnds.Length; i++) {
                            this.monitors[i] = new Monitor(hwnds[i], i, this);
                            this.monitors[i].FormClosed += new FormClosedEventHandler(this.OnFormClosed);
                            this.monitors[i].PreviewKeyDown += new System.Windows.Forms.PreviewKeyDownEventHandler(this.PreviewKeyDown);
                            // WebView2: Keyboard events are handled differently - events are handled in WebView2 via JavaScript
                            // this.monitors[i].browser.PreviewKeyDown += new System.Windows.Forms.PreviewKeyDownEventHandler(this.PreviewKeyDown);
                            this.monitors[i].Show();
                        }
                    } else {
                        // Photos only on the screens set to show them (Monitors tab); the others get a black window or none
                        Rectangle[] screens = ScreenBounds();
                        string[] plan = this.displayPlan(screens.Length);
                        this.monitors = new Monitor[plan.Count(d => d == MonitorDisplay.Photos)];
                        for (int s = 0; s < screens.Length; s++) {
                            if (plan[s] == MonitorDisplay.Black) {
                                var black = new BlackScreen(screens[s], s + 1, this);
                                this.blackScreens.Add(black);
                                black.Show();
                            } else if (plan[s] == MonitorDisplay.Desktop) {
                                this.desktopScreens.Add(screens[s]);
                            }
                        }
                        this.watchDesktopScreens();
                        for (int s = 0; s < screens.Length; s++) {
                            if (plan[s] != MonitorDisplay.Photos) continue;
                            this.monitors[i] = new Monitor(screens[s], i, s + 1, this);
                            // WebView2: Keyboard events are handled differently - events are handled in WebView2 via JavaScript
                            // this.monitors[i].browser.PreviewKeyDown += new System.Windows.Forms.PreviewKeyDownEventHandler(this.PreviewKeyDown);
                            this.monitors[i].PreviewKeyDown += new System.Windows.Forms.PreviewKeyDownEventHandler(this.PreviewKeyDown);
                            // WebView2: browser.Hide() not needed - WebView2 has proper initialization
                            // this.monitors[i].browser.Hide();
                            try {
                                this.monitors[i].BackColor = backgroundColour;
                            } catch (System.ArgumentException) { }
                            this.monitors[i].Show();
                            i++;
                        }
                    }
                    this.MonitorsAndConfigReady();
                }
            }
        }

        /// <summary>Black windows on screens set to show no photos.</summary>
        private readonly List<BlackScreen> blackScreens = new List<BlackScreen>();
        /// <summary>Screens left showing the desktop (no RPS window there).</summary>
        private readonly List<Rectangle> desktopScreens = new List<Rectangle>();
        private System.Windows.Forms.Timer desktopMouseTimer;

        /// <summary>
        /// Each screen's bounds in Windows' order. Debug builds can split the first screen into two halves
        /// (environment variable RPS_SPLIT_SCREEN=1) to try multi-monitor settings on one monitor.
        /// </summary>
        private static Rectangle[] ScreenBounds() {
            Rectangle[] bounds = Screen.AllScreens.Select(s => s.Bounds).ToArray();
            #if (DEBUG)
            if (Environment.GetEnvironmentVariable("RPS_SPLIT_SCREEN") == "1" && bounds.Length == 1) {
                Rectangle b = bounds[0];
                int half = b.Width / 2;
                bounds = new[] { new Rectangle(b.X, b.Y, half, b.Height), new Rectangle(b.X + half, b.Y, b.Width - half, b.Height) };
            }
            #endif
            return bounds;
        }

        /// <summary>What each screen shows, from the Monitors tab (see <see cref="MonitorDisplay.Plan"/>).</summary>
        private string[] displayPlan(int nrScreens) {
            var settings = new string[nrScreens];
            for (int s = 0; s < nrScreens; s++) {
                string key = "displayM" + (s + 1);
                settings[s] = this.config.hasPersistantKey(key) ? this.config.getPersistantString(key) : null;
            }
            return MonitorDisplay.Plan(settings);
        }

        /// <summary>
        /// No RPS window receives the mouse over a screen left showing the desktop, so check the pointer there and treat
        /// a move like one over a monitor (exits, depending on the mouse sensitivity setting).
        /// </summary>
        private void watchDesktopScreens() {
            if (this.desktopScreens.Count == 0) return;
            // About as often as mouse messages arrive over the other monitors (~60 a second): the presets compare
            // consecutive positions, so checking every 200 ms made these screens about 12 times as sensitive
            this.desktopMouseTimer = new System.Windows.Forms.Timer { Interval = 16 };
            this.desktopMouseTimer.Tick += (sender, e) => {
                Point p = Control.MousePosition;
                if (this.desktopScreens.Exists(r => r.Contains(p))) this.MouseMove(this, new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, 0));
            };
            this.desktopMouseTimer.Start();
        }

        /// <summary>The screensaver of this process, for the crash log.</summary>
        internal static Screensaver running;

        /// <summary>The file each monitor shows, so a crash log entry says which photo or video was on screen.</summary>
        internal string ShowingForLog() {
            try {
                if (this.monitors == null) return "";
                var sb = new StringBuilder();
                for (int i = 0; i < this.monitors.Length; i++) {
                    System.Data.DataRow row = this.monitors[i]?.currentImage;
                    if (row != null && row.Table.Columns.Contains("path")) sb.Append($"\nMonitor {i + 1} showing: {row["path"]}");
                }
                return sb.Length == 0 ? "" : "\n" + sb.ToString();
            } catch {
                return "";
            }
        }

        /// <summary>
        /// Logs an unhandled exception to crash.log. Registered first thing in Main, so errors while the screensaver
        /// is still starting are logged too (before, those only reached the Windows event log).
        /// </summary>
        private static void CleanUpOnException(object sender, UnhandledExceptionEventArgs args) {
            Screensaver running = Screensaver.running; // null while starting
            Exception ex = (Exception)args.ExceptionObject;

            // Log detailed exception information
            string errorMessage = $"[UnhandledException] {ex.GetType().Name}: {ex.Message}\n\nStack Trace:\n{ex.StackTrace}" + running?.ShowingForLog();

            if (ex.InnerException != null) {
                errorMessage += $"\n\nInner Exception: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}\n{ex.InnerException.StackTrace}";
            }

            System.Diagnostics.Debug.WriteLine(errorMessage);

            // Also write to a log file for debugging
            try {
                string logPath = Path.Combine(Constants.selectProgramAppDataFolder(""), "crash.log");
                File.AppendAllText(logPath, $"\n\n=== {DateTime.Now} ===\n{errorMessage}\n");
            } catch {
                // Ignore errors writing to log file
            }

            // Show error to user if debugging or in config mode
            if (System.Diagnostics.Debugger.IsAttached || running?.action == Actions.Config) {
                MessageBox.Show(errorMessage, "Unhandled Exception", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            // Clean up file nodes
            running?.fileNodes?.OnExitCleanUp();
        }

        private void MonitorsAndConfigReady() {
            this.recentlyShown.Capacity = RecentCapacity(this.config.hasPersistantKey("maxHistory") ? Convert.ToString(this.config.getPersistant("maxHistory")) : null, this.getNrMonitors());
            if (this.monitors != null) {
                for (int i = 0; i < this.monitors.Length; i++) {
                    if (this.monitors[i] == null) continue;
                    string historyKey = this.fileNodes.sourceKey("historyM") + (this.monitors[i].screenNumber - 1);
                    if (this.config.hasPersistantKey(historyKey) && this.config.hasPersistantKey(this.fileNodes.sourceKey("historyOffsetM") + (this.monitors[i].screenNumber - 1))) {
                        try {
                            List<long> history = JsonConvert.DeserializeObject<List<long>>((string)this.config.getPersistant(historyKey)) ?? new List<long>();
                            this.monitors[i].setHistory(history);
                            // Remembered history keeps those photos from coming up again soon in this session
                            this.recentlyShown.AddRange(history);
                        } catch (Newtonsoft.Json.JsonSerializationException) {
                            // Ignore old format
                        }
                    }
                }
            }
        }

        /// <summary>Showings remembered to avoid repeats: the history size of every monitor ("0" is unlimited: 1,000,000).</summary>
        internal static int RecentCapacity(string maxHistory, int nrMonitors) {
            if (!int.TryParse(maxHistory, out int max) || max < 0) max = 10000;
            if (max == 0) max = 1000000;
            return (int)Math.Min(1000000L, (long)max * Math.Max(1, nrMonitors));
        }

        /***
         * Detect other RPS processes
         ***/
        private static bool singleProcess(Actions action) {
            Process currentProcess = Process.GetCurrentProcess();
            // Adapted from: http://stackoverflow.com/questions/504208/how-to-read-command-line-arguments-of-another-process-in-c
            string wmiQuery = string.Format("select Handle, ProcessId, CommandLine from Win32_Process where Name='{0}'", Path.GetFileName(currentProcess.MainModule.FileName));
            ManagementObjectSearcher searcher = new ManagementObjectSearcher(wmiQuery);
            ManagementObjectCollection retObjectCollection = searcher.Get();
            foreach (ManagementObject retObject in retObjectCollection) {
                // Previews (/p) only read the photo index, so they don't count: the settings opened from Screen Saver
                // Settings, next to its preview, used to be read only
                string commandLine = Convert.ToString(retObject["CommandLine"]);
                if (currentProcess.Id != Convert.ToInt32(retObject["ProcessId"]) && !PreviewWindow.IsPreviewCommandLine(commandLine)) {
                    //Console.WriteLine("[{0}]", retObject["CommandLine"] + " " + retObject["ProcessId"] + " ~ " + currentProcess.Id);
                    // If both self and process as screensaver /s switch to existing and exit
                    if (!System.Diagnostics.Debugger.IsAttached) {
                        if (action == Actions.Screensaver && !commandLine.Contains("/c")) {
                            try {
                                Process p = Process.GetProcessById(Convert.ToInt32(retObject["ProcessId"]));
                                SwitchToThisWindow(p.MainWindowHandle, false);
                                Environment.Exit(0);
                            } catch (System.ArgumentException) {

                            }
                        }
                        // Make this version read only
                        return true;
                    }
                }
            }       
            return false;
        }

        /// <summary>
        /// /r: empties the photo index and metadata (settings, filters and history are kept); it is rebuilt the next time
        /// the screensaver starts. Refused while another copy of RPS has the databases open. Exit code 0 when done, 1 if
        /// not. <paramref name="quiet"/> (/r /q): no message box.
        /// </summary>
        private static void resetIndexFromCommandLine(bool quiet) {
            string message;
            bool ok = false;
            if (Screensaver.singleProcess(Actions.Config)) {
                message = "Random Photo Screensaver is running (the screensaver or the settings window). Close it, then run /r again.";
            } else {
                try {
                    FileDatabase.ResetIndexFiles();
                    if (File.Exists(FileDatabase.StorePath(true))) FileDatabase.ResetIndexFiles(true);
                    ok = true;
                    message = "The photo index was emptied. Settings, filters and history are kept." + Environment.NewLine +
                              "The folders are scanned and the photos' metadata read again the next time the screensaver starts.";
                } catch (Exception e) {
                    message = "The photo index couldn't be reset: " + e.Message;
                }
            }
            Environment.ExitCode = ok ? 0 : 1;
            if (!quiet) MessageBox.Show(message, AppSettings.Name, MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private static void setAsCurrentScreensaver(string path) {
            if (File.Exists(path)) {
                StringBuilder buffer = new StringBuilder(512);
                GetShortPathName(path, buffer, buffer.Capacity);
                Registry.SetValue("HKEY_CURRENT_USER\\Control Panel\\Desktop", "SCRNSAVE.EXE", Convert.ToString(buffer));

                // https://msdn.microsoft.com/library/windows/desktop/ms724832.aspx
                RegistryValueKind rvkType = RegistryValueKind.String;
                if (Environment.OSVersion.Version.Major > 6 || (Environment.OSVersion.Version.Major == 6 &&  Environment.OSVersion.Version.Minor > 0)) {
                    rvkType = RegistryValueKind.DWord;
                }
                Registry.SetValue("HKEY_CURRENT_USER\\Control Panel\\Desktop", "ScreenSaveActive", 1, rvkType);
            }
        }

        /// <summary>
        /// Delete key, "Move to the Recycle Bin": in the background, without Windows dialogs (#19: a read-only folder
        /// showed "File Access Denied" up to 100 times, and Cancel didn't stop it). The result is shown on the slide.
        /// </summary>
        private void recycleFile(int monitorId, string filename, bool permanent) {
            string shown = this.monitors[monitorId].shownUrl;
            var thread = new Thread(() => {
                RecycleResult result;
                try {
                    result = Recycler.Delete(filename, permanent);
                } catch (Exception e) {
                    result = new RecycleResult { Success = false, Message = "'" + Path.GetFileName(filename) + "' was not deleted: " + e.Message };
                }
                if (result.Success && this.fileNodes != null) {
                    try { this.fileNodes.deleteFromDB(filename); } catch (Exception e) { Debug.WriteLine("delete deleteFromDB: " + e.Message); }
                }
                if (result.Success) this.removeFromCollagesLater(shown);
                this.showInfoOnMonitorLater(monitorId, result.Message, !result.Success);
            });
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal; // keeps the slideshow smooth (the original lowered the whole process, for good)
            thread.Start();
        }

        /// <summary>Soft deletes run one at a time in the background (see <see cref="Retirer"/>).</summary>
        internal readonly RetireQueue retireQueue = new RetireQueue();

        /// <summary>Soft delete: moves the file into the zip in its folder in the background and says how it went.</summary>
        private void retireFile(int monitorId, string filename, string zipName) {
            string shown = this.monitors[monitorId].shownUrl;
            this.showInfoOnMonitorLater(monitorId, "Retiring '" + Path.GetFileName(filename) + "'...");
            this.retireQueue.Enqueue(filename, zipName, result => {
                if (result.Success && result.SourceRemoved && this.fileNodes != null) {
                    try { this.fileNodes.deleteFromDB(filename); } catch (Exception e) { Debug.WriteLine("retire deleteFromDB: " + e.Message); }
                }
                if (result.Success && result.SourceRemoved) this.removeFromCollagesLater(shown);
                this.showInfoOnMonitorLater(monitorId, result.Message, !result.Success || !result.SourceRemoved);
            });
        }

        /// <summary>Rates a photo in Immich, or tags it to be retired (<paramref name="stars"/> null), and says how it went.</summary>
        internal void changeImmichPhoto(int monitorId, long id, string path, int? stars) {
            string shown = this.monitors[monitorId].shownUrl;
            this.fileNodes.changeImmichPhoto(id, path, stars, (message, ok) => {
                if (ok && stars == null) this.removeFromCollagesLater(shown);
                this.showInfoOnMonitorLater(monitorId, QuickMetadataItems.EncodeHtml(message, true), !ok);
            });
        }

        /// <summary>Delete key for a photo in Immich: tagged there, and moved into the zip later by the RPS Retire utility.</summary>
        private void retireImmichPhoto(int monitorId, bool confirm) {
            Monitor monitor = this.monitors[monitorId];
            string path = monitor.imagePath();
            if (confirm) {
                Cursor.Show();
                monitor.Focus();
                string question = "Tag '" + Path.GetFileName(path) + "' to be retired in Immich (" + ImmichTags.Retire + ")?" + Environment.NewLine +
                    "It won't be shown any more. The photo itself stays where it is until the RPS Retire utility moves it into a zip; take the tag off in Immich to bring it back.";
                bool yes = DialogResult.Yes == MessageBox.Show(question, "Confirm Retire", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                Cursor.Hide();
                if (!yes) return;
            }
            this.changeImmichPhoto(monitorId, Convert.ToInt64(monitor.currentImage["id"]), path, null);
        }

        /// <summary>Takes a deleted photo out of the collages it is in, from any thread.</summary>
        private void removeFromCollagesLater(string url) {
            if (url == null || this.monitors == null) return;
            foreach (Monitor monitor in this.monitors) {
                if (monitor == null || monitor.IsDisposed || !monitor.IsHandleCreated) continue;
                try {
                    monitor.BeginInvoke(new Action(() => { if (!monitor.IsDisposed) monitor.PostScript("removeFromCollage", url); }));
                } catch (InvalidOperationException) { }
            }
        }

        /// <summary>Shows a message on a monitor from any thread (page calls must run on the UI thread).</summary>
        private void showInfoOnMonitorLater(int monitorId, string info, bool highPriority = false) {
            if (this.monitors == null || monitorId < 0 || monitorId >= this.monitors.Length) return;
            Monitor monitor = this.monitors[monitorId];
            if (monitor == null || monitor.IsDisposed || !monitor.IsHandleCreated) return;
            try {
                monitor.BeginInvoke(new Action(() => { if (!monitor.IsDisposed) monitor.showInfoOnMonitor(info, highPriority); }));
            } catch (InvalidOperationException) { }
        }

        public void showInfoOnMonitors(string info) {
            this.showInfoOnMonitors(info, false);
        }

        public void showInfoOnMonitors(string info, bool highPriority) {
            this.showInfoOnMonitors(info, highPriority, false);
        }

        public void showUpdateInfo(string info) {
            if (this.action == Actions.Config) {
                this.config.showUpdateInfo(info);
            } else {
                this.monitors[0].showUpdateInfo(info);
            }
        }

        public void hideUpdateInfo() {
            if (this.action == Actions.Config) {
                //this.config.hideUpdateInfo();
            } else {
                this.monitors[0].hideUpdateInfo();
            }
        }

        public void showInfoOnMonitors(string info, bool highPriority, bool fade) {
            if (this.action == Actions.Config) {
                this.config.showUpdateInfo(info);
            } else {
                if (this.monitors != null) for (int i = 0; i < this.monitors.Length; i++) {
                    if ((this.currentMonitor == CM_ALL) || (this.currentMonitor == i)) {
                        this.monitors[i].showInfoOnMonitor(info, highPriority, fade);
                        //this.monitors[i].browser.Document.InvokeScript("showInfo", new String[] { info });
                    }
                }
            }
        }

        public void showAllUpToDate() {
            this.showInfoOnMonitors("All up to date" + Environment.NewLine + "(" + this.version.ToString() + ")", true, true);
        }

        public void pauseAll(bool showInfo) {
            for (int i = 0; i < this.monitors.Length; i++) {
                this.monitors[i].timer.Enabled = false;
                if (showInfo) this.monitors[i].showInfoOnMonitor("||");
            }
        }

        public void resumeAll(bool showInfo) {
            for (int i = 0; i < this.monitors.Length; i++) {
                //this.monitors[i].timer.Enabled = true;
                this.monitors[i].startTimer();
                if (showInfo) this.monitors[i].showInfoOnMonitor("|>");
            }
        }

        public void startTimers() {
            //for (int i = (this.monitors.Length - 1); i >= 0 ; i--) {
            for (int i = 0; i < this.monitors.Length; i++) {
    //            if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                    ///this.monitors[i].setTimerInterval();
                    this.monitors[i].startTimer();
                    //this.monitors[i].timer.Enabled = !this.monitors[i].paused;
                    /*if (!this.monitors[i].paused) {
                        this.monitors[i].timer.Start();
                    }*/
                    //
      //          }
            }
        }

        public void stopTimers() {
            for (int i = 0; i < this.monitors.Length; i++) {
//                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                    //this.monitors[i].timer.Stop();
                    this.monitors[i].timer.Enabled = false;
  //              }
            }
        }

        public void actionNext(int step) {
            this.stopTimers();
            bool panoramaShownPreviously = this.monitors[0].isMonitor0PanoramaImage(false);
            for (int i = 0; i < this.monitors.Length; i++) {
                int firstStep = step;
                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                    this.monitors[i].timer.Stop();
                    string s = "";
                    if (step > 1) s = " x " + step;
                    this.monitors[i].showInfoOnMonitor(">>" + s);
                    this.monitors[i].nextImage(step, panoramaShownPreviously);
                    /*if (Utils.hasKeyMessage()) {
                        Console.WriteLine("Skip:" + i + " " + this.monitors[i].currentImage["path"]);
                        Console.Beep();
                        //this.monitors[i].showInfoOnMonitor(">>>" + s);
                    } else {
                        Console.WriteLine("Show:" + i + " " + this.monitors[i].currentImage["path"]);*/
                        this.monitors[i].showImage(this.config.getPersistantBool("useTransitionsOnInput"), true);
                    //}
                }
            }
            this.startTimers();
        }

        public void actionPrevious(int step) {
            this.stopTimers();
            bool panoramaShownPreviously = this.monitors[0].isMonitor0PanoramaImage(false);
            for (int i = 0; i < this.monitors.Length; i++) {
                //for (int i = (this.monitors.Length - 1); i >= 0 ; i--) {
                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                    this.monitors[i].timer.Stop();
                    //if (i > 0) this.monitors[i].imageSettings["pano"] = false;
                    string s = "";
                    if (step > 1) s = " x " + step;
                    this.monitors[i].showInfoOnMonitor("<<" + s);
                    // Note check for same / slide nextImage is performed in Monitor.cs
                    if (this.currentMonitor == CM_ALL && i != 0 && this.config.getPersistantString("mmImages") == "same") {
                        this.monitors[i].currentImage = this.monitors[0].currentImage;
                        this.monitors[i].readMetadataImage();
                    } else if (this.currentMonitor == CM_ALL && i != 0 && this.config.getPersistantString("mmImages") == "slide") {
                        int extra;
                        if (this.config.getOrder() == Config.Order.Random) extra = 0; else extra = -1;
                        this.monitors[i].currentImage = this.monitors[0].previousImage(i + extra, panoramaShownPreviously, false);
                        this.monitors[i].readMetadataImage();
                    } else {
                        this.monitors[i].previousImage(step, panoramaShownPreviously);
                    }
                    this.monitors[i].showImage(this.config.getPersistantBool("useTransitionsOnInput"), true);
                }
            }
            this.startTimers();
        }

        public int getStep(PreviewKeyDownEventArgs e) {
            if (e.Shift) return 5;
            if (e.Control) return 25;
            if (e.Alt) return 100;
            return 1;
        }

        /// <summary>
        /// The function checks whether the current process is run as administrator.
        /// In other words, it dictates whether the primary access token of the 
        /// process belongs to user account that is a member of the local 
        /// Administrators group and it is elevated.
        /// </summary>
        /// <returns>
        /// Returns true if the primary access token of the process belongs to user 
        /// account that is a member of the local Administrators group and it is 
        /// elevated. Returns false if the token does not.
        /// </returns>
        static bool IsRunAsAdmin() {
            WindowsIdentity id = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new WindowsPrincipal(id);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>
        /// Key pressed in a monitor page (forwarded by Monitor because WebView2 receives the keyboard input).
        /// The legacy WebBrowser raised PreviewKeyDown twice per key press (browser and form) and PreviewKeyDown
        /// ignores the second; this source raises it once, so clear the repeat check first.
        /// </summary>
        public void KeyDownFromPage(Keys keyData) {
            this.previousKey = 0;
            this.PreviewKeyDown(this, new PreviewKeyDownEventArgs(keyData));
        }

        /// <summary>Mouse button released in a monitor page (forwarded by Monitor).</summary>
        public void MouseClickFromPage(MouseEventArgs e) {
            this.MouseClick(this, e);
        }

        public void PreviewKeyDown(object sender, PreviewKeyDownEventArgs e) {
            // Ignore shortcut keys when Config screen is visible
            // Ignore repeated keys
            if (this.previousKey == e.KeyCode) {
                this.previousKey = 0;
                //Console.WriteLine("PreviousKey:" + e.KeyCode.ToString());
            } else {
                //Console.WriteLine("Key:" + e.KeyCode.ToString());
                if (this.config.Visible && this.config.WindowState != FormWindowState.Minimized) {
                    switch (e.KeyCode) {
                        case Keys.Escape:
                            if (this.config.WindowState == FormWindowState.Minimized) {
                                this.config.WindowState = FormWindowState.Normal;
                            } else {
                                if (this.action == Actions.Config) {
                                    this.config.Config_FormClosing(this, null);
                                    //this.OnExit();
                                } else {
                                    this.configHidden = true;
                                    this.config.Hide();
                                }
                            }
                        break;
                        #if (DEBUG)
                        case Keys.F12:
                            this.config.saveDebug();   
                            MessageBox.Show(this.config.jsonAllPersistant());
                            /*string log = "HTML saved";
                            foreach(string s in this.debugLog) {
                                log += s + Environment.NewLine;
                            }
                            MessageBox.Show(log, "Debug log:");*/
                        break;
                        #endif
                        case Keys.S:
                            if (this.config != Form.ActiveForm) {
                                this.config.Activate();
                            }
                        break;
                    }
                } else {
		            Keys KeyCode = e.KeyCode;
		            // fix German keyboard codes for [ ]
		            if (e.Alt && e.Control) {
			            switch (e.KeyCode) {
				            case Keys.D8: 
                                KeyCode = Keys.OemOpenBrackets;
				            break;
				            case Keys.D9:
					            KeyCode = Keys.OemCloseBrackets;
				            break;
			            }
		            }
                    if (e.Control && KeyCode >= Keys.D0 && KeyCode <= Keys.D5) {
                        // Control + 0 ... 5 set Rating
                        this.stopTimers();
                        int rating = KeyCode - Keys.D0;

                        for (int i = 0; i < this.monitors.Length; i++) {
                            if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                this.monitors[i].rateImage(rating);
                            }
                        }
                        this.fileNodes.resetFilter();
                        this.startTimers();
                    } else switch (KeyCode) {
                        case Keys.Escape:
                            if (!this.configHidden) {
                                this.OnExit();
                            }
                            this.configHidden = false;
                        break;
                        case Keys.A:
                            Utils.RunTaskScheduler(@"OpenUrl", "http://www.abscreensavers.com");                    
                        break;
                        case Keys.B:
                            Utils.RunTaskScheduler(@"OpenUrl", "http://www.abscreensavers.com/random-photo-screensaver/version-information/");
                            //this.monitors[i].showInfoOnMonitor("Opened in Explorer Window", false, true);
                            //Process.Start("http://www.abscreensavers.com");
                        break;
                        case Keys.C:
                            string c;
                            if (!e.Control && this.clipboardReady ) c = Clipboard.GetText();
                            else c = "";
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    if (this.monitors[i].imagePath() != null) {
                                        c += ImmichPath.Display(this.monitors[i].imagePath()) + Environment.NewLine;
                                        if (e.Control) {
                                            c += this.monitors[i].quickMetadata.getAsString() + Environment.NewLine + Environment.NewLine;
                                            this.monitors[i].showInfoOnMonitor("Metadata copied to clipboard");
                                        } else this.monitors[i].showInfoOnMonitor("Image path added to clipboard");
                                    }
                                }
                            }
                            if (c != "") {
                                Clipboard.SetText(c);
                                this.clipboardReady = true;
                            }
                        break;
                        case Keys.E:
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    if (ImmichPath.Is(this.monitors[i].imagePath())) {
                                        string server = this.fileNodes.immich == null ? null : this.fileNodes.immich.Server;
                                        if (server != null && Utils.RunTaskScheduler(@"OpenUrl" + Convert.ToString(i), ImmichClient.WebPage(server, ImmichPath.IdOf(this.monitors[i].imagePath())))) {
                                            this.monitors[i].showInfoOnMonitor("Opened in Immich", false, true);
                                        }
                                    } else if (this.monitors[i].imagePath() != null) {
                                        if (e.Control) {
                                            if (!File.Exists(Convert.ToString(this.config.getPersistant("externalEditor")))) {
                                                this.monitors[i].showInfoOnMonitor("External editor: '" + this.config.getPersistant("externalEditor") + "' not found.", true, true);
                                            } else {
                                                if (Utils.RunTaskScheduler(@"OpenInEditor" + Convert.ToString(i), Convert.ToString(this.config.getPersistant("externalEditor")), "\"" + this.monitors[i].imagePath() + "\"")) {
                                                    this.monitors[i].showInfoOnMonitor("Opened in external editor", false, true);
                                                }
                                            }
                                        } else {
                                            if (Utils.RunTaskScheduler(@"OpenInExplorer" + Convert.ToString(i), "explorer.exe", "/e,/select,\"" + this.monitors[i].imagePath() + "\"")) { 
                                                this.monitors[i].showInfoOnMonitor("Opened in Explorer Window", false, true);
                                            }
                                        }
                                    }
                                }
                            }
                            if (Convert.ToBoolean(this.config.getPersistantBool("closeAfterImageLocate"))) this.OnExit();
                        break;
                        case Keys.F:
                        case Keys.NumPad7:
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    bool showFilename = !this.config.getPersistantBool("showFilenameM" + this.monitors[i].screenNumber);
                                    this.monitors[i].PostScript("toggle", "#filename", Convert.ToString(showFilename));
                                    this.config.setPersistant("showFilenameM" + this.monitors[i].screenNumber, Convert.ToString(showFilename).ToLower());
                                }
                            }
                        break;
                        case Keys.H:
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    if (ImmichPath.Is(this.monitors[i].imagePath())) {
                                        this.monitors[i].showInfoOnMonitor("Photos in Immich can't be hidden from RPS; use Delete to retire one");
                                    } else if (this.monitors[i].imagePath() != null) {
                                        FileAttributes attributes = File.GetAttributes(this.monitors[i].imagePath());
                                        if ((attributes & FileAttributes.Hidden) == FileAttributes.Hidden) {
                                            attributes = attributes & ~FileAttributes.Hidden;
                                            this.monitors[i].showInfoOnMonitor("Showing image<br/>(Hidden file attribute cleared)", false, true);
                                        } else {
                                            attributes = attributes | FileAttributes.Hidden;
                                            this.monitors[i].showInfoOnMonitor("Hiding image<br/>(Hidden file attribute set and removed from DB)", false, true);
                                            this.fileNodes.deleteFromDB(this.monitors[i].imagePath());
                                        }
                                        File.SetAttributes(this.monitors[i].imagePath(), attributes);
                                    }
                                }
                            }
                            if (Convert.ToBoolean(this.config.getPersistantBool("closeAfterImageLocate"))) this.OnExit();
                        break;
                        case Keys.I:
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    this.monitors[i].PostScript("identify");
                                }
                            }
                        break;
                        case Keys.M:
                        case Keys.N:
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    bool showMetadata = !this.config.getPersistantBool("showQuickMetadataM" + this.monitors[i].screenNumber);
                                    this.monitors[i].PostScript("toggle", "#quickMetadata", Convert.ToString(showMetadata));
                                    this.config.setPersistant("showQuickMetadataM" + this.monitors[i].screenNumber, Convert.ToString(showMetadata).ToLower());
                                }
                            }
                        break;
                        case Keys.P:
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    if (!this.config.syncMonitors() || i == 0) {
                                        this.monitors[i].paused = !this.monitors[i].paused;
                                        this.monitors[i].timer.Enabled = !this.monitors[i].paused;
                                    } else {
                                        this.monitors[i].paused = this.monitors[0].paused;
                                        this.monitors[i].timer.Enabled = !this.monitors[0].paused;
                                    }
                                    if (this.monitors[i].timer.Enabled) this.monitors[i].showInfoOnMonitor("|>");
                                    else this.monitors[i].showInfoOnMonitor("||");
                                }
                            }
                        break;
                        case Keys.R: case Keys.NumPad1:
                            if (this.config.changeOrder() == Config.Order.Random) {
                                this.showInfoOnMonitors("Randomising");
                            } else {
                                int monitor = this.currentMonitor;
                                if (this.currentMonitor == CM_ALL) monitor = 0;
                                if (this.monitors[monitor].currentImage != null) {
                                    this.fileNodes.currentSequentialSeedId = Convert.ToInt32(this.monitors[monitor].currentImage["id"]);
                                }
                                this.showInfoOnMonitors("Sequential");
                            };
                        break;
                        case Keys.S:
                            // Don't hide config screen if application is in Config mode
                            if (this.action != Actions.Config) {
                                if (this.config.Visible && this.config.WindowState != FormWindowState.Minimized)  this.config.Hide();
                                else {
                                    this.config.Activate();
                                    this.config.Show();
                                    this.config.WindowState = FormWindowState.Normal;
                                }
                            }
                        break;
                        case Keys.K:
                            // Settings screen on the Shortcut keys tab (opens it if hidden, like S)
                            if (this.action != Actions.Config) {
                                this.config.Activate();
                                this.config.Show();
                                this.config.WindowState = FormWindowState.Normal;
                                this.config.showTab("shortcuts");
                            }
                        break;
                        case Keys.T: case Keys.NumPad5:
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    string display = "true";
                                    string clockType = "current";
                                    switch(Convert.ToString(this.config.getPersistant("clockM" + this.monitors[i].screenNumber))) {
                                        case "none":
                                            this.config.setPersistant("currentClockM" + this.monitors[i].screenNumber, "checked");
                                            clockType = "current";
                                        break;
                                        case "current":
                                            this.config.setPersistant("elapsedClockM" + this.monitors[i].screenNumber, "checked");
                                            clockType = "elapsed";
                                        break;
                                        case "elapsed":
                                            this.config.setPersistant("noClockM" + this.monitors[i].screenNumber, "checked");
                                            clockType = "none";
                                            display = "false";
                                        break;
                                    }
                                    this.config.setPersistant("clockM" + this.monitors[i].screenNumber, clockType);
                                    this.monitors[i].PostScript("setClockType", new string[] { clockType  });
                                    this.monitors[i].PostScript("toggle", new string[] { "#clock", display });
                                    this.monitors[i].PostScript("setClockFormat", new string[] { this.config.getPersistantString("clockFormatM" + this.monitors[i].screenNumber) });
                                }
                            }
                        break;
                        case Keys.U:
                            UpdateRelease available = this.config.availableUpdate;
                            if (available == null) {
                                this.showUpdateStatus = true;
                                this.showInfoOnMonitors("Checking for updates.", true, true);
                                this.config.checkForUpdates(true);
                            } else if (e.Control) {
                                string update = available.Version.ToString();
                                this.config.setPersistant("ignoreVersion", update);
                                this.config.setPersistant("ignoreUpdate", Convert.ToString(true));
                                this.hideUpdateInfo();
                                this.showInfoOnMonitors("Update " + update + " will be ignored.", true, true);
                            } else {
                                this.showInfoOnMonitors("Activating update", true, true);
                                // Only an installer whose SHA-256 still matches is run; otherwise open the release page
                                string updateFilename = this.config.verifiedUpdatePath();
                                // Keep call to explorer.exe otherwise update won't start!
                                Utils.RunTaskScheduler(@"Run", "explorer.exe", updateFilename != null ? "\"" + updateFilename + "\"" : available.PageUrl);
                                this.OnExit();
                            }
                        break;
                        case Keys.W:
                            string[] paths = new string[this.monitors.Length];
                            for (int i = 0; i < this.monitors.Length; i++) {
                                paths[i] = Convert.ToString(this.monitors[i].imagePath());
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    this.monitors[i].showInfoOnMonitor("Setting as wallpaper");
                                }
                            }
                            Wallpaper wallpaper = new Wallpaper(this);
                            wallpaper.generateWallpaper(this.currentMonitor, paths);
                        break;
                        case Keys.X:
                            this.hideUpdateInfo();
                        break;
                        case Keys.D0:
                            this.currentMonitor = CM_ALL;
                            for (int i = 0; i < this.monitors.Length; i++) {
                                this.monitors[i].PostScript("identify");
                                this.monitors[i].showInfoOnMonitor("Offset (" + this.monitors[i].offset + ")");
                            }
                            break;
                        case Keys.D1:case Keys.D2:case Keys.D3:
                        case Keys.D4:case Keys.D5:case Keys.D6:
                        case Keys.D7:case Keys.D8:case Keys.D9:
                            // The key is the screen's number; screens that show no photos have no monitor to select
                            int monitorId = Array.FindIndex(this.monitors, m => m != null && m.screenNumber == e.KeyValue - 48);
                            if (monitorId >= 0) {
                                this.currentMonitor = monitorId;
                                this.monitors[monitorId].PostScript("identify");
                                this.monitors[monitorId].showInfoOnMonitor("Offset (" + this.monitors[monitorId].offset + ")");
                            }
                        break;
                        case Keys.NumPad4: case Keys.Left:
                            this.actionPrevious(this.getStep(e));
                        break;
                        case Keys.NumPad6: case Keys.Right:
                            this.actionNext(this.getStep(e));
                        break;
                        case Keys.NumPad2: case Keys.Down:
                            this.stopTimers();
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    this.monitors[i].timer.Stop();
                                    this.monitors[i].offsetImage(this.getStep(e));
                                    this.monitors[i].showImage(this.config.getPersistantBool("useTransitionsOnInput"), true);
                                    this.monitors[i].showInfoOnMonitor("v (" + this.monitors[i].offset + ")");
                                    this.monitors[i].startTimer();
                                }
                            }
                            this.startTimers();
                        break;
                        case Keys.NumPad8: case Keys.Up:
                            this.stopTimers();
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    this.monitors[i].timer.Stop();
                                    this.monitors[i].offsetImage(this.getStep(e)*-1);
                                    this.monitors[i].showImage(this.config.getPersistantBool("useTransitionsOnInput"), true);
                                    this.monitors[i].showInfoOnMonitor("^ (" + this.monitors[i].offset + ")");
                                    this.monitors[i].startTimer();
                                }
                            }
                            this.startTimers();
                        break;
                        case Keys.F2:
                        for (int i = 0; i < this.monitors.Length; i++) {
                            if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                this.monitors[i].renameFile();
                            }
                        }
                        break;
                        case Keys.F12:
                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    string path = this.monitors[i].saveDebug();
                                    if (e.Control) {
                                        if (Utils.RunTaskScheduler(@"OpenInExplorer" + Convert.ToString(i), "explorer.exe", "/e,/select,\"" + path + "\"")) {
                                            this.monitors[i].showInfoOnMonitor("Opened in Explorer Window", false, true);
                                        }
                                    }
                                }
                            }
                        break;
                        case Keys.OemOpenBrackets:
                        case Keys.OemCloseBrackets: 
                        case Keys.Oemplus:
                            this.stopTimers();
                            int deg = 0;
                            string message = "";
                            switch (KeyCode) {
                                case Keys.OemOpenBrackets: 
                                    deg = 270;
                                    message = "Rotating 270° clock wise";
                                break;
                                case Keys.OemCloseBrackets: 
                                    deg = 90;
                                    message = "Rotating 90° clock wise";
                                break;
                                case Keys.Oemplus: 
                                    deg = 180;
                                    message = "Upside down you're turning me";
                                break;
                            }

                            for (int i = 0; i < this.monitors.Length; i++) {
                                if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                    this.monitors[i].info = message;
                                    this.monitors[i].showInfoOnMonitor(message, true, true);
                                    this.monitors[i].rotateImage(deg);
                                }
                            }
                            //this.fileNodes.toggleMetadataTransaction();
                            this.fileNodes.resetFilter();
                            this.startTimers();
                        break;
                        case Keys.Delete:
                        if (this.config.getPersistantBool("deleteKey")) {
                                // "recycle": Recycle Bin; "retire": soft delete into a zip in the photo's folder
                                bool retire = this.config.getPersistantString("deleteAction") == "retire";
                                string zipName = Retirer.ZipNameOrDefault(this.config.getPersistantString("retireZipName"));
                                bool confirm = this.config.getPersistantBool("deleteKeyConfirmation");
                                this.pauseAll(false);
                                for (int i = 0; i < this.monitors.Length; i++) {
                                    if (this.currentMonitor == CM_ALL || this.currentMonitor == i) {
                                        bool deleteFile = true;
                                        string filename = this.monitors[i].imagePath();
                                        if (ImmichPath.Is(filename)) this.retireImmichPhoto(i, confirm);
                                        else if (filename != null && filename.Length > 0 && File.Exists(filename)) {
                                            // Network shares and removable drives have no Recycle Bin: Windows deletes from them for good
                                            bool permanent = !retire && !Recycler.HasRecycleBin(filename);
                                            if (permanent && !confirm) {
                                                // Never delete for good without asking
                                                this.showInfoOnMonitorLater(i, "'" + Path.GetFileName(filename) + "' was not deleted: its drive has no Recycle Bin. Use soft delete, or turn on the confirm dialog (Settings > Keyboard and mouse)", true);
                                                continue;
                                            }
                                            if (confirm) {
                                                Cursor.Show();
                                                this.monitors[i].Focus();
                                                string question = retire
                                                    ? "Move '" + Path.GetFileName(filename) + "' into " + zipName + " in its folder?" + Environment.NewLine + "It won't be shown any more; unzip it to bring it back."
                                                    : permanent
                                                        ? "'" + Path.GetFileName(filename) + "' is on a network or removable drive, which has no Recycle Bin." + Environment.NewLine + "Delete it permanently?"
                                                        : "Are you sure you want to delete '" + Path.GetFileName(filename) + "'?";
                                                deleteFile = DialogResult.Yes == MessageBox.Show(question, retire ? "Confirm Soft Delete" : permanent ? "Confirm Permanent Delete" : "Confirm File Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation);
                                                Cursor.Hide();
                                            }
                                            if (deleteFile) {
                                                if (retire) {
                                                    this.retireFile(i, filename, zipName);
                                                } else {
                                                    this.recycleFile(i, filename, permanent);
                                                }
                                            }
                                        }
                                    }
                                }
                                this.resumeAll(false);
                            }
                        break;
                        default:
        		            if (!e.Alt && !e.Control && !e.Shift) {
                                if (!this.config.getPersistantBool("onlyEscapeExits")) {
                                    this.OnExit();
                                }
                            }
                        break;
                    }
                    this.previousKey = e.KeyCode;
                }
            } 
        }

        public void OnExit() {
            Cursor.Show();
            // Let a soft delete in progress finish; if it doesn't in time, it stops safely (the original and the zip stay as they were)
            if (this.retireQueue.Pending > 0) this.retireQueue.WaitAll(TimeSpan.FromSeconds(10));
            if (this.fileNodes != null) {
                this.fileNodes.waitForImmichChanges(TimeSpan.FromSeconds(5));
                this.fileNodes.CancelBackgroundWorker();
                this.config.setPersistant(this.fileNodes.sourceKey("sequentialStartImageId"), this.fileNodes.currentSequentialSeedId.ToString());
            }
            this.config.savePersistantConfig();
            if (this.fileNodes != null) this.fileNodes.OnExitCleanUp();
            // Manually call config close to ensure it will not cancel the close.
            this.applicationClosing = true;
            Application.Exit();
        }

        private void OnFormClosed(object sender, EventArgs e) {
            this.OnExit();
        }

        class MouseMessageFilter : IMessageFilter {
            public static event MouseEventHandler MouseMove = delegate { };
            public static event MouseEventHandler MouseClick = delegate { };
            const int WM_MOUSEMOVE = 0x0200;
            const int WM_LBUTTONDOWN = 0x0201;
            const int WM_LBUTTONUP = 0x0202;
            const int WM_MOUSEWHEEL = 0x020A;
            const int WM_RBUTTONDOWN = 0x0204;
            const int WM_RBUTTONUP = 0x0205;

            public bool PreFilterMessage(ref Message m) {
                switch (m.Msg) { 
                    case WM_MOUSEMOVE:
                        MouseMove(null, new MouseEventArgs(MouseButtons.None, 0, Control.MousePosition.X, Control.MousePosition.Y, 0));
                    break;
                    case WM_LBUTTONUP: case WM_RBUTTONUP:
                        MouseButtons mb = MouseButtons.Left;
                        switch(m.Msg) {
                            case WM_LBUTTONUP: 
                                mb = MouseButtons.Left;
                            break;
                            case WM_RBUTTONUP:
                                mb = MouseButtons.Right;
                            break;
                        }
                        MouseClick(null, new MouseEventArgs(mb, 1, Control.MousePosition.X, Control.MousePosition.Y, 0));
                    break;


                }
                return false;
            }
        }

        private void MouseClick(object sender, MouseEventArgs e) {
            if (!this.config.Visible) {
                //if (this.config.hiding) return null;
                if (this.config.getPersistantBool("browseMouse")) {
                    switch (e.Button) {
                        case MouseButtons.Left:
                            this.actionNext(1);
                            break;
                        case MouseButtons.Right:
                            this.actionPrevious(1);
                            break;
                    }
                } else {
                    if (!this.config.getPersistantBool("ignoreMouseClick")) this.OnExit();
                }
            }
        }

        public void resetMouseMove() {
            this.mouseX = -1;
            this.mouseY = -1;
            this.mouseExitDetector?.Reset();
        }

        private MouseExitDetector mouseExitDetector;

        /// <summary>"Custom": exits on movement over a distance within a short time (see MouseExitDetector).</summary>
        private bool customMouseMoveExits(Point position) {
            int level = MouseExitDetector.ParseLevel(this.config.getPersistantString("mouseSensitivityLevel"));
            if (this.mouseExitDetector == null || this.mouseExitDetector.Distance != MouseExitDetector.DistanceForLevel(level)) {
                this.mouseExitDetector = new MouseExitDetector(level, MouseExitDetector.MonitorScale);
            }
            return this.mouseExitDetector.Moved(position, Environment.TickCount64);
        }

        public void MouseMove(object sender, MouseEventArgs e) {
            if (this.config.Visible) {
                this.resetMouseMove();
            } else {
                if (this.mouseX != e.X && this.mouseY != e.Y && this.mouseX != -1 && this.mouseY != -1) {
                    Cursor.Show();
                    this.mouseMoveTimer.Stop();
                    this.mouseMoveTimer.Start();
                    this.mouseMoveTimer.Enabled = true;
                }
                if (this.mouseX == -1) this.mouseX = e.X;
                if (this.mouseY == -1) this.mouseY = e.Y;
                int sensitivity = 0;
                string mode = this.config.getPersistantString("mouseSensitivity");
                if (mode == "custom") {
                    if (this.customMouseMoveExits(new Point(e.X, e.Y))) this.OnExit();
                    this.mouseX = e.X;
                    this.mouseY = e.Y;
                    return;
                }
                switch (mode) {
                    case "high":
                        sensitivity = 0;
                    break;
                    case "medium":
                        sensitivity = 10;
                    break;
                    case "low":
                        sensitivity = 50;
                    break;
                    case "none":
                        this.mouseX = e.X;
                        this.mouseY = e.Y;
                    break;
                }
                if (e.X > (this.mouseX + sensitivity) || e.X < (this.mouseX - sensitivity) ||
                    e.Y > (this.mouseY + sensitivity) || e.Y < (this.mouseY - sensitivity)) {
                        this.OnExit();
                }
                this.mouseX = e.X;
                this.mouseY = e.Y;
            }
        }

        void mouseMoveTimer_Tick(object sender, EventArgs e) {
            Cursor.Hide();
            this.mouseMoveTimer.Enabled = false;
        }

        /// <summary>
        /// Handler for UI thread exceptions
        /// </summary>
        static void Application_ThreadException(object sender, ThreadExceptionEventArgs e) {
            Exception ex = e.Exception;

            // Log detailed exception information
            string errorMessage = $"[ThreadException] {ex.GetType().Name}: {ex.Message}\n\nStack Trace:\n{ex.StackTrace}" + Screensaver.running?.ShowingForLog();

            if (ex.InnerException != null) {
                errorMessage += $"\n\nInner Exception: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}\n{ex.InnerException.StackTrace}";
            }

            System.Diagnostics.Debug.WriteLine(errorMessage);

            // Also write to a log file for debugging
            try {
                string logPath = Path.Combine(Constants.selectProgramAppDataFolder(""), "crash.log");
                File.AppendAllText(logPath, $"\n\n=== {DateTime.Now} ===\n{errorMessage}\n");
            } catch {
                // Ignore errors writing to log file
            }

            // Show error to user when debugging
            if (System.Diagnostics.Debugger.IsAttached) {
                MessageBox.Show(errorMessage, "Thread Exception", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args) {
            //MessageBox.Show(String.Join(" ", args));
            IntPtr[] hwnds;
            Actions action = Actions.Screensaver;

            // Draw at the screen's real resolution. The original app set PerMonitorV2 in App.config, which .NET (unlike
            // .NET Framework) does not read; DPI-unaware, Windows stretched the slideshow on scaled displays (soft photos).
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

            // Set up exception handlers
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += Application_ThreadException;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            AppDomain.CurrentDomain.UnhandledException += CleanUpOnException;

            hwnds = null;
            if (args.Length > 0) {
                string arg1 = args[0].ToLower().Trim();
                string arg2 = null;
                if (arg1.Length > 2) {
                    arg2 = arg1.Substring(3).Trim();
                    arg1 = arg1.Substring(0, 2);
                } else if (args.Length > 1) {
                    arg2 = args[1];
                }
                switch (arg1[1]) {
                    case 'a':
                        string path="";
                        for (int i = 1; i < args.Length; i++) path += args[i] + " ";
                        path = path.Trim();
                        //MessageBox.Show(path);
                        Screensaver.setAsCurrentScreensaver(path);
                        /*
                        MessageBox.Show("IsAdmin: " + Convert.ToString(Screensaver.IsRunAsAdmin()) + Environment.NewLine + Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), 
                            Constants.AppFolderName,
                            Constants.DataFolder));*/
//                        MessageBox.Show("IsAdmin: " + Convert.ToString(Screensaver.IsRunAsAdmin()));
                        Application.Exit();
                        return;
                    case 'c':
                        action = Actions.Config;
                    break;
                    case 'p':
                        // The little monitor in Screen Saver Settings: "/p 1234" or "/p:1234". Not the screensaver itself
                        if (long.TryParse(arg2, out long box)) PreviewWindow.Run(new IntPtr(box));
                        return;
                    case 't':
                        action = Actions.Test;
                        hwnds = new IntPtr[args.Length - 1];
                        for (int i = 1; i < args.Length; i++) {
                            hwnds[i - 1] = new IntPtr(long.Parse(args[i]));
                        }
                    break;
                    case 'o':
                        string setting = "0";
                        string value = args[0].Trim("-/\\".ToCharArray());
                        if (string.Compare(value, "on", true) == 0) setting = "1";
                        string oldValue = "on";
                        if (Convert.ToString(Registry.GetValue("HKEY_CURRENT_USER\\Control Panel\\Desktop", "ScreenSaveActive", null)) == "0") oldValue = "off";
                        Registry.SetValue("HKEY_CURRENT_USER\\Control Panel\\Desktop", "ScreenSaveActive", setting);
                        MessageBox.Show("Your screensaver has been turned " + value + "." + Environment.NewLine + "(It was " + oldValue + ")", AppSettings.Name, MessageBoxButtons.OK, MessageBoxIcon.Information );
                        Application.Exit();
                        return;
                    case 'w':
                        action = Actions.Wallpaper;
                    break;
                    case 'r':
                        // Reset photo index (#16): empties the photo list and metadata, keeps settings. "/r /q": no message
                        Screensaver.resetIndexFromCommandLine(arg2 != null && arg2.Trim("-/\\ ".ToCharArray()).Equals("q", StringComparison.OrdinalIgnoreCase));
                        Application.Exit();
                        return;
                    case 'x':
                        string wallpaperPath = args[1].Trim("-/\\".ToCharArray());
                        Wallpaper.setWallpaper(wallpaperPath);
                        Application.Exit();
                        return;

                }
            }
            bool readOnly = Screensaver.singleProcess(action);
            // Removed IE version check - WebView2 handles browser compatibility

            Screensaver screensaver = new Screensaver(action, readOnly, hwnds);
            Screensaver.running = screensaver;
            switch (action) {
                case Actions.Config:
                    Application.Run(screensaver);
                break;
                case Actions.Wallpaper:
                    // Legacy: the hidden settings page's DocumentCompleted generated the wallpaper and exited.
                    // The settings page is no longer loaded outside Config mode, so do it here.
                    screensaver.initForScreensaverAndWallpaper();
                    new Wallpaper(screensaver).generateWallpaper();
                break;
                default:
                    Cursor.Hide();
                    Application.AddMessageFilter(new MouseMessageFilter());
                    MouseMessageFilter.MouseMove += new MouseEventHandler(screensaver.MouseMove);
                    MouseMessageFilter.MouseClick += new MouseEventHandler(screensaver.MouseClick);

                    Application.Run(screensaver);
                break;
            }
        }
    }
}
