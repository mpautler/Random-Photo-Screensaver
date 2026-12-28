using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using System.Windows.Forms;
using System.Drawing;

namespace RPS {
    static class Constants {
        public const int DebugFileLogSize = 10;
        public const string DataFolder = "data";
        public const string RawCacheFolder = "rawCache." + AppSettings.Abbr;
        // From bin\Debug, bin\Debug\net10.0-windows and bin\x86\Debug\net10.0-windows to the project's data folder
        public static readonly string[] devDataFolders = { "../../data", "../../../data", "../../../../data" };
        public const string ConfigHtmlFile = "config.html";
        public const string MonitorHtmlFile = "monitor.html";
        public const string EffectsJsonFile = "js/effects.json";
        
        public const int reloadFilters = 500;
        public const string DbFileName = "store.sqlite";
        public const string MetadataFileName = "meta.sqlite";
        // The same two files when the photos come from Immich
        public const string ImmichDbFileName = "immich-store.sqlite";
        public const string ImmichMetadataFileName = "immich-meta.sqlite";
        public const string PersistantConfigFileName = "settings.sqlite";
        public const string WallpaperFileName = AppSettings.Abbr + "background.bmp";

        public const string ExifToolMetadataOptions = "\n-All\n-Orientation#";

        public const string DownloadFolder = "downloads";

        public const string NoImagesFound = "No images found in folder(s)<br/>or filter didn't return any results.";
        public const string CloseOtherVersions = "<div class='small'>(" + AppSettings.Abbr + " is read only - close all instances of " + AppSettings.Abbr + " including settings windows and restart " + AppSettings.Abbr + ")</div>";
        public const string PressSForSetup = "<p>Press 'S' key to enter setup</p>";

        public enum Orientation {
            Horizontal = 1,
            Mirror_Horizontal = 2,
            Rotate_180 = 3,
            Mirror_Vertical = 4,
            Mirror_Horizontal_Rotate_270_CW = 5,
            Rotate_90_CW = 6,
            Mirror_Horizontal_Rotate_90_CW = 7,
            Rotate_270_CW = 8
        }

        public const string rawFileConvertedExt = ".jpg";

        public static DBTableDefinition FileNodesDefinition = new DBTableDefinition(
            "FileNodes",
            new Dictionary<string, ColumnInfo> {
                {"id",              new ColumnInfo("INTEGER PRIMARY KEY AUTOINCREMENT", true, true) },
                {"path",            new ColumnInfo("TEXT UNIQUE", new FilterInfo("paths", true, FilterInfo.VarType.text), true, true)},
                {"parentpath",      new ColumnInfo("TEXT", new FilterInfo("parent paths", true, FilterInfo.VarType.text), true)},
                {"filename",        new ColumnInfo("TEXT", new FilterInfo("filenames", true, FilterInfo.VarType.text), true)},
                {"created",         new ColumnInfo("DATETIME", new FilterInfo("created date", true, FilterInfo.VarType.date), true)},
                {"modified",        new ColumnInfo("DATETIME", new FilterInfo("modified date", true, FilterInfo.VarType.date), true)},
                {"size",            new ColumnInfo("INTEGER", new FilterInfo("size", true, FilterInfo.VarType.numeral), true)},
                {"metainfoindexed", new ColumnInfo( "INTEGER DEFAULT 0", false, false)},
                // Sequential order by date taken: Metadata.taken, else modified (see SortColumns.DateTaken)
                {SortColumns.DateTaken, new ColumnInfo("TEXT", true, false)}
            }
        );

        /// <summary>Indexes over several columns, for sequential order "Folder, then date taken".</summary>
        public static readonly string[] FileNodesCompositeIndexes = {
            "CREATE INDEX IF NOT EXISTS `FileNodes_parentpath_dateTaken` ON `FileNodes` (`parentpath`, `" + SortColumns.DateTaken + "`)",
        };

       
/*
        public static Dictionary<string, string> FileDatabaseColumns = 

/*
        public const string FileDatabaseColumns = @"
	`id`	            INTEGER PRIMARY KEY AUTOINCREMENT,
	`path`	            TEXT UNIQUE,
	`parentpath`	    TEXT,
	`filename`	        TEXT,
	`created`	        DATETIME,
	`modified`	        DATETIME,
	`size`	            INTEGER,
	`metainfoindexed`   INTEGER DEFAULT 0
        ";*/
/*
        public static string FileDatabaseSQL = @"
PRAGMA page_size=4096;
CREATE TABLE `FileNodes` (" + Constants.DictionaryToSQLColumnDefs(Constants.FileDatabaseColumns) + @"
        );";
        */
        public const string MetadataSQL = @"
PRAGMA page_size=4096;
CREATE TABLE `Metadata` (
	`id`	    INTEGER NOT NULL,
	`all`	    TEXT,
	`width`	    INTEGER,
	`height`    INTEGER,
	`area`	    INTEGER,
	PRIMARY KEY(id)
);
        ";

        public static DBTableDefinition MetadataDefinition = new DBTableDefinition(
            "Metadata",
            new Dictionary<string, ColumnInfo> {
                {"id",              new ColumnInfo("INTEGER PRIMARY KEY", false, false) },
                {"all",             new ColumnInfo("TEXT", new FilterInfo("metadata", true, FilterInfo.VarType.text))},
                {"width",           new ColumnInfo("INTEGER", new FilterInfo("width", true, FilterInfo.VarType.numeral))},
                {"height",          new ColumnInfo("INTEGER", new FilterInfo("height", true, FilterInfo.VarType.numeral))},
                {"area",            new ColumnInfo("INTEGER", new FilterInfo("area", true, FilterInfo.VarType.numeral))},
                // Date taken from the photo or video metadata, 'yyyy-MM-dd HH:mm:ss'; '' if it has none (NULL: not read yet)
                {"taken",           new ColumnInfo("TEXT", new FilterInfo("date taken", true, FilterInfo.VarType.date))},
            }
        );



        public static DBTableDefinition SettingsDefinition = new DBTableDefinition(
            "Setting",
            new Dictionary<string, ColumnInfo> {
                {"id",              new ColumnInfo("INTEGER PRIMARY KEY AUTOINCREMENT") },
                {"key",             new ColumnInfo("TEXT UNIQUE")},
                {"value",           new ColumnInfo("TEXT")},
            }
        );

        public const string SettingsDatabaseSQL = @"
PRAGMA page_size=4096;
CREATE TABLE `Setting` (
	`id`	INTEGER PRIMARY KEY AUTOINCREMENT,
	`key`	TEXT UNIQUE,
	`value`	TEXT
);

CREATE UNIQUE INDEX `keys` ON `Setting` (`key` ASC);
        ";

        public static Rectangle getDesktopBounds() {
            Rectangle r = Screen.AllScreens[0].Bounds;
            for (int i = 1; i < Screen.AllScreens.Length; i++) {
                r = Rectangle.Union(r, Screen.AllScreens[i].Bounds);
            }
            return r;
        }

        public static double ratioFitIntoBounds(Rectangle image, Rectangle boundingBox, bool stretchSmall, bool cover) {
            double rw, rh;
            rw = (double)boundingBox.Width / (double)image.Width;
            rh = (double)boundingBox.Height / (double)image.Height;
            if (!stretchSmall && rw > 1 && rh > 1) {
                return 1;
            } else {
                if (cover) {
                    if ((double)boundingBox.Width / (double)boundingBox.Height < (double)image.Width / (double)image.Height) {
                        return rh;
                    } else {
                        return rw;
                    }
                } else {
                    if (rw < rh) {
                        return rw;
                    } else {
                        return rh;
                    }
                }
            }
        }

        public static Rectangle FitIntoBounds(Rectangle image, Rectangle boundingBox, bool stretchSmall, bool cover) {
/*            Rectangle r = boundingBox;
            try {
                double ratio = Constants.ratioFitIntoBounds(image, boundingBox, stretchSmall, cover);
                r.Width = (int)Math.Round((double)image.Width * ratio);
                r.Height = (int)Math.Round((double)image.Height * ratio);
                r.X = boundingBox.X + (int)(boundingBox.Width - r.Width) / 2;
                r.Y = boundingBox.Y + (int)(boundingBox.Height - r.Height) / 2;
            } catch (Exception ex) {
                r = boundingBox;
            }
            return r;
*/
            Rectangle r = boundingBox;
            double rw, rh;
            rw = (double)boundingBox.Width / (double)image.Width;
            rh = (double)boundingBox.Height / (double)image.Height;
            if (!stretchSmall && rw > 1 && rh > 1) {
                r.Width = image.Width;
                r.Height = image.Height;
            } else {
                if (cover) {
                    if ((double)boundingBox.Width / (double)boundingBox.Height < (double)image.Width / (double)image.Height) {                        
                        r.Width = (int)Math.Round((double)image.Width * rh);
                        r.Height = (int)Math.Round((double)image.Height * rh);
                    } else {
                        r.Width = (int)Math.Round((double)image.Width * rw);
                        r.Height = (int)Math.Round((double)image.Height * rw);
                    }
                } else {
                    if (rw < rh) {
                        r.Width = (int)Math.Round((double)image.Width * rw);
                        r.Height = (int)Math.Round((double)image.Height * rw);
                    } else {
                        r.Width = (int)Math.Round((double)image.Width * rh);
                        r.Height = (int)Math.Round((double)image.Height * rh);
                    }
                }
            }
            r.X = boundingBox.X + (int)(boundingBox.Width - r.Width) / 2;
            r.Y = boundingBox.Y + (int)(boundingBox.Height - r.Height) / 2;
            return r;
 
        }


        /**
         * path: should contain full path and filename
         **/
        public static bool requireFile(string path) {
            return Constants.requireFile(path, true);
        }

        public static bool requireFile(string path, bool exitOnNotFound) {
            if (!File.Exists(path)) {
                string filename = Path.GetFileName(path);
                MessageBox.Show("I tried looking in:\r\n" + path, "'" + filename + "' not found");
                if (exitOnNotFound) {
                    Environment.Exit(0);
                }
                return false;
            }
            return true;
        }

        public static string getUpdateFolder() {
            return Path.Combine(Constants.getLocalAppDataFolder(), Constants.DownloadFolder);
        }

        /// <summary>
        /// RPS_DATA_FOLDER: keep the settings, databases, logs and caches in this one folder instead of AppData and
        /// ProgramData. The end-to-end tests run the program this way so they never touch the real settings.
        /// </summary>
        public static string DataFolderOverride {
            get {
                string folder = Environment.GetEnvironmentVariable("RPS_DATA_FOLDER");
                return string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
            }
        }

        /// <summary>Folder for files kept per user (caches, WebView2 data); the data folder override if set.</summary>
        public static string getUserCacheFolder(string name) {
            if (DataFolderOverride != null) return Path.Combine(DataFolderOverride, name);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RandomPhotoScreensaver", name);
        }

        public static string getLocalAppDataFolder() {
            if (DataFolderOverride != null) return DataFolderOverride;
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppSettings.Name
            );
        }

        public static string getProgramDataFolder() {
            if (DataFolderOverride != null) return DataFolderOverride;
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                AppSettings.Name
            );
        }

        public static string selectProgramAppDataFolder(string filename) {
            /**
             * 1. If filename exists in user folder (C:\Users\[user name]\AppData\Local\[Random Photo Screensaver]\filename) return full path
             * 2. Otherwise return full path to program data folder (C:\ProgramData\[Random Photo Screensaver]\filename)
             **/
            //Console.WriteLine("findOrInitInDataFolder: " + filename);
            string fullPath;

            fullPath = Path.Combine(Constants.getLocalAppDataFolder(), filename);

            /* 1 */
            if (!File.Exists(fullPath)) {
                /* 2 */
                fullPath = Path.Combine(Constants.getProgramDataFolder(), filename);
            }
            return fullPath;
        }

        public static string getDataFolder(string filename) {
            /**
             * 1. development folder (the project's data folder, for builds run from bin\...)
             * 2. executable folder: the pages that ship with this version
             * 3. user folder (C:\Users\[user name]\AppData\Local\[Random Photo Screensaver])
             * 4. program data folder (C:\ProgramData\[Random Photo Screensaver])
             * The original version looked in 3 and 4 before 2, and its installer put the pages in 4. After an upgrade
             * that folder still holds the old version's pages, so the executable folder must come first.
             **/
            List<string> candidates = new List<string>();
            foreach (string dev in Constants.devDataFolders) {
                string devFolder = Path.GetFullPath(Path.Combine(Application.StartupPath, dev));
                // Only the project's own data folder; an installed copy must not pick up an unrelated folder
                if (File.Exists(Path.Combine(devFolder, "..", "RPS 5.csproj"))) candidates.Add(Path.Combine(devFolder, filename));
            }
            candidates.Add(Path.Combine(Application.StartupPath, Constants.DataFolder, filename));
            candidates.Add(Path.Combine(Constants.getLocalAppDataFolder(), Constants.DataFolder, filename));
            candidates.Add(Path.Combine(Constants.getProgramDataFolder(), Constants.DataFolder, filename));
            foreach (string candidate in candidates) {
                if (File.Exists(candidate)) return candidate;
            }
            string fallback = Path.Combine(Application.StartupPath, Constants.DataFolder, filename);
            requireFile(fallback);
            return fallback;
        }

        public const string CustomMonitorCssFile = "custom.monitor.css";

        /// <summary>
        /// The user's own monitor stylesheet (css\custom.monitor.css), or null if there is none. The original version
        /// loaded it from its data folder, which its installer put in C:\ProgramData; the user folder and the install
        /// folder are checked as well. (_custom.monitor.css is only the sample to copy from and is not loaded.)
        /// </summary>
        public static string findCustomMonitorCss() {
            string[] dataFolders = {
                Path.Combine(Constants.getLocalAppDataFolder(), Constants.DataFolder),
                Path.Combine(Constants.getProgramDataFolder(), Constants.DataFolder),
                Path.Combine(Application.StartupPath, Constants.DataFolder),
            };
            foreach (string folder in dataFolders) {
                string path = Path.Combine(folder, "css", CustomMonitorCssFile);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>
        /// This version of RPS: RPS5's file version (AssemblyFileVersion). Read from the assembly itself, not
        /// Application.ProductVersion, which belongs to whichever executable is running (e.g. a test host).
        /// </summary>
        public static readonly Version AppVersion = ReadAppVersion();

        private static Version ReadAppVersion() {
            var attribute = (System.Reflection.AssemblyFileVersionAttribute)Attribute.GetCustomAttribute(
                typeof(Constants).Assembly, typeof(System.Reflection.AssemblyFileVersionAttribute));
            return attribute != null && Version.TryParse(attribute.Version, out Version version) ? version : new Version(0, 0, 0, 0);
        }

        public static string getNiceVersion() {
            Version version = AppVersion;
            if (version.Revision == 0) {
                if (version.Build == 0) return new Version(version.Major, version.Minor).ToString();
                else return new Version(version.Major, version.Minor, version.Build).ToString();
            } else return version.ToString();
        }

/*         	
1 = Horizontal (normal)
2 = Mirror horizontal
3 = Rotate 180
4 = Mirror vertical
5 = Mirror horizontal and rotate 270 CW
6 = Rotate 90 CW
7 = Mirror horizontal and rotate 90 CW
8 = Rotate 270 CW
    */
    }
}
