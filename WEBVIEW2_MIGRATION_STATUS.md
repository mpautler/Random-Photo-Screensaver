# WebView2 Migration Status

## ✅ Completed Phases

### Phase 1: Project Setup & Testing Infrastructure
- ✅ Added Microsoft.Web.WebView2 v1.0.3967.48 NuGet package
- ✅ Created RPS.Tests project with xUnit framework
- ✅ Set up test infrastructure (4/4 tests passing)
- ✅ Updated README with WebView2 system requirements
- ✅ Updated architecture diagram to reflect WebView2

### Phase 2: Core WebView2 Integration - Config Form
- ✅ Created WebView2Helper.cs (async helper methods)
- ✅ Created WebView2SyncWrapper.cs (synchronous compatibility layer)
- ✅ Created WebView2Compatibility.cs (element wrappers)
- ✅ Created ConfigHostObject.cs (COM-visible host object for JavaScript interop)
- ✅ Updated Config.Designer.cs (WebBrowser → WebView2 controls)
- ✅ Updated Config.cs to use WebView2 via synchronous wrappers
- ✅ Replaced all browser.Document operations with WebView2 equivalents
- ✅ Added Config_Load async initialization with virtual host mapping
- ✅ Updated WebView_NavigationCompleted event handler
- ✅ Updated RPS.cs to work with WebView2
- ✅ Fixed WebView2 initialization deadlock with async/await pattern
- ✅ Added wildcard pattern to copy entire data folder structure to output
- ✅ **Build successful, Config mode tested and working**

### Phase 3: Monitor Form Migration
- ✅ Updated Monitor.Designer.cs (WebBrowser → WebView2 control)
- ✅ Created WebView2SyncWrapper for Monitor browser field
- ✅ Added Monitor_Load async initialization with virtual host mapping
- ✅ Replaced WebView_NavigationCompleted handler (was DocumentCompleted)
- ✅ Replaced all browser.Document.InvokeScript calls with browser.InvokeScript
- ✅ Updated RPS.cs Monitor initialization code
- ✅ Removed browser.PreviewKeyDown event handlers (WebView2 handles differently)
- ✅ **Build successful**

### Phase 4: Remove IE-Specific Code
- ✅ Removed `<meta http-equiv="X-UA-Compatible">` from HTML files
- ✅ Removed versionIE display from config.html
- ✅ Removed lowIEWarning div from config.html
- ✅ Removed checkBrowserVersionOk() method from RPS.cs
- ✅ Updated JavaScript feature detection (window.external → window.chrome.webview.hostObjects)
- ✅ Removed polyfill.js script reference (Chromium has native support)
- ✅ Updated comments to reference WebView2 instead of IE
- ✅ **Build successful**

### Phase 5: SQLite Dependency & Database Loading Fixes
- ✅ Resolved DllNotFoundException for 'e_sqlite3'
  - Removed conflicting System.Data.SQLite 2.0.3 package
  - Kept System.Data.SQLite.Core 1.0.119 and Stub.System.Data.SQLite.Core.NetStandard 1.0.119
  - Added custom MSBuild target to copy SQLite.Interop.dll to output
  - Set platform target to x86 for consistent architecture
- ✅ Fixed InvalidCastException in Config.loadPersistantConfig()
  - Added NULL checking for database values
  - Added type-safe value reading with fallback to generic object type
  - Added logging for non-string value types
- ✅ Fixed KeyNotFoundException in screensaver mode
  - Config form was never shown in non-config modes, so config never loaded
  - Modified Screensaver constructor to load config directly for screensaver/preview/wallpaper modes
  - Config now loads before any settings access, regardless of mode
- ✅ Fixed InvalidOperationException - WebView2 navigation before initialization
  - Added browser initialization checks before calling browser methods
  - `loadPersistantConfig()` only calls `InvokeScript` when browser is initialized
  - `setPersistant()` only updates DOM when browser is initialized
  - The update check no longer uses a WebView (see "Update check" below), so it runs in every mode except preview
  - Config can now load and save settings without requiring WebView2 (screensaver mode)
- ✅ Fixed screensaver mode initialization flow
  - `initializeMonitors()` was waiting for browser to load config.html, which never happens in screensaver mode
  - Updated condition to accept either browser-loaded config OR directly-loaded config
  - Added explicit `initializeMonitors()` call in Screensaver constructor for non-config modes
  - Monitors now properly created and displayed in screensaver/preview/slideshow modes
- ✅ Fixed COM visibility issue with Monitor forms
  - Removed `[ComVisible(true)]` from Monitor class (.NET Core/10 forms are not COM visible)
  - Created `MonitorHostObject` class as dedicated COM-visible wrapper
  - Updated `Monitor_Load` to use host object instead of passing form directly
  - Follows same pattern as `ConfigHostObject` for consistency
- ✅ **Build successful, tests passing (4/4)**
- ✅ **Config mode (`/c`) working**
- ✅ **Screensaver mode (`/s`) should now fully initialize with WebView2 monitors**
- ✅ Created diagnostic tools (rebuild-clean.ps1, diagnose-database.ps1)

## 🚧 Remaining Work

### Testing & Validation (High Priority)

1. **Config Form Runtime Testing**
   - ✅ Form loads correctly with styling
   - ✅ Virtual host mapping works
   - ⚠️ Test all tabs function correctly
   - ⚠️ Test settings save/load operations
   - ⚠️ Test JavaScript → C# host object calls
   - ⚠️ Test C# → JavaScript InvokeScript calls
   - ⚠️ Test folder tree operations
   - ⚠️ Test all dialogs and user interactions

2. **Monitor Form Runtime Testing**
   - ⚠️ Test screensaver mode (full screen on all monitors)
   - ⚠️ Test preview mode (small window)
   - ⚠️ Test slideshow mode
   - ⚠️ Test image display and transitions
   - ⚠️ Test keyboard shortcuts
   - ⚠️ Test multi-monitor support
   - ⚠️ Test metadata display
   - ⚠️ Test image rotation and effects

3. **Integration Testing**
   - ⚠️ Test all command-line modes (`/c`, `/s`, `/p`, `/t`, `/w`)
   - ⚠️ Test settings persistence
   - ✅ Test update checking (see "Update check" below)
   - ⚠️ Test wallpaper setting
   - ⚠️ Test filter operations

### CSS Cleanup

Done 2026-12-04 (see "IE leftovers" in the summary).

## 📋 Known Issues & Technical Debt

1. **Keyboard Event Handling**
   - WebView2 handles keyboard events differently than WebBrowser
   - PreviewKeyDown events on browser control are now commented out
   - Keyboard shortcuts may need JavaScript-side handling verification

2. **Async/Await Pattern**
   - Current implementation uses synchronous wrappers (`.GetAwaiter().GetResult()`)
   - Future refactoring should gradually convert to proper async/await
   - Monitor.cs and Config.cs Load events are now async void (acceptable for event handlers)

3. **Virtual Host Mapping**
   - Using `https://rps.local/` as virtual host for local file access
   - This is more secure than `file://` protocol
   - Ensure all relative paths in HTML/CSS/JS work correctly

4. **COM Interop**
   - Created separate ConfigHostObject class for JavaScript interop
   - WinForms controls cannot be directly exposed as COM objects
   - Monitor.cs may need similar pattern if JavaScript calls are required

## 🎯 Next Steps

1. **Immediate**: Test config mode (`/c`) thoroughly
   - Verify all UI interactions work
   - Test settings save/load
   - Verify JavaScript-C# bridge works

2. **Short-term**: Test screensaver mode (`/s`)
   - Verify Monitor forms display correctly
   - Test image slideshow functionality
   - Verify multi-monitor support

3. **Medium-term**: Run full integration tests
   - Test all command-line modes
   - Test edge cases and error handling
   - Performance testing

4. ~~**Optional**: CSS cleanup~~ (done 2026-12-04)

## 📝 Summary

**Migration Status**: Migrated and working end-to-end in all modes, including a second PC with photos on a mapped
NAS drive.

**Previous blocker, fixed but not yet confirmed in the real screensaver (see `docs/troubleshooting/MONITOR_DISPLAY_DEBUG.md`)**:
- In screensaver mode the Monitor window opened, but `#Loading#` / `#debug#` placeholders stayed visible and
  no photos were shown. The cause was not JavaScript: the Monitor's UI thread deadlocked on its first
  synchronous WebView2 call (proven by `RPS.Tests/Runtime/WebView2SyncWrapperTests`).
- Fixed by (1) `WebView2SyncWrapper` processing UI messages while it waits and (2) running the page setup via
  `BeginInvoke` after `NavigationCompleted` returns, plus `monitor.js` now detecting the host object directly.
- **Verified 2026-12-04 on a 2-monitor PC** (dev build, real settings):
  - `/s`: photos, blurred backgrounds, filename, clock and index progress on both monitors; placeholders cleared;
    exits on mouse move and on Escape; saving on exit keeps existing settings (only history changes).
  - `/c`: settings load (e.g. timeout, update option, version); folder tree and transitions tree populate.
- Fixed during that run:
  - Dev builds served stale page files from `C:\ProgramData\Random Photo Screensaver\data`: `getDataFolder`
    now also finds the project `data` folder from the SDK output path (`bin\Debug\net10.0-windows`).
  - `window.external` used WebView2's async proxy (returns Promises), so `JSON.parse(window.external...)`
    failed and the folder tree stayed empty. It now uses the synchronous proxy, installed before page scripts.
    Host methods that update a page are deferred (`BeginInvoke`); Save passes the page's filters from JS.
  - No exit on mouse/keyboard: input goes to WebView2's window. Monitor pages now forward keydown/mousemove/
    mouseup to C# (`WebMessageReceived` → `Screensaver.KeyDownFromPage/MouseMove/MouseClickFromPage`).
  - `InvokeScript` returned JSON-encoded strings (now decoded, like the legacy control).
  - Exiting the screensaver saved `filters` as empty (settings page not loaded in `/s`); now kept.
- **Verified 2026-12-04, second pass:**
  - `/p` (in a stand-in for the Screen Saver Settings preview box): a photo is shown at the box size with the
    `preview` body class; RPS exits when the box's window closes.
  - Shortcut keys in `/s`: Right/Left (next/previous), Up/Down (offset), P (pause), F (filename), M (metadata),
    I (identify), 0/2 (select monitor), T (clock none → current → elapsed → none), S (settings), Escape.
  - `/c`: `Save!!` saves an edited setting (timeout 10 → 11 → 10), and reports "Settings saved".
- Fixed during that pass:
  - Settings never reached the settings page: `/c` showed config.html's defaults, not the saved settings (e.g. an
    empty folder list). The legacy `loadPersistantConfig` copied each setting into its control, took the page's
    default for settings never saved, set the body classes (`config`, `multi`, ...) and called
    `persistantConfigLoaded`; that is now `Config.applyPersistantToPage` (one script, `ApplySettingsToPageScript`).
  - Element wrapper vs. legacy `HtmlElement`: `GetElementById` returned an object for missing elements (so
    `setDomValue` crashed on exit after pressing S in `/s`, and RPS kept running); `TagName`/`OuterHtml`/`InnerText`
    read attributes instead of properties (always null); `GetAttribute` returned null instead of `""`; setting
    `checked`/`value` only changed the initial HTML attribute.
  - Escape did nothing in the settings window: its keys are now forwarded too (`WebView2Helper.KeyForwardingScript`).
  - Monitors whose settings were never saved (e.g. a second monitor added later) failed to read their settings in
    `/s` (clock stayed on, T did nothing); `Config.addMonitorDefaults` adds config.html's per-monitor defaults.
- **Verified 2026-12-04, shortcuts that change photos** (on generated test JPEGs, with the settings and library
  databases snapshotted and restored afterwards):
  - `]` `+` `[` rotate: the page turns the photo, and the EXIF Orientation is written (1 → 6 → 8 → 3), after a
    `.bak` copy of the original.
  - Ctrl+3 / Ctrl+0: Rating 3 / RatingPercent 50, then 0 / 0 (with `.bak`); the page shows "Star rating set to".
  - H: sets the Hidden attribute and removes the photo from the library; H again clears it.
  - F2: the Rename box renames the file.
  - Delete: after "Confirm File Delete" → Yes, the file goes to the Recycle Bin.
  - No migration bugs found. Two behaviours are the same in the original: rotating or rating resumes a paused
    slideshow (`Monitor.startTimer` clears `paused`), and `DoWorkDeleteFile` uses its retry counter as a monitor index.
- **Verified 2026-12-04, remaining shortcuts and wallpaper** (the desktop wallpaper was saved and restored):
  - C / Ctrl+C: photo path / path and metadata copied to the clipboard.
  - E: Explorer opens with the photo selected (the temporary scheduled task is removed).
  - `/w` and W: wallpaper generated (photo over a faded copy, file name in the corner) and set.
  - Fixed: `/w` never did anything and never exited. The legacy app generated the wallpaper when the hidden settings
    page loaded, and that page is no longer loaded outside Config mode; `Main` now does it directly.
  - Fixed: two `getPersistant("mouseSensitivity") == "none"` checks compared object references (always false; same
    in the original), so the update message never said "Click to install now".
- **Update check (2026-12-04)** now reads this fork's GitHub Releases over HTTPS (`UpdateChecker.cs`) instead of the
  original project's page over HTTP in a hidden WebView. Installers are only downloaded and run when the release gives
  their SHA-256 (GitHub's asset digest, or a `<installer>.sha256` / `SHA256SUMS` asset); otherwise the update
  message links to the release page. Verified in `/s`:
  - U: "Checking for updates." then "All up to date (5.0.0.0)" (the fork has no releases yet). Before, it never answered.
  - With the repository temporarily set to one that has releases: the automatic check after 10 s showed
    "Update available" with a link to the release page, and Ctrl+U saved the ignored version.
  - `/c` opens with only the settings page (no hidden update-check page) and closes on Escape.
  - Download and checksum mismatch are covered by unit tests against a local HTTP server; no installer was run.
- **Fixed 2026-12-04: exiftool processes outlived RPS.** The legacy code stopped them from the wrappers' finalizers,
  which .NET Framework runs at exit and .NET does not. `FileNodes.OnExitCleanUp` now stops both, and a job object
  (`KillOnExitJob.cs`) ends them if RPS is killed. Verified in `/s`: none left after Escape or after a forced kill.
- Dependency review and updates: `docs/DEPENDENCY_REVIEW.md`.
- **IE leftovers removed (2026-12-04):**
  - `.avi`/`.wmv` were played through the Windows Media Player ActiveX control, and `<video>` errors fell back to it,
    so in WebView2 those videos (and `.mpg`) showed a blank slide for the whole interval. The ActiveX path is gone;
    media the browser can't decode (also JPEG XR `.wmp` images) is reported by `monitor.js` (`jsMediaFailed`) and
    skipped with a "format not supported" message, at most 10 in a row between normal slide changes.
  - Extension lists match what WebView2 shows (`MediaFormats.cs`, documented in `readme.md` "Supported formats"):
    default images `.jpg .jpeg .png .gif .bmp .webp .avif .svg`, videos `.mp4 .m4v .mov .webm .ogv`. Saved lists
    still at an earlier default (e.g. RPS 4's `.avi .wmv .mov .mp4 .mpeg .mpg`) are upgraded when settings load;
    lists the user changed are kept, and the Media tab warns about extensions in them that can't be shown.
  - Extension matching is by whole extension (`MediaFormats.HasExtension`). The legacy substring test also matched
    partial extensions, e.g. `.tif` against `.tiff` or `.mp` against `.mp4`.
  - The wallpaper (`/w`) only picks photos System.Drawing reads; `.webp`/`.avif`/`.svg` gave an error before.
  - The "Use GPU rendering for IE" option wrote IE's `FEATURE_GPU_RENDERING` registry key, which WebView2 ignores
    (it always uses the GPU); removed.
  - Removed the IE8 notes/classes, the "update to Internet Explorer 8" alert, `progid:` CSS filters, the unused
    `polyfill.js`, and an uncalled `saveFilter()` that referred to a host method that never existed (the Save
    filter button saves through the page and the normal settings save).
- **Random order and history (2026-12-05):** `RandomOrder.cs`.
  - Filtered list (`Filter` temp table) keeps the index columns and width/height/area, not the metadata text, and is
    indexed (id and sort columns). 130k files: per slide ~1 ms (was ~1.2 s: 723 ms random pick + 467 ms row lookup);
    rebuilding 1.4 s (was 2.6 s). Random picks by position with a cached count (~1 ms; `ORDER BY RANDOM()` was 16 ms).
  - Random picks avoid photos in the recent history of any monitor, including remembered history (window: all
    remembered showings, at most half the photos). "Show every photo once before repeating" (`randomEveryPhotoOnce`)
    deals a shuffled deck; shown ids are kept in `store.sqlite` table `Shown`, so a round continues after a restart.
  - Previous/Next skip history entries that can't be shown now (deleted, re-indexed, outside the filter; they showed
    the first photo before). Entries are skipped, not removed, so they come back when the filter is off; with nothing
    showable before, Previous stays on the current photo. The remembered history is the newest entries, not those up
    to the current position. "Remember last" default 10 -> 1,000
    (saved settings still at 10 are raised).
  - Verified in `/s` on 20 test photos: all 20 once across a restart then "All 20 ... starting over"; with the option
    off, 11 slides without a repeat; Previous steps back correctly. Keyboard check: Left back through remembered
    history skips a re-indexed entry and stops at the oldest with "You've reached the first image"; Right retraces
    it, then deals only photos not yet shown this round; Up/Down offset returns to the same photo; with a filter,
    every slide stays inside it and out-of-filter history is skipped but kept.
- **Quick filters and date taken (2026-12-05):** `MetadataDates.cs`.
  - `Metadata.taken` (date taken: DateTimeOriginal, else CreateDate, MediaCreateDate, TrackCreateDate; `''` if none,
    e.g. cameras without a clock writing 0000:00:00) is stored when metadata is read. Metadata read by an earlier
    version is filled in from the stored text at the start of the background metadata pass, in batches of 1,000,
    without running ExifTool again. 130k files with ~5 KB metadata each: 25 s once, plus 1 s for index
    `Metadata_id_taken` (id, taken), which makes the year counts 0.25 s (1.1 s reading the metadata rows).
  - `DBConnector` adds a missing column with `ALTER TABLE ADD COLUMN`; it used to drop and recreate the table (losing
    every row). The table is still recreated if it doesn't exist or the column can't be added. Characterization
    baseline `DBConnector.missingColumn/afterOpen` changed from rows=0 to rows=1 accordingly.
  - Filters tab: Years multi-select drop-down (years in the library with counts, `jsGetYearCounts`; read-only from
    the database files when the settings open without the screensaver) and 12 month checkboxes, each with a "Hide
    selected ... instead" switch. Saved as `quickFilterYears`, `quickFilterMonths` ("2019,2020", "06,07") and
    `quickFilterYearsHide`/`quickFilterMonthsHide`. `jsQuickFilterSql` builds the SQL on
    `COALESCE(NULLIF(taken,''), modified)`: OR within a group, AND across groups and with the custom lines.
    A change turns "Use filters" on and applies straight away.
  - Fixed: date lines in custom filters compared the text date with an unquoted number (`created > 2015-01-01` is
    `> 2013`, matching everything); they now compare the year/month/day prefix as text. Unticking "Use filters" now
    clears the filter (the handler tested a property jQuery objects don't have, so it always re-applied).
  - Filter list build with a year + month filter on 130k files: 1.0 s (width filter for comparison: 1.3 s).
  - Verified: indexing stores date taken (EXIF and none); a database without the column is backfilled with the same
    values and gets the index; the drop-down lists 2021 (2), 2020 (1), 2019 (2), 2018 (1); selections save and come
    back on reopening; `/s` with years 2019 shows only the 2019 photos (date taken 2019, or no date taken and
    modified 2019, not a photo taken 2020 but modified 2019), and with June only the June photos.
- **Crash on large videos (2026-12-05):** `PhotoServer` answered a video's `Range: bytes=0-` with the whole rest of
  the file; WebView2 keeps the response in RPS's 32-bit process, so a large video ran it out of memory (reproduced: a
  1.2 GB video, 17 MB -> 407 MB in 6 s, then exit 0xE0000008, Chromium's out-of-memory code; on the test PC this
  showed as a black screen and `SEHException` with no stack trace in crash.log). Range responses are now at most 4 MB
  (`MaxRangeBytes`); the player asks for the rest. Verified: 2.5 GB video, RPS stays at 23 MB; a 70 MB 12 s video
  plays to the end (about 17 pieces) and loops. crash.log entries now name the file each monitor was showing.
  The `NullReferenceException` entries in `onPageLoaded` (12/4, 6:24-6:46 PM) predate the early-preview-close fix.
- **Settings never saved, outside `/c` (2026-12-05):** `PageDefaults.cs`. The legacy app loaded config.html hidden in
  every mode, so a setting never saved got its page default in `/s` too. Without the page, reading such a setting threw
  `KeyNotFoundException` (caught and logged), so the action silently did nothing; reported: Delete did nothing on a
  PC whose settings had no `deleteKey`. `loadPersistantConfig` now adds config.html's defaults (read from the file,
  same rules as `ApplySettingsToPageScript`) in every mode. Checked against the defaults the browser computes from the
  same page: all 94 match (two radio groups mark several options checked; the last wins, as in the browser).
- **Soft delete (2026-12-05):** `Retirer.cs`. Delete key options: `deleteAction` = `recycle` (Recycle Bin, as before) or
  `retire` (move into `retireZipName`, default `_retired.zip`, in the file's folder); `deleteKeyConfirmation` is now
  honoured (it was ignored, also in the original). Retiring runs on a background queue, one file at a time:
  check the folder can be written (test file), write a new zip next to the old one (old entries copied, then the file,
  hashed while copied), read it back and compare the entry (count, length, SHA-256), swap it in (`File.Replace`, or
  rename-aside fallback for shares without it), then delete the original and remove it from the index. The old zip is
  never changed in place; a failure leaves both as they were and is shown on the monitor. Exit waits up to 10 s for a
  retire in progress. Also fixed: the Recycle Bin worker used its retry count as the monitor number.
  Verified in `/s`: two photos retired (zip entries same size, files and index rows gone, messages shown); with write
  permission denied the photo stays and "No permission to change files in ..." is shown; "Confirm Soft Delete" with
  the confirm option on. 16 tests (damaged zip, locked file, original that can't be removed, denied folder, queue).
  Each retire rewrites the folder's zip, so retiring into a zip that already holds many large videos takes longer.
- **Still to check:** `/c` with two monitors after the settings-page fix (the second pass ran on one display), and
  preview inside the real Screen Saver Settings dialog.

**What Works**:
- ✅ Build compiles; tests pass (4/4 smoke tests)
- ✅ Config form (`/c`) loads with proper styling via `https://rps.local/` virtual host
- ✅ Settings load in all modes (including `/s` without showing Config)
- ✅ Monitor windows open and WebView2 initializes (MonitorHostObject fixes the COM error)

**Known gaps**:
- ⚠️ Preview mode (`/p`) tested with a stand-in window, not inside the real Screen Saver Settings dialog
- ⚠️ Settings page still loads/saves through the waiting (message-pumping) wrapper; slideshow calls no longer wait
- ⚠️ WebView2 Runtime missing → error message untested

## 🔗 Related Documentation

- Troubleshooting notes: `docs/troubleshooting/`
- Diagnostic scripts: `tools/rebuild-clean.ps1`, `tools/diagnose-database.ps1` (run from repo root)
- WebView2 docs: https://learn.microsoft.com/microsoft-edge/webview2/
- Host objects: https://learn.microsoft.com/microsoft-edge/webview2/how-to/hostobject

---

**Branch**: fix/webview2-runtime
