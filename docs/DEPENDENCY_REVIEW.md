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
| Kept `UseWPF` (with a comment) | No WPF is used, but the WebView2 package always references its WPF control; without `UseWPF` the build reports a WindowsBase conflict (MSB3277) |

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
### 2. ExifTool 9.72 (2014) → current 13.x
Used to read metadata and to write rotation and ratings into photos. 9.72 is about 12 years old (camera models and
file formats since then, e.g. HEIC, are poorly supported). Current Windows releases ship as `exiftool(-k).exe` plus an
`exiftool_files` folder rather than one self-extracting exe (which unpacks itself to `%TEMP%\par-<user>`), so the
copy step in the project and `ExifToolWrapper` need adjusting. Re-test rotate and rating (now documented in
`WEBVIEW2_MIGRATION_STATUS.md`).

Related: exiftool runs as a child process with `-stay_open`, and RPS4 never stops it: `FileNodes` starts two wrappers
and never calls `Stop`/`Dispose` (same in the original). The exiftool processes keep running after RPS4 exits,
including after a normal exit (seen during testing). Stopping both wrappers on exit, plus a Windows Job Object that
kills them if RPS4 is killed, would fix that.

### 3. JavaScript libraries in `data/vendor` (all from 2014)

| Library | Bundled | Current | Notes |
|---|---|---|---|
| jQuery | 1.11.1 | 3.7.x | Known XSS issues fixed in 3.x (CVE-2015-9251, CVE-2019-11358, CVE-2020-11022/11023) |
| jQuery UI | 1.11.1 | 1.14.x | XSS fixes in 1.13 (CVE-2021-41182/41183/41184) |
| Fancytree (folder tree) | 2.7.0 | 2.38.x | Needs jQuery UI widget factory or the standalone build |
| moment.js | 2.8.3 | 2.30.x | ReDoS fix (CVE-2022-31129); moment is in maintenance mode, `Intl.DateTimeFormat` could replace it for the clock |
| Spectrum colour picker | 1.5.1 | unmaintained | Chromium supports `<input type="color">` |

Exposure is low (pages are local, served from `https://rps.local/`), but photo file names and metadata are inserted
into the pages as HTML, so the XSS fixes are not purely theoretical. Upgrade jQuery with `jquery-migrate` first to
find breaking changes; the runtime test harness (`RPS.Tests/Runtime`) can load the real pages.

Also removable: unused files in `vendor/fancytree` (sources, demos, 3rd-party samples; only `dist/jquery.fancytree.js`,
`src/…menu.js`, `src/…filter.js` and the win7 skin are used), `js/polyfill.js` (no longer referenced), and IE-only CSS.

### 4. Test packages
`xunit` 2.9.3 is deprecated in favour of `xunit.v3`. Upgrade together: `xunit.v3`, `xunit.runner.visualstudio` 3.x,
`Microsoft.NET.Test.Sdk` 18.x, `coverlet.collector`.

### 5. SQLite access
`System.Data.SQLite.Core` 1.0.119 + `Stub.System.Data.SQLite.Core.NetStandard`, plus a custom target that copies the
x86 `SQLite.Interop.dll`, which is also why the app is x86-only. `Microsoft.Data.Sqlite` handles native binaries for
every architecture, which would allow x64/AnyCPU and drop the custom target. Moderate change (connection/command types
are similar); the characterization tests cover reading settings written by the original app.

### 6. Project file and build
- Leftover ClickOnce/bootstrapper settings (`BootstrapperPackage` for the **x64** .NET runtime although the app is x86,
  Windows Installer 4.5, `PublishUrl`, `Install*`, `Update*`), `CodeAnalysisRuleSet`, and the T4 templates
  (`AssemblyInfo.tt`, `AppSettings.tt`). Decide how the `.scr` is packaged and installed, then remove the rest.
- Add `global.json`: this machine builds `net10.0` with SDK 11.0.100 (no .NET 10 SDK installed). It works, but pinning
  the SDK makes builds reproducible.
- No CI: a GitHub Actions workflow on `windows-latest` could build and run the tests (the runtime tests need the
  WebView2 Runtime, which those images include).

### 7. Code
- 54 unused-variable (CS0168) and 26 unreachable-code (CS0162) warnings.
- `Newtonsoft.Json` works fine; moving to `System.Text.Json` is optional.
- The synchronous WebView2 wrappers (`WebView2SyncWrapper`) block the UI thread while pumping messages; moving callers
  to async would remove the reentrancy that caused the deadlocks fixed in this branch.
- `TaskScheduler` (2.12.2, current) launches Explorer, URLs and the wallpaper setter as scheduled tasks, an old
  workaround for screensaver process restrictions; keep unless replaced and tested in a real screensaver session.
