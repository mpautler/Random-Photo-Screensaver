using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using System.ComponentModel;
using System.IO;
using System.Windows.Forms;
using System.Data;
using System.Diagnostics;
using System.Collections;

namespace RPS {
    public class FileNodes {
        System.ComponentModel.BackgroundWorker backgroundWorker;

        public List<System.IO.FileSystemWatcher> watchers = new List<FileSystemWatcher>();

        //AutoResetEvent cancelCompleteEvent = new AutoResetEvent(false);

        bool restartBackgroundWorker = false;
        bool onExit = false;
        FileDatabase fileDatabase;
        //FileDatabase metaDatabase;

        ExifTool.Wrapper exifToolWorker;          // Used in background worker
        ExifTool.Wrapper exifToolMain;  // Used in foreground

        Config config;
        Screensaver screensaver;

        int nrFolders = 0;
        int nrFiles = 0;
        //List<string> folders;
        ConcurrentQueue<string> folders = new ConcurrentQueue<string>();
        //ConcurrentQueue<string> files = new ConcurrentQueue<string>();

        string allowedExtensions;
        bool ignoreHiddenFiles;
        bool ignoreHiddenFolders;
        bool excludeSubfolders;
        List<string> excludedSubfolders;
        string rawExtensions = null;

        int nrUnprocessedMetadata = -1;

        System.Diagnostics.Stopwatch swFileScan;
        System.Diagnostics.Stopwatch swMetadata;

        public long currentSequentialSeedId = -1;

        object bwSender;
        DoWorkEventArgs bwEvents;

        /// <summary>
        /// The Immich server when the photos come from there, or null when they come from folders. Decided when the
        /// screensaver starts: the two sources have separate indexes and histories.
        /// </summary>
        public readonly ImmichSource immich;
        // Stops requests to Immich when the update is cancelled; set while no update is running
        CancellationTokenSource immichCancel = new CancellationTokenSource();
        readonly ManualResetEventSlim immichIdle = new ManualResetEventSlim(true);
        string immichStatus = null;
        // A slideshow can run for days: look for changes now and then
        System.Windows.Forms.Timer immichTimer;
        const int ImmichUpdateMinutes = 60;

        public FileNodes(Config config, Screensaver screensaver) {
            this.config = config;
            this.screensaver = screensaver;
            if (config.isImmich()) {
                this.immich = new ImmichSource();
                PhotoServer.Immich = this.immich;
            }
            this.fileDatabase = new FileDatabase(this.screensaver.readOnly, this.immich != null);
            //this.fileDatabase.MetadataReadEvent += new MetadataReadEventHandler(metadataShow);

            if (screensaver.action != Screensaver.Actions.Wallpaper) {

                this.resetFoldersQueue();
                
                this.backgroundWorker = new System.ComponentModel.BackgroundWorker();
                this.backgroundWorker.WorkerReportsProgress = true;
                this.backgroundWorker.WorkerSupportsCancellation = true;
                this.backgroundWorker.DoWork += new DoWorkEventHandler(DoWorkImageFolder);
                this.backgroundWorker.ProgressChanged += new ProgressChangedEventHandler(progressChanged);
                this.backgroundWorker.RunWorkerCompleted += new RunWorkerCompletedEventHandler(runWorkerCompleted);

                // Use local folders as this.folders is used in backgroundWorker
                //var folders = Utils.stringToConcurrentQueue(Convert.ToString(this.config.getPersistant("folders")));             
                // Purge database in main thread rather, to avoid having to run database filter twice
                this.purgeNotMatchingParentFolders(this.folders);

                this.backgroundWorker.RunWorkerAsync();
            }
        }

        public void resetFoldersQueue() {
            this.nrFiles = 0;
            this.nrFolders = 0;
            this.nrUnprocessedMetadata = -1;

            this.watchers.Clear();
            if (this.immich != null) return;

            this.folders = Utils.stringToConcurrentQueue(this.config.getPersistantString("folders"));
            //this.screensaver.fileNodes.resetFoldersQueue();
            if (this.screensaver.fileNodes != null) this.screensaver.fileNodes.purgeNotMatchingParentFolders(this.folders);
        }
        /*
        void metadataShow(ImageMetadataStatus imageMetadata) {
            this.screensaver.monitors[imageMetadata.monitorId].showMetadataOnMonitor(imageMetadata.metadata);
            //this.Invoke()
            //this.MetadataReadEvent(imageMetadata);
            //            this.screensaver.monitors[imageMetadata.monitorId].showMetadataOnMonitor(imageMetadata.metadata);
            //this.screensaver.monitors[imageMetadata.monitorId].showImage(false);
        }*/

        /// <summary>The setting that turns the filter on: each photo source has its own filter.</summary>
        string useFilterKey { get { return this.immich != null ? "immichUseFilter" : "useFilter"; } }

        public void setFilterSQL(string sql) {
            if (this.immich != null) sql = FileDatabase.ImmichMatchSQL; // Immich finds the photos (ImmichIndexer)
            this.config.setPersistant(this.useFilterKey, true);
            this.fileDatabase.setFilterSQL(sql);
            this.showProgress();
        }

        /// <summary>Turns Immich's filter on or off as set, when starting and after it was changed in the settings.</summary>
        public void applyImmichFilter() {
            if (this.config.getPersistantBool("immichUseFilter")) this.fileDatabase.setFilterSQL(FileDatabase.ImmichMatchSQL);
            else this.fileDatabase.clearFilter();
        }

        public void clearFilter() {
            this.config.setPersistant(this.useFilterKey, false);
            this.fileDatabase.clearFilter();
            this.showProgress();
        }

        public void resetFilter() {
            if (this.config.getPersistantBool(this.useFilterKey)) {
                this.fileDatabase.resetFilter();
            } else {
                this.fileDatabase.clearFilter();
            }
            this.showProgress();
        }

        public void exifToolWorkerStarted() {
            if (this.exifToolWorker == null) {
                try {
                    this.exifToolWorker = new ExifTool.Wrapper(Convert.ToString(this.config.getPersistant("exifTool")));
                    this.exifToolWorker.Starter();
                } catch (Exception e) {
                    this.screensaver.showInfoOnMonitors(e.Message, true, true);
                }
            }
        }

        public void exifToolMainStarted() {
            if (this.exifToolMain == null) {
                this.exifToolMain = new ExifTool.Wrapper(Convert.ToString(this.config.getPersistant("exifTool")));
                this.exifToolMain.Starter();
            }
        }

        public void CancelBackgroundWorker() {
            if (this.backgroundWorker != null) this.backgroundWorker.CancelAsync(); // first: updateFromImmich checks it after renewing the token
            this.immichCancel.Cancel();
        }

        private bool bwCancelled() {
            if ((backgroundWorker.CancellationPending == true)) {
                this.bwEvents.Cancel = true;
                return true;
            } else {
                BackgroundWorker worker = this.bwSender as BackgroundWorker;
                try {
                    worker.ReportProgress(10);
                } catch (System.InvalidOperationException) {
                    // Thrown when out of sync on application exit
                }
                return false;
            }
        }

        // Set by resetIndex: the next scan first empties the index (on the scan's thread, after the current one stopped)
        volatile bool resetIndexPending = false;

        /// <summary>
        /// Empties the photo index and metadata and scans the folders again (#16, "Reset photo index"). The current
        /// scan is stopped first; the reset runs at the start of the new one.
        /// </summary>
        public void resetIndex() {
            if (this.screensaver.readOnly) throw new InvalidOperationException("The photo index is in use by another copy of RPS");
            if (this.backgroundWorker == null) {
                this.fileDatabase.resetIndex();
                return;
            }
            this.resetIndexPending = true;
            this.restartBackgroundWorkerImageFolder();
        }

        public void restartBackgroundWorkerImageFolder() {
            if (this.backgroundWorker != null) {
                if (this.backgroundWorker.IsBusy) {
                    this.restartBackgroundWorker = true;
                    this.CancelBackgroundWorker();
                } else {
                    this.restartBackgroundWorker = false;
                    this.screensaver.fileNodes.resetFoldersQueue();
                    this.backgroundWorker.RunWorkerAsync();
                }
            }
        }

        private void OnFolderCreated(object source, FileSystemEventArgs e) {
            if (this.folders.Count > 0 && this.backgroundWorker.IsBusy) {
                this.folders.Enqueue(e.FullPath);
            } else {
                this.folders.Enqueue(e.FullPath);
                this.showProgress();
            }
        }

        private void OnFolderDeleted(object source, FileSystemEventArgs e) {
            this.fileDatabase.purgeMatchingParentPaths(Utils.addTrailingSlash(e.FullPath));
            this.showProgress();
        }

        private void OnFolderRenamed(object source, RenamedEventArgs e) {
            // TODO Fix rename in database
            this.fileDatabase.renameFolderPaths(Utils.addTrailingSlash(e.OldFullPath), Utils.addTrailingSlash(e.FullPath));

            Debug.WriteLine("Rename folder: " + e.FullPath + " " + e.ChangeType);
            // TODO
        }

        private void OnFileCreated(object source, FileSystemEventArgs e) {
            Debug.WriteLine("New file: " + e.FullPath + " " + e.ChangeType);
            this.addImage(e.FullPath);
            this.showProgress();
        }


        private void OnFileDeleted(object source, FileSystemEventArgs e) {
            this.deleteFromDB(e.FullPath);
            this.showProgress();
        }

        private void OnFileRenamed(object source, RenamedEventArgs e) {
            this.screensaver.fileNodes.updatePath(fileDatabase.getIdFromPath(e.OldFullPath), e.FullPath);
        }

        private void addImage(string filename) {
            FileInfo fi = new FileInfo(filename);
            if (
                // Image has to have extension
                (fi.Extension.Length > 0) &&
                // Check allowed file extensions
                MediaFormats.HasExtension(allowedExtensions, filename) &&
                // Ignore hidden files if option checked
                (!ignoreHiddenFiles || (ignoreHiddenFiles && (fi.Attributes & FileAttributes.Hidden) != FileAttributes.Hidden))
            ) {
                this.nrFiles++;
                try {
                    this.fileDatabase.addFileToDB(fi);
                } catch (Exception e) {
                    this.screensaver.showInfoOnMonitors("Error: " + e.Message, true);
                }
            }
        }

        private void processFolders() {
            try {
                this.allowedExtensions = this.config.getPersistantString("imageExtensions").ToLower() + " " + this.config.getPersistantString("videoExtensions").ToLower();
                this.ignoreHiddenFiles = this.config.getPersistantBool("ignoreHiddenFiles");
                this.ignoreHiddenFolders = this.config.getPersistantBool("ignoreHiddenFolders");
                this.excludedSubfolders = Utils.stringToList(Convert.ToString(this.config.getPersistant("excludedSubfolders")).ToLower());
                this.excludeSubfolders = this.config.getPersistantBool("excludeAllSubfolders");

                if (this.config.getPersistantBool("rawUseConverter")) {
                    this.rawExtensions = Convert.ToString(this.config.getPersistant("rawExtensions")).ToLower();
                    this.allowedExtensions += " " + rawExtensions;
                }            
            } catch (Exception e) {
                Debug.WriteLine("processFolders #1" + e.Message);
                // TODO: only catch:
                // System.NullReferenceException
                // System.Runtime.InteropServices.InvalidComObjectException icoe
                // Occurs when shutting down, cancel thread
                this.bwCancelled();
                return;
            }
           
            while (this.folders.Count > 0) {
                //Debug.WriteLine(folders[0]);
                if (this.bwCancelled() == true) return;

                //this.folders[0] = this.folders[0].Trim();

                // Get first value from folders queue.
                string folder;
                if (!this.folders.TryPeek(out folder)) {
                    Debug.WriteLine("folders queue trypeek failed when it should have succeeded.");
                } else {
                    if (!Directory.Exists(folder)) {
                        this.fileDatabase.purgeMatchingParentPaths(folder);
                    } else {
                        this.nrFolders++;
                        //HtmlElement he;

                        //                    try {
                        if (this.config.getPersistantBool("watchFolders")) {
                            System.IO.FileSystemWatcher fileWatcher = new System.IO.FileSystemWatcher();
                            //watcher.SynchronizingObject = this;
                            fileWatcher.NotifyFilter = NotifyFilters.FileName;
                            fileWatcher.Created += new FileSystemEventHandler(OnFileCreated);
                            fileWatcher.Deleted += new FileSystemEventHandler(OnFileDeleted);
                            fileWatcher.Renamed += new RenamedEventHandler(OnFileRenamed);
                            fileWatcher.Path = folder;
                            fileWatcher.EnableRaisingEvents = true;
                            fileWatcher.IncludeSubdirectories = true;
                            this.watchers.Add(fileWatcher);

                            System.IO.FileSystemWatcher folderWatcher = new System.IO.FileSystemWatcher();
                            //watcher.SynchronizingObject = this;
                            folderWatcher.NotifyFilter = NotifyFilters.DirectoryName;
                            folderWatcher.Created += new FileSystemEventHandler(OnFolderCreated);
                            folderWatcher.Deleted += new FileSystemEventHandler(OnFolderDeleted);
                            folderWatcher.Renamed += new RenamedEventHandler(OnFolderRenamed);
                            folderWatcher.Path = folder;
                            folderWatcher.EnableRaisingEvents = true;
                            folderWatcher.IncludeSubdirectories = true;

                            this.watchers.Add(folderWatcher);
                        }
                        /*                  } catch (Exception e) {
                                              Debug.WriteLine("processFolders #2" + e.Message);
                                              // TODO: only catch:
                                              // System.NullReferenceException
                                              // System.Runtime.InteropServices.InvalidComObjectException icoe
                                              // Occurs when shutting down, cancel thread
                                              this.bwCancelled();
                                              return;
                                          }*/

                        string[] filenames = new string[] { };
                        try {
                            filenames = Directory.GetFiles(folder);
                        } catch (System.UnauthorizedAccessException) {
                            // Remove from folders queue
                            this.folders.TryDequeue(out folder);
                        }
                        var i = 0;
                        foreach (string filename in filenames) {
                            i++;
                            this.addImage(filename);
                            if ((i % 10 == 0) && (this.bwCancelled() == true)) break;
                        }
                        if (!excludeSubfolders) {
                            string[] subfolders = new string[] { };
                            try {
                                subfolders = Directory.GetDirectories(folder);
                            } catch (System.UnauthorizedAccessException) { }
                            i = 0;
                            foreach (string subfolder in subfolders) {
                                FileAttributes fa = File.GetAttributes(subfolder);
                                // Ignore hidden folders if option checked
                                if (!ignoreHiddenFolders || (ignoreHiddenFolders && (fa & FileAttributes.Hidden) != FileAttributes.Hidden)) {
                                    if (excludedSubfolders.IndexOf(Path.GetFileName(subfolder.ToLower())) == -1) {
                                        i++;
                                        this.folders.Enqueue(subfolder);
                                        //this.folders.Add(subfolder);
                                    }
                                } else {
                                    this.fileDatabase.purgeMatchingParentPaths(subfolder);
                                }
                                if ((i % 100 == 0) && (this.bwCancelled() == true)) break;
                            }
                        }
                    }
                }
                // Remove from folders queue
                this.folders.TryDequeue(out folder);
            }
            this.fileDatabase.resetIfChangedFilter();
        }

        public string exifToolCommand(string command) {
            this.exifToolMainStarted();
            return this.exifToolMain.SendCommand(command);
        }

        public string exifToolGetMetadata(string command, long imageId) {
            this.exifToolMainStarted();
            string metadata = this.exifToolMain.SendCommand(command);
            // Hangs screensaver when database is locked
            //if (imageId > 0 && metadata != null) this.fileDatabase.addMetadataToDB(imageId, metadata);
            return metadata;
        }

        public List<KeyValuePair<string, long>> yearCounts() {
            return this.fileDatabase.yearCounts();
        }

        public bool addMetadataToDB(long imageId, string meta) {
            return this.fileDatabase.addMetadataToDB(imageId, meta);
        }

        public void processMetadata() {
            // Date taken for metadata read by an earlier version
            if (this.fileDatabase.backfillDateTaken(this.bwCancelled) > 0) {
                // ...and into the photo list for sequential order by date taken
                this.fileDatabase.syncDateTaken(true);
                this.fileDatabase.resetIfChangedFilter();
            }
            if (this.bwCancelled() == true) return;
            this.nrUnprocessedMetadata = this.fileDatabase.nrMetadataImagesToProcess();
            DataRow dr;
            dr = this.fileDatabase.nextMetadataLessImage();
            int i = 0;
            string meta = null;
            while (dr != null) {
                if (this.bwCancelled() == true) return;
                if (i % 50 == 0) this.fileDatabase.toggleMetadataTransaction(this.bwCancelled());
                this.exifToolWorkerStarted();
                if (this.exifToolWorker != null) {
                    meta = this.exifToolWorker.SendCommand(Convert.ToString(dr["path"]) + Constants.ExifToolMetadataOptions);
                    if (this.bwCancelled() == true) return;
                    this.fileDatabase.addMetadataToDB(Convert.ToInt32(dr["id"]), meta);
                }
                if (!this.fileDatabase.readOnly) {
                    this.nrUnprocessedMetadata--;
                    if (this.bwCancelled() == true) return;
                    dr = this.fileDatabase.nextMetadataLessImage();
                    i++;
                } else {
                    this.screensaver.showInfoOnMonitors("Database locked, read only");
                    dr = null;
                }
            }
            this.fileDatabase.toggleMetadataTransaction(this.bwCancelled());
            this.fileDatabase.resetIfChangedFilter();
        }


        public void debugMonitorInfo(int m, SortOrder d, int o, DataRow dr, string s) {
            if (dr == null) this.screensaver.monitors[m].showInfoOnMonitor("getSequentialImage(monitor " + m + ", direction " + d.ToString() + ", offset "+o+") ["+s+"]: null");
            else this.screensaver.monitors[m].showInfoOnMonitor("getSequentialImage(monitor " + m + ", direction " + d.ToString() + ", offset " + o + ") [" + s + "]: " + dr["id"]);
        }

        public bool cacheRawImage(string rawSource, string jpgDest, bool hideFolder, bool hideFile) {
            if (File.Exists(jpgDest)) return true;

            if (!File.Exists(Convert.ToString(this.config.getPersistant("rawConverter")))) {
                throw new FileNotFoundException("Raw converter: '" + this.config.getPersistant("rawConverter") + "' not found.");
            }

            if (!Directory.Exists(Path.GetDirectoryName(jpgDest))) {
                Directory.CreateDirectory(Path.GetDirectoryName(jpgDest));
                if (hideFolder) {
                    DirectoryInfo di = new DirectoryInfo(Path.GetDirectoryName(jpgDest));
                    di.Attributes |= FileAttributes.Hidden;
                }
            }

            // Convert raw
            // Hide raw file
            string size = "";
            if (this.config.getPersistantString("rawCacheSize") == "monitor") {
                size = "--size=" + this.config.maxMonitorDimension;// Get screen max dimensions!!!

            }
            System.Threading.Thread.Sleep(250);
            Process p = new Process();
            p.StartInfo.UseShellExecute = false;
            p.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
            p.StartInfo.CreateNoWindow = true;
            p.StartInfo.FileName = Convert.ToString(this.config.getPersistant("rawConverter"));
            p.StartInfo.Arguments = size + " " + Convert.ToString(this.config.getPersistant("rawConverterParams")).Replace("#RAW#", rawSource).Replace("#JPG#", jpgDest);
            p.Start();
            p.PriorityClass = ProcessPriorityClass.BelowNormal;
            p.WaitForExit();
            
            if (File.Exists(jpgDest)) {
                if (hideFile) {
                    FileInfo fi = new FileInfo(jpgDest);
                    fi.Attributes |= FileAttributes.Hidden;
                }
            }
            return true;
        }

        public string checkImageCache(string filename, long monitor, ref Hashtable settings) {
            if (ImmichPath.Is(filename)) {
                // Videos are played from the server as they are needed (PhotoServer)
                if (this.immich == null || Convert.ToString(settings["mediatype"]) == "video") return filename;
                return this.immich.GetImageAsync(filename, this.config.getPersistantString("immichQuality") == "full", CancellationToken.None).GetAwaiter().GetResult();
            }
            string rawExtensions = Convert.ToString(this.config.getPersistant("rawExtensions"));
            bool rawUseConverter = this.config.getPersistantBool("rawUseConverter");
            //if ((this.config.getPersistant("rawExtensions").IndexOf(Path.GetExtension(filename).ToLower()) > -1) && this.config.getCheckboxValue("rawUseConverter")) {
            if (rawUseConverter && MediaFormats.HasExtension(rawExtensions, filename)) {
                string cachedFilename = null;
                bool hideFolder = true;
                bool hideFile = false;

                switch (this.config.getPersistantString("rawLocation")) {
                    case "subfolder":
                        cachedFilename = Path.Combine(
                            Path.GetDirectoryName(filename),
                            Convert.ToString(this.config.getPersistant("rawSubfolder")),
                            Path.GetFileNameWithoutExtension(filename) + Constants.rawFileConvertedExt
                        );
                        hideFile = false;
                    break;
                    case "separate":
                        cachedFilename = Path.Combine(
                            Convert.ToString(this.config.getPersistant("rawFolder")),
                            Path.ChangeExtension(filename, Constants.rawFileConvertedExt).Replace(":", "")
                        );
                        hideFolder = false;
                        hideFile = false;
                    break;
                    default:
                        cachedFilename = Path.ChangeExtension(filename, Constants.rawFileConvertedExt);
                        hideFile = true;
                    break;
                }
                if (!File.Exists(cachedFilename)) this.cacheRawImage(filename, cachedFilename, hideFolder, hideFile);
                if (settings.ContainsKey("raw")) settings["raw"] = true;
                else settings.Add("raw", true);
                //this.screensaver.monitors[monitor].showInfoOnMonitor("");
                return cachedFilename;
            }
            // HEIC photos (also when named .jpg) are shown from a JPEG copy; null if not HEIC or no decoder
            if (Convert.ToString(settings["mediatype"]) != "video") {
                string heifJpeg = HeifImages.DisplayPath(filename);
                if (heifJpeg != null) return heifJpeg;
            }
            return filename;
        }

        public int getNrImagesFilter() {
            return this.screensaver.fileNodes.fileDatabase.nrImagesFilter();
        }
/*
        public DataRow getFirstImage(int monitor) {
            this.
            /*
            string[] imageIds;
            string s = this.config.getPersistant("randomStartImages");
            if (s != null && s.Length > 0) {
                imageIds = s.Split(';');
                long imageId;
                try {
                    imageId = Convert.ToInt32(imageIds[monitor]);
                } catch (Exception e) {
                    imageId = -1;
                }
                return this.fileDatabase.getImageById(imageId, 0);
            }
            return null;
        }*/

/*        public DataRow getSequentialImageFromId(int monitor, int offset) {

        }*/

        public DataRow getSequentialImage(int offset) {
            return this.getSequentialImage(offset, false);
        }

        public DataRow getSequentialImage(int offset, bool readOnly) {
            return this.getSequentialImage(this.currentSequentialSeedId, offset, readOnly);
        }

        public DataRow getSequentialImage(long seedId, int offset) {
            return this.getSequentialImage(seedId, offset, false);
        }

        public DataRow getSequentialImage(long seedId, int offset, bool readOnly) {
            DataRow currentImage = null;

            string sortByColumn = this.screensaver.config.getPersistantString("sortBy");
            SortOrder sortDirection = new SortOrder(this.screensaver.config.getPersistantString("sortDirection"));

            if (seedId == -1) {
                try {
                    long imageId;
                    imageId = Convert.ToInt32(this.config.getPersistant(this.sourceKey("sequentialStartImageId")));
                    currentImage = this.fileDatabase.getImageById(imageId, (this.screensaver.monitors.Length - 1) * -1, sortByColumn, sortDirection);
                } catch (Exception e) {
                    Debug.WriteLine("getSequentialImage " + e.Message); 
                    currentImage = this.fileDatabase.getFirstImage(sortByColumn, sortDirection);
                }
            } else {
                currentImage = fileDatabase.getImageById(seedId, offset, sortByColumn, sortDirection);
            }
            if (!readOnly && currentImage != null) {
                this.currentSequentialSeedId = Convert.ToInt32(currentImage["id"]);
            }
            return currentImage;
        }

        public DataRow getImageById(long id, long offset) {
            if (offset == 0) {
                return fileDatabase.getImageById(id, offset);
            } else {
                string sortByColumn = this.screensaver.config.getPersistantString("sortBy");
                SortOrder sortDirection = new SortOrder(this.screensaver.config.getPersistantString("sortDirection"));
                return fileDatabase.getImageById(id, offset, sortByColumn, sortDirection);
            }
        }

        public DataRow getRandomImage() {
            return this.getRandomImage(0);
        }

        public DataRow getRandomImage(long offset) {
            return fileDatabase.getRandomImage(offset);
        }

        /// <summary>
        /// The next slide in random order: avoids recently shown photos, and with "Show every photo once before
        /// repeating" deals every photo once per round.
        /// </summary>
        public DataRow getNextRandomImage() {
            if (this.immich != null && this.immich.Offline) {
                DataRow cached = this.getCachedImmichImage();
                if (cached != null) return cached;
            }
            bool everyPhotoOnce = this.config.hasPersistantKey("randomEveryPhotoOnce") && this.config.getPersistantBool("randomEveryPhotoOnce");
            long? id = this.fileDatabase.nextRandomId(everyPhotoOnce, this.screensaver.recentlyShown, out bool newRound);
            if (id == null) return null;
            if (newRound) {
                this.screensaver.showInfoOnMonitors(String.Format("All {0:##,#} photos and videos shown, starting over", this.fileDatabase.nrImagesFilter()));
            }
            return this.fileDatabase.getImageById(id.Value, 0);
        }

        /// <summary>
        /// While Immich can't be reached: a random photo out of those downloaded earlier (and in the filter, if one is
        /// on), if possible one not shown lately. Null if there is none.
        /// </summary>
        DataRow getCachedImmichImage() {
            List<string> cached = this.immich.Media.CachedIds();
            long candidate = 0, window = this.screensaver.recentlyShown.WindowFor(cached.Count);
            for (int tries = 0; tries < 200 && cached.Count > 0; tries++) {
                int i = Random.Shared.Next(cached.Count);
                long id = this.fileDatabase.getIdFromImmichId(cached[i]);
                cached.RemoveAt(i);
                if (id == 0 || !this.fileDatabase.imageExists(id)) continue;
                candidate = id;
                if (!this.screensaver.recentlyShown.ShownWithin(id, window)) break;
            }
            return candidate == 0 ? null : this.fileDatabase.getImageById(candidate, 0);
        }

        /// <summary>
        /// The name of a setting that holds photo ids (history, last photo): these mean something else in each index,
        /// so each photo source has its own.
        /// </summary>
        public string sourceKey(string key) {
            return this.immich != null ? "immich" + char.ToUpperInvariant(key[0]) + key.Substring(1) : key;
        }

        /// <summary>
        /// Rates an Immich photo or tags it to be retired, in the background. <paramref name="done"/> gets the message
        /// to show and whether it worked, on a background thread.
        /// </summary>
        public void changeImmichPhoto(long id, string path, int? stars, Action<string, bool> done) {
            string immichId = ImmichPath.IdOf(path);
            string name = Path.GetFileName(path);
            if (immichId == null || this.immich == null) return;
            Task change = Task.Run(async () => {
                try {
                    if (stars != null) {
                        await this.immich.RateAsync(immichId, stars.Value);
                        string metadata = this.fileDatabase.getMetadataById(id);
                        if (metadata != null) this.fileDatabase.updateMetadataText(id, ImmichAsset.WithRating(metadata, stars.Value));
                        done(stars.Value > 0 ? "Rated " + new string('\u2605', stars.Value) + " in Immich" : "Rating removed in Immich", true);
                    } else {
                        await this.immich.RetireAsync(immichId);
                        this.fileDatabase.deleteFromDB(id);
                        done("'" + name + "' is tagged " + ImmichTags.Retire + " in Immich", true);
                    }
                } catch (Exception e) {
                    done("'" + name + "' was not " + (stars != null ? "rated" : "retired") + ": " + e.Message, false);
                }
            });
            lock (this.immichChanges) {
                this.immichChanges.RemoveAll(t => t.IsCompleted);
                this.immichChanges.Add(change);
            }
        }

        readonly List<Task> immichChanges = new List<Task>();

        /// <summary>Lets ratings and retire tags on their way to Immich finish before the screensaver exits.</summary>
        public void waitForImmichChanges(TimeSpan timeout) {
            Task[] pending;
            lock (this.immichChanges) pending = this.immichChanges.ToArray();
            if (pending.Length > 0) Task.WaitAll(pending, timeout);
        }

        /// <summary>The picture file for the wallpaper: the photo itself, or the downloaded copy of one in Immich.</summary>
        public string localPicture(string path) {
            if (path == null || !ImmichPath.Is(path)) return path;
            if (this.immich == null) return null;
            return this.immich.GetImageAsync(path, this.config.getPersistantString("immichQuality") == "full").GetAwaiter().GetResult();
        }

        /// <summary>Whether the photo is still in the index (and in the filter, if one is on).</summary>
        public bool imageExists(long id) {
            return this.fileDatabase.imageExists(id);
        }

        public string getMetadataById(long id) {
            return this.fileDatabase.getMetadataById(id);
        }

        public DataTable runSQLByPassFilter(string subQuery) {
            return this.fileDatabase.runSQLByPassFilter(subQuery);
        }

        public int deleteFromDB(string path) {
            return this.fileDatabase.deleteFromDB(path);
        }

        public int deleteFromDB(long id) {
            return this.fileDatabase.deleteFromDB(id);
        }

        public int purgeNotMatchingParentFolders(string folders) {
            return this.purgeNotMatchingParentFolders(Utils.stringToConcurrentQueue(folders));
        }

        public int purgeNotMatchingParentFolders(ConcurrentQueue<string> folders) {
            if (this.immich != null) return 0; // no folders: this would empty the index
            return this.fileDatabase.purgeNotMatchingParentFolders(folders, this.screensaver.config.getPersistantBool("excludeAllSubfolders"), Utils.stringToList(this.screensaver.config.getPersistantString("excludedSubfolders")));
        }

        public (long photos, long? matching) counts(string filterSql) {
            return this.fileDatabase.counts(filterSql);
        }

        public int purgeMediaDatabase() {
            return this.fileDatabase.purgeMediaDatabase();
        }

        public void updatePath(long id, string path) {
            this.fileDatabase.updateFileNodesPath(id, path);
        }
        
/*
        public void addIdToMetadataQueue(long monitorId, DataRow image) {
            this.fileDatabase.addIdToMetadataQueue(monitorId, image);
        }
        */
        private void DoWorkImageFolder(object sender, DoWorkEventArgs e) {
//            Debug.WriteLine(this.config.getPersistant("folders"));
            BackgroundWorker worker = sender as BackgroundWorker;
            // Lower priority to ensure smooth working of main screensaver
            System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
            this.bwSender = sender;
            this.bwEvents = e;
            if (!this.screensaver.readOnly) {
                if (this.resetIndexPending) {
                    this.resetIndexPending = false;
                    this.fileDatabase.resetIndex();
                    this.nrUnprocessedMetadata = -1;
                }
                // Date taken for photos listed by an earlier version (sequential order by date taken), before the
                // folder scan, which can take long on a network share
                if (this.immich != null) this.updateFromImmich();
                else {
                if (this.fileDatabase.syncDateTaken(false) > 0) this.fileDatabase.resetIfChangedFilter();
                this.swFileScan = new System.Diagnostics.Stopwatch();
                this.swMetadata = new System.Diagnostics.Stopwatch();
                // Folder purge done in main thread
                this.swFileScan.Start();
                this.processFolders();
                this.swFileScan.Stop();
                Debug.WriteLine("FileScan: " + swFileScan.ElapsedMilliseconds + "ms");
                this.swMetadata.Start();
                this.processMetadata();
                this.swMetadata.Stop();
                Debug.WriteLine("Metadata: " + swMetadata.ElapsedMilliseconds + "ms");
                }
            }

            if (!this.backgroundWorker.CancellationPending) this.fileDatabase.purgeMetadata();
            //if (Convert.ToDateTime(this.config.setValue("wallpaperLastChange")).Equals(DateTime.Today));
            if (!this.backgroundWorker.CancellationPending) {

                Wallpaper wallpaper = new Wallpaper(this.screensaver);
                if (wallpaper.changeWallpaper()) {
                    switch (this.config.getPersistantString("wallpaperSource")) {
                        case "on": // Backwards compatability old settings
                        case "current":
                            wallpaper.generateWallpaper();
                        break;
                        case "filter":
                            if (this.immich != null) { // its SQL is about folders; Immich has its own filter
                                wallpaper.generateWallpaper();
                                break;
                            }
                            string sql = this.config.getPersistantString("wallpaperSourceFilterSQL");
                            if (sql != "") wallpaper.generateWallpaperFromSQL(sql);
                        break;
                    }
                }
            }

            //this.cancelCompleteEvent.Set();

/*
            var command = new SqliteCommand(conn);
            command.CommandText = @"SELECT COUNT(id) FROM `FileNodes`;";
            //SqliteDataReader reader = command.ExecuteReader();
            //while (reader.Read()) {
            Debug.WriteLine("Rows in DB: " + Convert.ToInt32(command.ExecuteScalar()));
            */
        }

        /// <summary>The photo list and the filter from Immich, in place of the folder scan (on the scan's thread).</summary>
        void updateFromImmich() {
            this.immichCancel = new CancellationTokenSource();
            this.immichIdle.Reset();
            try {
                if (this.bwCancelled()) return; // cancelled just before the new token
                ImmichFilter filter = this.config.getPersistantBool("immichUseFilter") ? ImmichFilter.Parse(this.config.getPersistantString("immichFilter")) : null;
                var indexer = new ImmichIndexer(this.immich, this.fileDatabase, status => {
                    this.immichStatus = status;
                    if (this.bwCancelled()) throw new OperationCanceledException(); // also reports progress
                });
                indexer.RunAsync(filter, this.immichCancel.Token).GetAwaiter().GetResult();
                this.immichStatus = null;
                if (!int.TryParse(this.config.getPersistantString("immichCacheMB"), out int cacheMB) || cacheMB < 50) cacheMB = ImmichMedia.DefaultLimitMB;
                this.immich.Media.Prune(cacheMB * 1024L * 1024L);
            } catch (OperationCanceledException) {
                this.bwEvents.Cancel = true;
            } catch (ImmichException e) {
                this.immichStatus = e.Message;
            } finally {
                this.immichIdle.Set();
            }
        }

        /// <summary>Why there is nothing to show, when the photos come from Immich.</summary>
        string noImmichPhotosMessage() {
            if (this.immich.Problem != null) return "<p>" + QuickMetadataItems.EncodeHtml(this.immich.Problem, true) + "</p>" + Constants.PressSForSetup;
            return this.config.getPersistantBool("immichUseFilter") ? "<p>No photos in Immich match the filter.</p>" + Constants.PressSForSetup : "<p>Immich has no photos to show.</p>";
        }

        private string showProgress() {
            String info = "";// = "No files found in folder(s) - Press 'S' key to show configuration screen";
            long nrImagesFiltered = this.fileDatabase.nrImagesFilter();
            long nrImagesInDb = this.fileDatabase.nrImagesInDB();
            if (nrImagesFiltered > 0 || nrImagesInDb > 0) {
                info += String.Format("DB {0:##,#} images; ", nrImagesInDb);
            }
            if (this.screensaver.config.getPersistantBool(this.useFilterKey)) {
                if (nrImagesFiltered == 0) info += " filter: no images found; ";
                else info += String.Format("filtered {0:##,#} images; ", nrImagesFiltered);
            }
            if (this.immich != null) {
                if (this.immichStatus != null) info += QuickMetadataItems.EncodeHtml(this.immichStatus, true);
            } else if (this.nrUnprocessedMetadata > 0) {
                info += String.Format(" Metadata queue {0:##,#} files", this.nrUnprocessedMetadata);
            } else {
                if (this.nrFiles > 0 || this.nrFolders > 0) {
                    info += String.Format("Scanned {0:##,#} files in {1:##,#} folders", this.nrFiles, this.nrFolders);
                }
            }
            if (this.screensaver.readOnly) {
                info += " Read Only - " + AppSettings.Abbr + " is already running";
            }
            try {
                for (int i = 0; i < this.screensaver.monitors.Length; i++) {

                    if (this.screensaver.monitors[i].InvokeRequired) {
                        MethodInvoker del = delegate { this.screensaver.monitors[i].PostScript("showIndexProgress", new String[] { info }); };
                        this.screensaver.monitors[i].Invoke(del);

//                        this.screensaver.monitors[i].browser.Invoke(new MethodInvoker(() => this.InvokeScript("showIndexProgress", new String[] { info })));
//                        this.screensaver.monitors[i].InvokeScript("showIndexProgress", new String[] { info });
                    } else {
                        this.screensaver.monitors[i].PostScript("showIndexProgress", new String[] { info });
                    }
                }
                // TODO: Limit exceptions?
            } catch (Exception ex) {
                Debug.WriteLine("progressChanged " + ex.Message);
                //NullReferenceException
                // System.ObjectDisposedException: thrown on change screen saver preview

            }
            return info;
        }

        private void progressChanged(object sender, ProgressChangedEventArgs e) {
            this.showProgress();
        }

        private void runWorkerCompleted(object sender, RunWorkerCompletedEventArgs e) {
            // A restart asked for while the scan was finishing (it may complete without noticing the cancel)
            if (this.restartBackgroundWorker && !e.Cancelled && !this.onExit) {
                this.restartBackgroundWorker = false;
                this.screensaver.fileNodes.resetFoldersQueue();
                this.backgroundWorker.RunWorkerAsync();
                return;
            }
            if ((e.Cancelled == true)) {
                if (this.restartBackgroundWorker && !this.onExit) {
                    this.restartBackgroundWorker = false;
                    this.screensaver.fileNodes.resetFoldersQueue();
                    this.backgroundWorker.RunWorkerAsync();
                    Debug.WriteLine("BackgroundWorker Restarted");
                } else {
                    Debug.WriteLine("BackgroundWorker Canceled!");
                }
            } else if (!(e.Error == null)) {
                Debug.WriteLine("BackgroundWorker Error: " + e.Error.Message);
            } else {
                if (this.screensaver.fileNodes.fileDatabase.nrImagesFilter() == 0) {
                    this.screensaver.showInfoOnMonitors(this.immich != null ? this.noImmichPhotosMessage() : Monitor.NoImagesFoundMessage(this.screensaver.readOnly), true);
                }
                if (this.immich != null && !this.onExit && this.immichTimer == null) {
                    this.immichTimer = new System.Windows.Forms.Timer { Interval = ImmichUpdateMinutes * 60 * 1000 };
                    this.immichTimer.Tick += (s, a) => { if (!this.onExit && !this.backgroundWorker.IsBusy) this.restartBackgroundWorkerImageFolder(); };
                    this.immichTimer.Start();
                }
                this.showProgress();
                //if (this.screensaver.monitors != null) this.screensaver.monitors[0].browser.Document.InvokeScript("dbInfo", new String[] { this.getProgress() });
                //Debug.WriteLine("BackgroundWork done!");
            }
        }

        public void OnExitCleanUp() {
            if (!this.onExit) {
                this.onExit = true;
                this.CancelBackgroundWorker();
                this.immichTimer?.Dispose();
                // Let the update stop between two steps, not in the middle of writing (a moment: its requests are cancelled)
                this.immichIdle.Wait(TimeSpan.FromSeconds(3));
                //this.cancelCompleteEvent.WaitOne();
                this.fileDatabase.storePersistant();
                this.fileDatabase.CloseConnections();
                this.stopExifTool();
            }
        }

        // The legacy app relied on the wrappers' finalizers, which .NET Framework ran on exit and .NET does not
        private void stopExifTool() {
            try {
                if (this.exifToolMain != null) this.exifToolMain.Dispose();
                if (this.exifToolWorker != null) this.exifToolWorker.Dispose();
            } catch (Exception e) {
                Debug.WriteLine("[FileNodes] Stopping exiftool failed: " + e.Message);
            }
        }

    }
}
