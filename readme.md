Random Photo Screensaver(tm) 4
==========================

Random Photo Screensaver 5 (RPS5) is a photo slideshow screensaver written in Visual Studio C#, now upgraded to .NET 10 (LTS). 

Version 5.0 replaces the Internet Explorer engine the app was built on with Microsoft Edge WebView2. It improves stability, updates every component, and adds features such as photos from network drives and new photo and video formats. See [History](#history) for a summary, [Supported formats](#supported-formats) for format changes and [Removed and deprecated features](#removed-and-deprecated-features) for what is no longer available.

Download / preview
------------------
You can download the latest executable for Windows 10/11 from [abScreensavers.com](http://www.abscreensavers.com/random-photo-screensaver). This also showcases some of its many features.

Structure
---------
RPS consists of two programs. A [launcher](https://github.com/marijnkampf/Random-Photo-Screensaver/tree/master/RPS%20Launcher) that resides in the users' Windows folder and the actual [Random Photo Screensaver](https://github.com/marijnkampf/Random-Photo-Screensaver/tree/master/RPS%204) program that resides in the installation folder including all required libraries. 

I've chosen for this option as it avoids cluttering the Windows folder with loads of files, makes installation of library files easier and avoids creating conflicts with existing library files.

Installation
------------
If you only want to use the screensaver download the latest executable from [abScreensavers.com](http://www.abscreensavers.com/random-photo-screensaver). 

**System Requirements:**
- 64-bit Windows 10 or later (Windows 11 recommended)
- Microsoft Edge WebView2 Runtime (included with Windows 11 and current Windows 10; setup links to it if it's missing)
- No separate .NET install: the installer (`RPS5-<version>-x64.msi`) includes the .NET 10 runtime, and the small launcher uses the .NET Framework 4.8 that is part of Windows

**Upgrading from RPS 4.x:** run the 5.0 installer over the existing install. It upgrades in place, keeps the screensaver selected in Windows, and keeps your settings and photo index. Saved extension lists that are still at the old defaults are updated to the formats 5.0 can show (see [Supported formats](#supported-formats)).

**Updates:** the update check (U key, and automatically) looks at this project's GitHub Releases over HTTPS. An installer is only downloaded and run if its SHA-256 checksum matches; otherwise you get a link to the release page.

**Legacy Version:** For Windows 7/8/8.1 support, use the older .NET Framework 4.7.2 version available in the release history.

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

| Feature | Status in 5.0 | Instead |
|---|---|---|
| `.avi`, `.wmv`, `.mpg` videos (played through the Windows Media Player ActiveX control) | Removed | Convert to `.mp4` (H.264) or `.webm`; such files are skipped with a "format not supported" message |
| JPEG XR (`.wmp`) photos (shown through Windows) | Removed | Convert to `.jpg`, `.png`, `.webp` or `.avif` |
| "Use GPU rendering for IE" setting | Removed | WebView2 always uses the graphics card |
| Internet Explorer 8+ requirement, IE version display and IE8 notes on the settings page | Removed | Uses the WebView2 Runtime |
| Update check and installer download from abscreensavers.com (MD5 check, settings window only) | Replaced | GitHub Releases with SHA-256 check, in every mode |
| Loading the sample `_custom.monitor.css` | Removed | Your own `css\custom.monitor.css` (ProgramData, user or install data folder) is still loaded |
| Windows 7, 8 and 8.1, and 32-bit Windows | Not supported | Use the 4.x release |

Compiling from source
---------------------
The following instructions are for compiling RPS from source in Microsoft Visual Studio 2022 or later. The Community Edition can be downloaded for free from: https://visualstudio.microsoft.com/downloads/

**Requirements:**
- Visual Studio 2022 or later
- .NET 10 SDK (LTS)
- Windows 10/11 SDK

**Steps:**
- Download the source files from https://github.com/marijnkampf/Random-Photo-Screensaver/tree/RPS4
- Open RPS 5.sln
- Restore NuGet packages
- Build solution (the build downloads ExifTool from exiftool.org and checks its SHA-256; it isn't stored in git)

**Tests and installer** (from the repository folder):
- Tests: `dotnet test --project RPS.Tests\RPS.Tests.csproj`
- Installer: `dotnet build installer\RPS.Installer.wixproj -c Release` creates `installer\bin\Release\RPS5-<version>-x64.msi` (see `installer/README.md`)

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
    - K in the slideshow opens the settings screen on the Shortcut keys tab (K used to close the screensaver like any unused key). The Shortcut keys tab lists it, and garbled characters on the settings page ("1�9", "270�") now read "1–9" and "270°"
    - Opening and closing the settings quickly from Screen Saver Settings no longer shows "WebView2 Initialization Error (0x8007139F)": the screensaver file Windows runs now takes RPS with it when Windows closes the preview (the preview used to keep running unseen), and RPS waits up to 15 seconds for another copy to let go of WebView2's data folder instead of failing
    - The preview in Screen Saver Settings is now just a picture: one random photo from the photo index, or the logo and name if there are no photos. It no longer runs the whole screensaver (no browser, folder scan or ExifTool, about 10 MB instead of almost 200 MB), only reads the photo index, and no longer makes settings opened next to it read only. The Preview button still runs the full screensaver
    - Delete key (#19): a file that can't be deleted (no permission, read-only folder, in use) is reported once on the slide instead of an error dialog that kept coming back. Network and removable drives have no Recycle Bin, so Delete there asks before deleting permanently (with the confirm dialog on) or leaves the file and says why (with it off); use soft delete to keep a copy

Design rationale
----------------
This is the second complete rewrite of RPS in almost 10 years. When I choose for C++ in 2008 I had performance in mind most of all. I however found that there are far more code examples for C# and that the performance between C++ and C# doesn't differ that much for a screensaver application.

I'm a [web developer](http://www.exadium.com) by day and software developer at night, basing the display on browser technology should make it easier for 3rd parties to develop plugins for things as transitions and other features. How the photos are shown should be completely customised in the final RPS 4 version.

## Structure

### Folder Organization
```
Random-Photo-Screensaver/
├── RPS Launcher/              # Windows folder resident launcher (minimal footprint)
│   └── RPS Launcher.sln       # Separate project for launcher
└── RPS 5/                     # Main screensaver installation folder
    ├── RPS 5.csproj           # SDK-style .NET 10 project
    ├── data/                  # Web UI resources
    │   ├── config.html        # Configuration interface
    │   ├── monitor.html       # Display/preview interface
    │   ├── css/               # Styling
    │   ├── js/                # Client-side logic & effects
    │   └── vendor/            # Third-party libraries (jQuery, FancyTree, etc.)
    └── vendor/                # Runtime dependencies (exiftool.exe, downloaded at build time)
```

**User Data Locations:**
- **Settings**: `%programdata%\Random Photo Screensaver\` (system-wide)
  - `settings.sqlite` - User preferences
  - `store.sqlite` - Cached metadata
  - `meta.sqlite` - Image metadata cache
- **Alternative**: `%localappdata%\Random Photo Screensaver\` (user-specific overrides)

### .NET Project Architecture

**RPS 5** is a modern **Windows Desktop Application** (.NET 10 LTS) with a layered architecture:

```mermaid
graph TB
    subgraph Presentation["Presentation Layer"]
        Config["Config.cs<br/>(WinForms Configuration UI)"]
        Monitor["Monitor.cs<br/>(WinForms Display)"]
        RPS["RPS.cs<br/>(Entry Point & WinForms Host)"]
    end

    subgraph Business["Business Logic Layer"]
        Wallpaper["Wallpaper.cs<br/>(Display Management)"]
        Metadata["Metadata.cs<br/>(Image Info)"]
        Utils["Utils.cs<br/>(Utilities)"]
        ExifTool["ExifToolWrapper.cs<br/>(EXIF Data)"]
    end

    subgraph Data["Data Access Layer"]
        DBConnector["DBConnector.cs<br/>(SQLite Connection)"]
        DBTableDef["DBTableDefinition.cs<br/>(Schema)"]
        FileDB["FileDatabase.cs<br/>(File Catalog)"]
        FileNodes["FileNodes.cs<br/>(File Tree)"]
    end

    subgraph WebUI["Web UI Layer"]
        HTML["config.html, monitor.html"]
        JS["JavaScript<br/>(config.js, monitor.js)"]
        CSS["CSS Styling"]
        Vendor["jQuery, FancyTree,<br/>Spectrum, Moment.js"]
    end

    Config -->|Uses| Business
    Monitor -->|Uses| Business
    RPS -->|Launches| Presentation

    Business -->|Reads/Writes| Data
    Business -->|Queries| ExifTool

    Data -->|SQLite| DBConnector

    Presentation -->|Hosts| WebUI
    JS -->|Depends on| Vendor
    CSS -->|Styles| HTML
```

**Key Component Roles:**

| Component | Purpose | Technology |
|-----------|---------|-----------|
| **RPS.cs** | Main entry point, application lifecycle | .NET WinForms |
| **Config.cs & Monitor.cs** | User interfaces for configuration and preview | WinForms Windows Forms |
| **Wallpaper.cs** | Display and rendering management | Windows API interop |
| **DBConnector.cs** | SQLite database abstraction layer | Microsoft.Data.Sqlite |
| **FileDatabase.cs** | Photo catalog and indexing | LINQ to Objects |
| **ExifToolWrapper.cs** | External EXIF metadata extraction | Process wrapper for exiftool.exe |
| **Web UI (HTML/JS)** | Browser-based configuration interface | WebView2 (Chromium/Edge engine) |
| **PhotoServer.cs** | Serves photos and videos from any drive or network share to WebView2 (`rps-file.local`) | WebView2 request handler |
| **MediaFormats.cs** | Supported formats and the image/video extension lists | .NET |
| **UpdateChecker.cs** | Update check against GitHub Releases, SHA-256 verified downloads | HttpClient |

**Project Configuration:**
- **Target Framework**: `net10.0-windows` (SDK-style project)
- **Output Type**: `WinExe` (Windows desktop application)
- **UI Framework**: WinForms hosting WebView2 (WPF is no longer used)
- **Architecture**: x86 (32-bit) optimized for screensaver compatibility
- **Key Features**:
  - Modern C# on .NET 10; nullable reference types are checked in newer files (`#nullable enable`) and the test project, not yet in the legacy code
  - Windows Forms desktop UI + embedded web UI
  - SQLite for local data persistence
  - EXIF metadata extraction via external tool
  - Multi-monitor support
  - Photo slideshow with transition effects

**RPS Launcher** is a separate, lightweight Windows Screensaver Launcher that:
- Resides in the Windows system folder (`%Windows%\System32\`)
- Launches the main RPS 5 application with minimal footprint
- Separates screensaver registration from core functionality
- Keeps Windows folder clean from application libraries

Credits
-------
See http://www.abscreensavers.com/random-photo-screensaver/configuration/?tab=credits for a full list of credits of software, libraries and other code used in the making of RPS.

License
-------
Copyright (C) 2005-2020 Marijn Kampf <marijn (at) abscreensavers (dot) com>

Random Photo Screensaver(tm) is free software (http://www.gnu.org/philosophy/free-sw.html); you can redistribute it and/or modify it under the terms of the GNU General Public License (http://www.gnu.org/licenses/gpl.html) as published by the Free Software Foundation; either version 3 of the License, or (at your option) any later version.

The Random Photo Screensaver, abScreensavers.com names and logos are trademarks and may not be used in third party releases without written permission. See [list of trademarks](http://www.abscreensavers.com/random-photo-screensaver/open-source/trademarks). In short, if you release a separate version you have to change the name and logos of your screensaver.

Alternatively, Random Photo Screensaver is also available with a commercial license, which allows it to be used in closed-source projects. Contact me (http://www.abscreensavers.com/contact) for more information.

Random Photo Screensaver is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.

See http://www.abscreensavers.com for more information.

Random Photo Screensaver 3
--------------------------
The source for the previous version RPS3 written in Visual Studio C++, can be found at https://github.com/marijnkampf/Random-Photo-Screensaver/tree/RPS3. It will only be updated with bug fixes no new features are added.
