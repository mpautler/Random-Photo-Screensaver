# Dependency and update review (2026-12-04)

Snapshot of what the .NET 10 / WebView2 build depends on, what was updated, and what is worth doing next.
`dotnet list package --vulnerable --include-transitive` reports no vulnerable NuGet packages.

## Applied

| Change | Why |
|---|---|
| Microsoft.Web.WebView2 1.0.3967.48 → 1.0.4370.26 | Latest SDK; app and tests pass, `/s` and `/c` smoke-tested |
| System.Management 10.0.8 → 10.0.15 | Latest .NET 10 servicing patch |
| Removed System.Drawing.Common and System.Configuration.ConfigurationManager package references | Both ship with the Windows Desktop runtime (`UseWindowsForms`); the build's NU1510 warning said so |
| Update check: this fork's GitHub Releases over HTTPS with `HttpClient` (`UpdateChecker.cs`) | Replaced the check of the original project's page over HTTP (which offered the original's installer, checked by MD5 from the same page). Installers run only if their SHA-256 matches; `WebClient` and the hidden update-check WebView are gone, so U answers in `/s` again |
| Removed WPF (`UseWPF=false`) and non-English satellite resources | No WPF is used; the WebView2 package's WPF control reference is dropped by a build target, which also ends the WindowsBase conflict (MSB3277). Takes about 60 MB out of the self-contained install |

Stay on .NET 10: it is the LTS release (supported until November 2028); .NET 11 is a shorter-term release.

## Recommended, in priority order

### 1. Update check and self-update (done)
Replaced (see the Applied table). To publish an update for the fork, create a GitHub release whose tag is the version
(`v5.1.0`) and attach the installer (`.msi` preferred, else `.exe`). GitHub records a SHA-256 digest for each
uploaded asset, which the app checks before running the installer; a `<installer>.sha256` or `SHA256SUMS` asset
also works. Tags with a suffix (`v5.2.0-beta.1`) or marked as prerelease are only offered with the "beta and release
candidate" setting.

The digest guards against a corrupted or tampered download, not against someone with write access to the repository.
Signing the installer (Authenticode) and checking the signature before running it would cover that; it needs a
code-signing certificate.
### 2. ExifTool 9.72 (2014) → 13.65 (done)
The build downloads the Windows 32-bit release from exiftool.org's SourceForge mirror on first build, checks it
against the SHA-256 published at https://exiftool.org/checksums.txt, and caches it in `RPS 5\vendor\exiftool-<version>`
(git-ignored); it is copied to `vendor\` in the build and publish output. The app still runs `.\vendor\exiftool.exe`,
so the stored "Location of ExifTool" setting keeps working. To update, change `ExifToolVersion` and `ExifToolSha256`
in `RPS 5.csproj`. The release is a launcher plus a portable Perl (`exiftool_files`, 510 files, 34 MB) instead of
one self-extracting exe.

Output with the app's arguments was compared on a camera JPEG: same tag names and date format, 40 more tags, one tag
gone (`FlashActivity`, not used by the app). Verified in `/s`: camera metadata shown, rotate writes the orientation
(with a `.bak` copy), Ctrl+3 / Ctrl+0 write and clear the rating, no exiftool process left after exit.
Related (fixed): exiftool processes kept running after RPS5 exited. The legacy code relied on the wrappers'
finalizers, which .NET Framework runs at exit and .NET does not. RPS5 now stops both wrappers on exit, and puts the
exiftool processes in a Windows Job Object so they also end when RPS5 is killed.

### 3. JavaScript libraries in `data/vendor` (done)

| Library | Was | Now | Notes |
|---|---|---|---|
| jQuery | 1.11.1 | 3.7.1 | Fixes CVE-2015-9251, CVE-2019-11358, CVE-2020-11022/11023. jQuery 4 drops APIs Fancytree 2.38 still uses; 3.7 still gets security fixes |
| jQuery UI | 1.11.1 | 1.14.2 | Same ui-lightness theme; fixes CVE-2021-41182/41183/41184 |
| Fancytree | 2.7.0 | 2.38.5 | Only the core, filter and menu modules and the win7 skin are kept (demos and sources removed) |
| moment.js | 2.8.3 | 2.31.0 | Fixes CVE-2022-31129 |
| Spectrum colour picker | 1.5.1 | spectrum-colorpicker2 2.0.10 | Maintained fork, same API; options set to keep the old look |

Taken from the npm registry (`npm pack`, no install scripts). Changes needed in the app's own scripts:
`.attr("checked"/"disabled", …)` → `.prop` (jQuery 3's `attr(…, false)` no longer changes a control the user
has touched), `$.isFunction` and `fancytree("getTree")` replaced, and `config.css` overrides to keep the old
button colour and colour-swatch size. Verified on the settings page (all 11 tabs against screenshots of the old
version, folder and transitions trees, colour picker, spinners) and in `/s` (photos, clock, update message
effects); with jquery-migrate loaded the only notices are deprecated event shorthands (`.click(fn)`, `.bind`),
which still work in jQuery 3 and 4.

Also fixed: "Search settings" threw an error, because it called `String.prototype.contains`, which came from the
IE polyfill that is no longer loaded.

Still bundled from 2014: `jquery.highlight-4.js` (loaded but unused) and `jquery.waitforimages.min.js` (works).
### 4. Test packages (done)
`xunit` 2.9.3 → `xunit.v3` 4.0.4, with `xunit.runner.visualstudio` 4.0.2, `Microsoft.NET.Test.Sdk` 18.12.0 and
`coverlet.collector` 10.1.1. xunit v3 runs on Microsoft.Testing.Platform: `global.json` opts `dotnet test` into it
(required by the .NET 10 SDK), so tests run with `dotnet test --project RPS.Tests\RPS.Tests.csproj`. The upgrade showed the app read its version from `Application.ProductVersion` (the running executable's, e.g. a test host's);
`Constants.AppVersion` now reads RPS5's own file version.

### 5. SQLite access: System.Data.SQLite → Microsoft.Data.Sqlite 10.0.15 (done)
Replaced `System.Data.SQLite.Core` 1.0.119, `Stub.System.Data.SQLite.Core.NetStandard` and the custom target that
copied the x86 `SQLite.Interop.dll`. The native library (`e_sqlite3.dll`) now comes from the package for every
architecture, so x86 is no longer required by SQLite (the app stays x86 for now). Publishing with `-r win-x86` keeps
only the x86 native library; a plain build copies all of them to `runtimes\`.

The two libraries differ in ways that matter for existing databases. `SqliteCompat` (in `DBConnector.cs`) covers them:
- Microsoft.Data.Sqlite reports values by storage class; System.Data.SQLite typed columns by their declared type.
  `SqliteCompat.Load` replaces `DataTable.Load` and keeps the old types (`DATETIME` → `DateTime`, `INTEGER` → `long`).
- Dates are stored as text `yyyy-MM-dd HH:mm:ss.fffffff` (local time) as before (`SqliteCompat.ToDb`), so the file
  index sees no changes in files indexed by earlier versions.
- Connections are opened with `Pooling=False` (pooling is on by default and would keep the files open).
- An open ADO.NET transaction requires every command to be enlisted, so the metadata batching uses `BEGIN`/`COMMIT`
  and settings saving sets `Transaction` on its commands.

Verified: the characterization tests (settings written by the original app read and stored identically) and new
`SqliteCompatTests`; in `/s` on test databases, indexing, metadata, rating, filters (temp table joined with the
metadata database) and saving settings on exit; the settings page against the baseline.

### 6. Project file and build
- Done: the ClickOnce/bootstrapper settings, `CodeAnalysisRuleSet`, the empty `Settings.settings`, the T4 templates
  (`AppSettings.tt`, `AssemblyInfo.tt`; `AppSettings.cs` and `AssemblyInfo.cs` are now plain source) and
  `App.config` (Entity Framework and System.Data.SQLite provider settings) are removed.
- Done: **high DPI.** The original set `DpiAwareness=PerMonitorV2` in `App.config`, which .NET does not read, so the
  app ran DPI-unaware and Windows stretched the slideshow (and generated wallpapers) on scaled displays. `Main` now
  calls `Application.SetHighDpiMode(PerMonitorV2)`.
- Add `global.json` to pin the SDK (this machine builds `net10.0` with SDK 11.0.100), and a GitHub Actions
  workflow on `windows-latest` to build and run the tests (the runtime tests need the WebView2 Runtime, which those
  images include). Planned with the release work.
### 7. Code
- Done: the build has no compiler warnings (unused catch variables, unreachable `break`/`return` after `return`/`throw`, unused fields).
- `Newtonsoft.Json` works fine; moving to `System.Text.Json` is optional.
- Synchronous WebView2 calls (`WebView2SyncWrapper`) wait for the page while processing other UI messages. The
  slideshow no longer uses them: monitor pages are updated with `PostScript`, which sends the call without waiting
  (WebView2 keeps the order), so keys, timers and the photo display never run inside another call. Next/previous
  went from 30-65 ms to 11-35 ms until the new photo is on the page. The settings page still reads and writes its
  controls synchronously when it loads and saves; converting it means making `Config`'s load/save path async.
- `TaskScheduler` (2.12.2, current) launches Explorer, URLs and the wallpaper setter as scheduled tasks, an old
  workaround for screensaver process restrictions; keep unless replaced and tested in a real screensaver session.
