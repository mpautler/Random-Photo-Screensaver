Random Photo Screensaver 5
==========================

Random Photo Screensaver 5 (RPS 5) shows your photos and videos as a Windows screensaver, on one or more monitors. The photos come from folders on your computer or network, or from an [Immich](https://immich.app) server.

**This is an independent continuation of Random Photo Screensaver 4 by Marijn Kampf.** RPS 5 is developed and released here, in [mpautler/Random-Photo-Screensaver](https://github.com/mpautler/Random-Photo-Screensaver). It started as a fork of [marijnkampf/Random-Photo-Screensaver](https://github.com/marijnkampf/Random-Photo-Screensaver) and isn't affiliated with or endorsed by abScreensavers.com.

| | RPS 5 (this project) | RPS 4 (the original) |
|---|---|---|
| Download | [GitHub Releases](https://github.com/mpautler/Random-Photo-Screensaver/releases/latest) | [abScreensavers.com](http://www.abscreensavers.com/random-photo-screensaver) |
| Source | this repository | [marijnkampf/Random-Photo-Screensaver](https://github.com/marijnkampf/Random-Photo-Screensaver) |
| Built on | .NET 10 and Microsoft Edge WebView2 | .NET Framework and Internet Explorer |

See [Photos from Immich](#photos-from-immich) to use an Immich server, [History](#history) for what has changed, [Supported formats](#supported-formats) for the photos and videos it shows, and [Removed and deprecated features](#removed-and-deprecated-features) for what RPS 4 had and RPS 5 doesn't.

Installation
------------
Download `RPS5-<version>-x64.msi` from the [latest release](https://github.com/mpautler/Random-Photo-Screensaver/releases/latest) and run it. It isn't code-signed, so Windows SmartScreen may warn the first time.

**System Requirements:**
- 64-bit Windows 10 or later (Windows 11 recommended)
- Microsoft Edge WebView2 Runtime (included with Windows 11 and current Windows 10; setup links to it if it's missing)
- No separate .NET install: the installer (`RPS5-<version>-x64.msi`) includes the .NET 10 runtime, and the small launcher uses the .NET Framework 4.8 that is part of Windows

**Upgrading from RPS 4.x:** run the RPS 5 installer over the existing install. It upgrades in place, keeps the screensaver selected in Windows, and keeps your settings and photo index. Saved extension lists that are still at the old defaults are updated to the formats RPS 5 can show (see [Supported formats](#supported-formats)).

**Updates:** the update check (U key, and automatically) looks at this project's GitHub Releases over HTTPS. An installer is only downloaded and run if its SHA-256 checksum matches; otherwise you get a link to the release page.

**Windows 7, 8 and 8.1:** use the original RPS 4 from [abScreensavers.com](http://www.abscreensavers.com/random-photo-screensaver).

Photos from Immich
------------------
RPS can show the photos on an [Immich](https://immich.app) server (3.2 or later) instead of those in folders. It then needs no access to the files themselves. It is one or the other: each has its own photo index, filters and slide history, and you can switch back at any time.

**Setting it up:** in Immich, make an API key under Account settings > API keys. In RPS, open Settings > Photos, choose "An Immich server", enter the address and the key, and click Connect. The permissions are in the same order as in Immich, and RPS marks the ones the key has and lacks.

| Permission of the key | For |
|---|---|
| `asset.read` | Find photos (always needed) |
| `asset.update` | Rate photos with Ctrl+0 to Ctrl+5 |
| `asset.statistics` | Count photos |
| `asset.view` | Show photos and videos (always needed) |
| `asset.download` | Show full size photos and moving GIFs |
| `album.read` | Filter by album |
| `face.read` | Keep faces in view when photos move or are cropped |
| `person.read` | Filter by person |
| `tag.create` | Retire photos with the Delete key |
| `tag.read` | Filter by tag |
| `tag.asset` | Retire photos with the Delete key |

RPS never deletes anything in Immich, so don't give the key a delete permission. The key is stored encrypted for your Windows account only. Another person who uses the same PC enters their own.

**What to expect**
- **Filters** (Settings > Photos): dates, people, albums, tags, places, cameras, rating, favorites, folders, what is in the photo ("sunset at the beach"), and folders, people, albums or tags to leave out. The page shows how many photos match.
- **On this day** (Dates in the filters): photos from up to 2 days before or after today's date in earlier years; you can change the number of days. On days without any, the other choices apply to photos of any date. Folders have the same as a quick filter.
- **Folders in the filters:** "Only folders" and "Leave out folders" take one folder per line, and a photo in any of them counts. Part of a path is enough, and upper and lower case are the same: `/Phones/Anna/` is that folder with its subfolders, and `/Phones/Anna` also matches `/Phones/Anna.2024/`. "Browse" lists the folders once the photo index has been read.
- **Photo index:** the first start reads the list of photos (about half a minute for 120,000), while the slideshow already runs. After that only changes are read. Archived, hidden and locked photos aren't shown.
- **Without the server:** the slideshow goes on with the photos downloaded last (500 MB by default, Settings > Media).
- **Photo size:** Immich's preview of about 1440 pixels, or full size (Settings > Media).
- **Videos** play from the server as they are, so the same formats work as from folders (see below). Others show a still picture.
- **On the slides:** Settings > On screen can also show the names of the people in a photo, the state or region, and a heart on favorites. A name you add or change in Immich can take up to a week to appear, because Immich doesn't report it as a change to the photo.
- **Faces stay in view:** the "Zoom and pan" effect moves so that the heads of the people in the photo stay on the screen, and collages crop photos around them (Settings > Slideshow, on by default). Much smaller faces in the background only count if the person has a name in Immich.
- **Order:** "Path and filename" sorts by the folder and filename in Immich.
- **Different from folders:** E opens the photo in Immich, rotating only turns it on the screen, and renaming, hiding and the external editor aren't available.

### Retiring photos: RPS Retire
With photos from Immich, the Delete key tags the photo `RPS/Retire` and stops showing it; the file isn't touched. To bring it back, take the tag off in Immich. To see tags there, turn them on under Account settings > Features > Tags.

`RPSRetire.exe` is a separate program that does what "soft delete" does for folders. It moves the original of each tagged photo into a zip in its own folder, a new one every year (`_retired2026.zip`), checks the copy before the original is removed, and changes the tag to `RPS/Retired`. Run it on a computer that can write to the original files. It isn't part of the installer: download `RPSRetire.exe` from the [latest release](https://github.com/mpautler/Random-Photo-Screensaver/releases/latest) or [build it](#compiling-from-source). It is one file and needs no .NET install. Don't put it in the RPS installation folder: the launcher starts the newest `RPS*.exe` there as the screensaver.

| Command | What it does |
|---|---|
| `RPSRetire setup` | Asks for the server, an API key (`asset.read`, `tag.read`, `tag.create`, `tag.asset`) and where the folders in Immich are on this computer |
| `RPSRetire` | Lists what would be moved; changes nothing |
| `RPSRetire --apply` | Moves the photos |
| `RPSRetire install` | Copies the program to `C:\Program Files\RPS Retire` and makes a task that runs it with `--apply` every night at 3:00 (`--time 01:30` for another time) |

- `setup` asks for the name of the zip. `{Year}` in it stands for the year the photo is retired in, not the year it was taken; the default is `_retired{Year}.zip`. A name saved as `_retired.zip`, the default before, now means the same. Existing zips stay as they are.
- Only photos in an external library are moved, and only if the file is there and as large as Immich says. The rest are skipped, reported, and tried again next time.
- **Nothing in a zip is overwritten.** If the same file comes back (a phone sync, for example) and is retired again, it is only removed from the folder, because the zip has it already. A different file with the same name is added as `name (2).jpg`.
- **Immich's trash:** once Immich scans the library again, it moves retired photos to its trash, because their files are gone. Emptying the trash doesn't touch the zips. It does delete the files of photos you deleted in Immich itself.
- `.xmp` files and the video file of a live photo go along. With write access to the library, Immich itself writes an `.xmp` file next to a photo when its tags or rating change.
- **Every night:** run `RPSRetire install` in a Terminal opened as administrator, as the same Windows user who ran the setup (only that user can read the API key). It asks if the task should also run when you are signed out; Windows then asks for your password. If the computer was off, the task runs once it is on again. Run `install` from a newer `RPSRetire.exe` to update it. To remove it: `schtasks /Delete /TN "RPS Retire"`, then delete the folder in Program Files.
- **Problems** are in `%localappdata%\RPS Retire\issues.log`: photos that were skipped or failed, and why a run stopped. If all goes well nothing is written, so there may be no such file. If the task itself didn't start, Task Scheduler shows it (task "RPS Retire", Last Run Result). The exit code is 0 if all went well, 1 if there were problems with photos, and 2 if it couldn't run.

Supported formats
-----------------
Photos and videos are shown by the Microsoft Edge WebView2 (Chromium) browser engine, so RPS shows the formats it decodes:

| | Shown | Not shown |
|---|---|---|
| Images | `.jpg` `.jpeg` `.jfif` `.png` `.gif` (animated too) `.bmp` `.webp` `.avif` `.svg` `.ico` | `.tif`/`.tiff`, JPEG XR (`.wmp`/`.jxr`) |
| HEIC photos (`.heic` `.heif`, also when named `.jpg`) | through the Windows HEIF decoder, which caches a JPEG copy | without the "HEIF Image Extensions" and "HEVC Video Extensions" (Microsoft Store); then skipped with a message |
| RAW photos | through a RAW converter (Settings > Media), which caches a JPEG copy | without a converter |
| Videos | `.mp4` `.m4v` `.mov` (H.264), `.webm` (VP8/VP9/AV1), `.ogv` | `.avi`, `.wmv`, `.mpg`/`.mpeg`, `.mkv`, `.3gp` |

- HEVC/H.265 videos (newer phones) play only where the graphics card and the Windows "HEVC Video Extensions" support it.
- RPS 4 (Internet Explorer) played `.avi`, `.wmv` and `.mpg` through Windows Media Player and showed JPEG XR through
  Windows. WebView2 can't use those, but it adds `.webp`, `.avif` and `.webm`.
- Which files are indexed is set by the image and video extension lists (Settings > Media > Advanced settings). New
  installs, and lists still at an earlier version's default, use the shown formats above. A list you changed is kept;
  the settings page warns about extensions in it that can't be shown, and such files are skipped during the slideshow
  with a "format not supported" message.
- The desktop wallpaper (`/w`) is drawn with System.Drawing and uses only `.jpg` `.jpeg` `.jfif` `.png` `.gif` `.bmp`
  `.tif` `.tiff` `.ico` photos.
- Photos and videos are shown from any folder: local drives, USB drives, mapped drives and network shares (`\\server\share`).

### Removed and deprecated features
These relied on Internet Explorer or on services that are no longer used:

| Feature | Status in RPS 5 | Instead |
|---|---|---|
| `.avi`, `.wmv`, `.mpg` videos (played through the Windows Media Player ActiveX control) | Removed | Convert to `.mp4` (H.264) or `.webm`; such files are skipped with a "format not supported" message |
| JPEG XR (`.wmp`) photos (shown through Windows) | Removed | Convert to `.jpg`, `.png`, `.webp` or `.avif` |
| "Use GPU rendering for IE" setting | Removed | WebView2 always uses the graphics card |
| Internet Explorer 8+ requirement, IE version display and IE8 notes on the settings page | Removed | Uses the WebView2 Runtime |
| Update check and installer download from abscreensavers.com (MD5 check, settings window only) | Replaced | GitHub Releases with SHA-256 check, in every mode |
| Loading the sample `_custom.monitor.css` | Removed | Your own `css\custom.monitor.css` (ProgramData, user or install data folder) is still loaded |
| Placing the filename, clock, status or metadata with your own CSS | Changed | Choose their corners in Settings > On screen. CSS rules that move `#filename`, `#clock`, `#indexprogress` or `#quickMetadata` no longer do; colors, fonts and sizes still work (`.quickMetadata` for the photo details) |
| Windows 7, 8 and 8.1, and 32-bit Windows | Not supported | Use the original RPS 4 |

Compiling from source
---------------------
These steps build RPS 5 from this repository. You need 64-bit Windows 10 or 11, [Git](https://git-scm.com/) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later. Visual Studio is optional.

```powershell
git clone https://github.com/mpautler/Random-Photo-Screensaver.git
cd Random-Photo-Screensaver
```

| To | Run |
|---|---|
| Build the installer | `dotnet build installer\RPS.Installer.wixproj -c Release` |
| Build only the screensaver | `dotnet build "RPS 5\RPS 5.csproj"` |
| Build RPS Retire (one file, in `RPS Retire\bin\Release\net10.0-windows\win-x64\publish`) | `dotnet publish "RPS Retire" -c Release` |
| Run the tests | `dotnet test --project RPS.Tests\RPS.Tests.csproj` |

- The installer is written to `installer\bin\Release\RPS5-<version>-x64.msi`. Building it also builds the screensaver and the launcher. See [installer/README.md](installer/README.md).
- The first build needs an internet connection: it restores the NuGet packages and downloads ExifTool, which is checked against its SHA-256 and isn't stored in git.
- The tests need the 32-bit (x86) .NET 10 runtime. They open real windows for a few minutes: close RPS first, and leave the windows alone while they run.
- To work in Visual Studio, use a version that supports .NET 10 (Visual Studio 2026) and open `RPS 5.sln`. It contains the screensaver and RPS Retire; the launcher, tests and installer are separate projects.

History
-------
- 2005: RPS 1 & 2 written in Delphi
- 2008: RPS 3 written in Visual Studio C++
- 2014: RPS 4 written in Visual Studio C#
    - See http://www.abscreensavers.com/random-photo-screensaver/version-information/ for full list of 4.X releases.
- **2025-2026: RPS 4 upgraded to .NET 10 (LTS) and WebView2, released as RPS 5 (version 5.0)**
    - **Stability**
        - Every mode (screensaver, settings, preview, wallpaper) tested on multi-monitor PCs with real settings and photos on a NAS
        - No UI freezes: slideshow calls to the page no longer wait, so slide changes take 11-35 ms (were 30-65 ms)
        - Preview in Screen Saver Settings exits quietly when you click to another screensaver while it starts
        - ExifTool processes are stopped when RPS exits, even if RPS is ended forcibly
        - Files that can't be shown are skipped with a message, at most 10 in a row, instead of leaving a blank slide
        - Large videos (hundreds of MB and up) no longer crash the screensaver: they are streamed in 4 MB pieces instead of the whole file at once
        - Settings never saved use the settings page's defaults in the screensaver too, as before (Delete did nothing when "Enable delete key" had never been saved)
        - Large libraries: with a filter on, each slide took about 1.2 s for 130,000 files (the filtered list copied every photo's metadata text and had no index); it now takes about 1 ms. Random picks no longer scan the whole library
        - Previous/Next skip photos that were deleted or re-indexed instead of showing the library's first photo, and the remembered history keeps the newest entries
        - New database columns (such as date taken) are added without deleting the metadata already read; the original rebuilt the table, which would mean hours of re-reading for a large library
        - Bugs in the original also fixed: wallpaper mode (`/w`) crashed with an empty photo index, update messages never offered "Click to install now", and date filters ("created after 2015-01-01") matched the wrong photos
    - **Modernization and upgraded components**
        - .NET Framework 4.7.2 to .NET 10 (LTS), SDK-style project; obsolete Code Access Security, ClickOnce and WPF removed; builds without warnings (was 80)
        - Internet Explorer `WebBrowser` control replaced by Microsoft Edge WebView2 (Chromium) in every mode
        - JavaScript libraries: jQuery 1.11 to 3.7, jQuery UI 1.11 to 1.14, Fancytree 2.7 to 2.38, Moment 2.8 to 2.31, Spectrum to spectrum-colorpicker2 (known CVEs fixed)
        - ExifTool 9.72 (2014) to 13.65, downloaded at build time and checked by SHA-256
        - System.Data.SQLite to Microsoft.Data.Sqlite 10, reading and writing existing databases unchanged; Newtonsoft.Json 13 (CVE-2024-30105 fixed)
        - New WiX installer that upgrades 4.x in place and includes the .NET runtime; the launcher moved to .NET Framework 4.8 (part of Windows)
        - Update check moved to GitHub Releases over HTTPS with SHA-256 verification
        - 613 automated tests (xunit v3), including 441 scenarios recorded from the original release to confirm behaviour is unchanged
    - **New features for users**
        - Photos and videos from network shares, mapped drives and USB drives
        - New formats: `.webp` and `.avif` photos and `.webm` videos; the settings page lists supported formats and warns about extensions that can't be shown
        - Fewer repeats in random order: photos still in the history, including history remembered from earlier sessions, are not picked again soon
        - "Show every photo once before repeating" (Slideshow > History): every photo and video once per round, in a new random order each round; progress is kept when the screensaver closes
        - Quick filters (Photos tab, formerly Filters): pick years from a drop-down (with the number of photos in each) and tick months, to show only those or hide them; combined with the custom filter. Uses the date a photo or video was taken, or the file's modified date when it has none
        - "Date taken" can also be used in custom filters, and dates compare by year, month or day (2019, 2019-06, 2019-06-15)
        - Soft delete (Keyboard and mouse > Enable delete key): Delete can move the photo or video into a zip file in its own folder (`_retired.zip` by default) instead of the Recycle Bin, so it is no longer shown but can be unzipped back in place. Runs in the background; the original is only removed after its copy in the zip is checked, and a folder that can't be written to is reported
        - New transitions Explode and Grow, and a Motion setting (slow-down, overshoot, elastic, bounce) for every transition
        - One installer: no separate .NET install, upgrades 4.x in place and keeps settings and photo index
        - The update check works from the slideshow too (U key), and "install now" runs the new MSI installer
- **5.1**
    - Quick metadata items (Settings > Metadata): tick what to show on the slides (date taken, location, GPS, camera, lens, exposure, title, keywords, rating, copyright, dimensions, file size, video length) and pick a date format; a custom ExifTool template still works
    - HEIC photos from phones are shown, also when they are named `.jpg`
    - Filters keep their criteria between runs (#12); a file that can't be shown no longer leaves its "Skipped" message on every later slide
- **5.2**
    - Reset the photo index without losing settings (#16): Settings > Media > Advanced settings > "Reset photo index", or `RPS5.exe /r` from the command line (`/r /q` without a message; exit code 1 if it couldn't, for example while the screensaver is running). The folders are scanned and the metadata read again in the background
    - Folders and Filters are one "Photos" tab (#17), with the number of photos in the index and how many the filters show, and a short note on excluding a folder compared with filtering it
    - Network folders (#18): "Add a network folder" accepts `\\nas\photos`, `//nas/photos`, `smb://nas/photos` and checks the folder in the background (found, no such share, needs a sign-in, or not answering) without freezing the window; "Browse…" picks any folder. Saved network folders share one Network branch in the tree, ticking a box in the tree no longer breaks network paths, and mapped drives show the share they point to. RPS never asks for a password: sign in once in File Explorer and tick "Remember my credentials"
    - "Exit on mouse movement" has a Custom choice (Settings > Keyboard and mouse): a level from 1 (a short nudge) to 10 (most of a screen) for how far the mouse must move within half a second, measured the same on every monitor, display scaling and mouse, so bumps and slow drifts don't close the screensaver. Sensitive, Normal and Insensitive work as before; monitors left showing the desktop are now checked as often as the others (they were about 12 times as sensitive)
    - K in the slideshow opens the settings screen on the Shortcut keys tab (K used to close the screensaver like any unused key). The Shortcut keys tab lists it, and garbled characters on the settings page are fixed (it now reads "1–9" and "270°")
    - Opening and closing the settings quickly from Screen Saver Settings no longer shows "WebView2 Initialization Error (0x8007139F)": the screensaver file Windows runs now takes RPS with it when Windows closes the preview (the preview used to keep running unseen), and RPS waits up to 15 seconds for another copy to let go of WebView2's data folder instead of failing
    - The preview in Screen Saver Settings is now just a picture: one random photo from the photo index, or the logo and name if there are no photos. It no longer runs the whole screensaver (no browser, folder scan or ExifTool, about 10 MB instead of almost 200 MB), only reads the photo index, and no longer makes settings opened next to it read only. The Preview button still runs the full screensaver
    - Delete key (#19): a file that can't be deleted (no permission, read-only folder, in use) is reported once on the slide instead of an error dialog that kept coming back. Network and removable drives have no Recycle Bin, so Delete there asks before deleting permanently (with the confirm dialog on) or leaves the file and says why (with it off); use soft delete to keep a copy
- **5.3**
    - Photos from an Immich server instead of folders (see [Photos from Immich](#photos-from-immich)): filters on people, albums, places, content and more, folders to show or leave out, ratings and retiring from the slideshow, wallpaper and preview, and no access to the files needed. Folders stay the default, and nothing changes for them
    - On this day (Settings > Photos): show only photos from around today's date in earlier years, for folders and Immich. Up to 2 days before or after by default. It follows the date, also when the slideshow runs past midnight, and on days without such photos the others are shown
    - Collages (Settings > Slideshow > Slides) instead of one photo at a time: prints scattered on a table, a pile of large photos, a grid, a strip of film, or the newest photo large with the ones before it small. Tick several and they take turns
    - Zoom and pan keeps faces in view for photos from Immich
    - RPS Retire, a separate program that moves photos retired in Immich into a zip in their own folder, every night if you like, with a new zip every year
    - One settings page for everything on the slides (Settings > On screen): choose a corner for the filename, clock, status and each photo detail, stack several in one corner, and see the result on a sample screen. It replaces the Quick metadata items on the Metadata tab and the Information and Clock settings per monitor; what you had chosen is carried over. New details: how long ago, people, state or region, favorite (Immich)
    - After installing or upgrading, the setup offers to open the settings
    - With a filter on, a photo removed from the index can no longer come up again until the filter is refreshed
    - Closing the screensaver while it is still starting no longer shows "WebView2 Initialization Error (E_ABORT)"

Design rationale
----------------
From Marijn Kampf, about RPS 4:

> This is the second complete rewrite of RPS in almost 10 years. When I choose for C++ in 2008 I had performance in mind most of all. I however found that there are far more code examples for C# and that the performance between C++ and C# doesn't differ that much for a screensaver application.
>
> I'm a [web developer](http://www.exadium.com) by day and software developer at night, basing the display on browser technology should make it easier for 3rd parties to develop plugins for things as transitions and other features. How the photos are shown should be completely customised in the final RPS 4 version.

## Structure

RPS consists of two programs (and [RPS Retire](#retiring-photos-rps-retire), an optional one): a small [launcher](RPS%20Launcher) in the Windows folder, which Windows runs as the screensaver, and the [screensaver itself](RPS%205) with its libraries in the installation folder. This keeps the Windows folder clean and avoids conflicts with other programs' libraries.

### Folder Organization
```
Random-Photo-Screensaver/
├── RPS Launcher/              # The small .scr in the Windows folder that starts RPS 5
│   └── RPS Launcher.sln       # Separate project for launcher
├── RPS Retire/                # Moves photos retired in Immich into a zip (separate console program)
├── RPS.Tests/                 # Unit and end-to-end tests
├── installer/                 # Windows Installer package (WiX)
└── RPS 5/                     # The screensaver
    ├── RPS 5.csproj           # SDK-style .NET 10 project
    ├── Immich/                # Photos from an Immich server
    ├── data/                  # Web UI resources
    │   ├── config.html        # Settings page
    │   ├── monitor.html       # Slideshow page
    │   ├── css/               # Styling
    │   ├── js/                # Client-side logic & effects
    │   └── vendor/            # Third-party libraries (jQuery, FancyTree, etc.)
    └── vendor/                # Runtime dependencies (exiftool.exe, downloaded at build time)
```

**User Data Locations:**
- `%programdata%\Random Photo Screensaver\` (shared by all users of the PC)
  - `settings.sqlite` - Settings
  - `store.sqlite` - Photo index, and the progress of "Show every photo once before repeating"
  - `meta.sqlite` - Metadata read from the photos and videos
- `%localappdata%\Random Photo Screensaver\` (one user): a file that exists here is used instead of the shared one. The two are not merged.
- `%localappdata%\RandomPhotoScreensaver\`: JPEG copies of HEIC photos (`HeifCache`) and WebView2's own data (`WebView2`)
- With Immich: `immich-store.sqlite` and `immich-meta.sqlite` next to the files above, and in `%localappdata%\RandomPhotoScreensaver\` the encrypted connection (`immich-connection.dat`) and downloaded photos (`immich-cache`)

### How the parts connect

```mermaid
graph TB
    Windows["Windows"] --> Launcher["RPS Launcher (.scr)"]
    Launcher -->|starts| RPS["RPS.cs<br/>start-up, keys, mouse"]

    RPS -->|slideshow| Monitor["Monitor.cs<br/>one window per monitor"]
    RPS -->|settings| Config["Config.cs<br/>settings window"]
    RPS -->|Windows preview| Preview["PreviewWindow.cs<br/>one photo, no WebView2"]
    RPS --> Nodes["FileNodes.cs<br/>folder scan, next photo"]

    Monitor -->|WebView2| MonitorPage["monitor.html, monitor.js"]
    Config -->|WebView2| ConfigPage["config.html, config.js"]
    Config --> Update["UpdateChecker.cs<br/>GitHub Releases"]
    MonitorPage -->|photos and videos| Server["PhotoServer.cs"]

    Nodes --> Immich["ImmichSource.cs, ImmichIndexer.cs<br/>Immich server"]
    Server --> Immich
    Nodes --> ExifTool["ExifToolWrapper.cs<br/>exiftool.exe"]
    Nodes --> FileDB["FileDatabase.cs"]
    FileDB --> Index[("store.sqlite<br/>meta.sqlite")]
    Config --> Settings[("settings.sqlite")]
    Preview -->|read only| Index
```

**Key Component Roles:**

| Component | Purpose |
|-----------|---------|
| **RPS.cs** | Entry point: reads the command line, starts the slideshow, settings, preview or wallpaper mode, and handles keys and mouse |
| **Monitor.cs** | The slideshow window on each monitor; shows `monitor.html` in WebView2 |
| **Config.cs** | Loads and saves the settings; the settings window shows `config.html` in WebView2 |
| **PreviewWindow.cs** | The small preview in Windows' Screen Saver Settings: one photo or the logo, without WebView2 |
| **WebView2Helper.cs**, **WebView2SyncWrapper.cs** | Start WebView2 and exchange data with the pages |
| **PhotoServer.cs** | Serves photos and videos from any drive or network share to WebView2 (`rps-file.local`) |
| **FileNodes.cs** | Scans the folders and reads metadata in the background, and picks the next photo |
| **FileDatabase.cs** | The photo index and metadata: SQL queries for random, sequential and filtered photos |
| **DBConnector.cs**, **DBTableDefinition.cs** | SQLite connections and table definitions (Microsoft.Data.Sqlite) |
| **RandomOrder.cs** | Random order: fewer repeats, and "Show every photo once before repeating" |
| **ExifToolWrapper.cs** | Runs `exiftool.exe` to read metadata |
| **Metadata.cs**, **QuickMetadataItems.cs** | The photo details on the slides: custom template and separate items |
| **OnScreenLayout.cs** | Which item is in which corner of the slides (Settings > On screen) |
| **CollagePlan.cs** | Which collage layout a monitor shows, and when the next one starts (drawn by `collage.js`) |
| **MediaFormats.cs** | Supported formats and the image/video extension lists |
| **Immich/** | Photos from Immich: requests (`ImmichClient.cs`), index (`ImmichIndexer.cs`), filters (`ImmichFilter.cs`), downloaded photos (`ImmichMedia.cs`), movement that follows faces (`FaceMotion.cs`) and the encrypted key (`ImmichConnection.cs`) |
| **HeifImages.cs** | Converts HEIC photos to JPEG through Windows |
| **Wallpaper.cs** | Creates and sets the desktop wallpaper |
| **Recycler.cs**, **Retirer.cs** | Delete key: Recycle Bin or permanent delete, and soft delete into a zip file |
| **NetworkFolders.cs** | Checks and lists network folders without freezing the window |
| **MouseExitDetector.cs** | Custom mouse sensitivity for "Exit on mouse movement" |
| **UpdateChecker.cs** | Update check against GitHub Releases, SHA-256 verified downloads |

**Project Configuration:**
- **Target Framework**: `net10.0-windows` (SDK-style project)
- **Output Type**: `WinExe` (Windows desktop application)
- **UI Framework**: WinForms hosting WebView2 (WPF is no longer used)
- **Architecture**: x86 (32-bit process, on 64-bit Windows)
- **Key Features**:
  - Modern C# on .NET 10; nullable reference types are checked in newer files (`#nullable enable`) and the test project, not yet in the legacy code
  - Windows Forms desktop UI + embedded web UI
  - SQLite for local data persistence
  - EXIF metadata extraction via external tool
  - Multi-monitor support
  - Photo slideshow with transition effects or as a collage

**RPS Launcher** is a separate, lightweight Windows Screensaver Launcher that:
- Resides in the Windows folder (`C:\Windows\Random Photo Screensaver.scr`)
- Launches the main RPS 5 application with minimal footprint
- Separates screensaver registration from core functionality
- Keeps Windows folder clean from application libraries

Credits
-------
Random Photo Screensaver was created by Marijn Kampf. The software and libraries used in RPS 5 are listed on the Credits tab of its settings; for RPS 4, see the [original credits](http://www.abscreensavers.com/random-photo-screensaver/configuration/?tab=credits).

License
-------
Original work copyright (C) 2005-2020 Marijn Kampf <marijn (at) abscreensavers (dot) com>. The changes made for RPS 5 are released under the same license.

Random Photo Screensaver(tm) is free software (http://www.gnu.org/philosophy/free-sw.html); you can redistribute it and/or modify it under the terms of the GNU General Public License (http://www.gnu.org/licenses/gpl.html) as published by the Free Software Foundation; either version 3 of the License, or (at your option) any later version.

The Random Photo Screensaver, abScreensavers.com names and logos are trademarks and may not be used in third party releases without written permission. See [list of trademarks](http://www.abscreensavers.com/random-photo-screensaver/open-source/trademarks). In short, if you release a separate version you have to change the name and logos of your screensaver.

Marijn Kampf also offers the original Random Photo Screensaver with a commercial license, for use in closed-source projects: see http://www.abscreensavers.com/contact. That offer doesn't cover RPS 5.

Random Photo Screensaver is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.

Random Photo Screensaver 3
--------------------------
The source for the previous version RPS3 written in Visual Studio C++, is in the [original repository](https://github.com/marijnkampf/Random-Photo-Screensaver/tree/RPS3).
