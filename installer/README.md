# Installer

`RPS.Installer.wixproj` builds the Windows Installer package (WiX 5.0.2, restored from NuGet; nothing to install).

```powershell
dotnet build installer\RPS.Installer.wixproj -c Release
```

Output: `installer\bin\Release\RPS5-<version>-x64.msi`, with the version taken from `AssemblyFileVersion` in
`RPS 5\Properties\AssemblyInfo.cs`. To release, bump that version, build, and attach the `.msi` to a GitHub release
tagged `v<version>`; the app's update check finds it there and verifies its SHA-256.

## What it installs

| Where | What |
|---|---|
| `C:\Program Files\abscreensavers.com\Random Photo Screensaver\` (or the existing install folder) | The app, published self-contained for win-x86 (.NET 10 included, no runtime to install), its pages (`data`) and ExifTool (`vendor`) |
| `C:\Windows\Random Photo Screensaver.scr` | The launcher (.NET Framework 4.8, part of Windows 10/11). Windows runs it as the screensaver; it reads `installFolder` and starts `RPS5.exe` |
| `HKLM\Software\abScreensavers.com\Random Photo Screensaver\installFolder` | Install folder, read by the launcher and by the next version of this installer |
| Start menu, `Random Photo Screensaver` | Run, Configure, Randomise desktop background, Enable / Disable screensaver |

Settings and the photo index stay in `C:\ProgramData\Random Photo Screensaver` and are not touched by install,
upgrade or uninstall.

Requirements: 64-bit Windows 10 or 11 (x64 or ARM64) and the Microsoft Edge WebView2 Runtime (part of Windows 11 and
current Windows 10); setup stops with a download link if WebView2 is missing.

## Upgrading the original 4.x install

The original abScreensavers.com installer (NSIS) is upgraded in place:
- the install folder comes from the registry, so the screensaver setting (`SCRNSAVE.EXE`), settings and photo index
  keep working;
- the launcher and Start menu shortcuts are replaced; files the new version doesn't use are removed
  (`System.Data.SQLite.dll`, `x86`/`x64\SQLite.Interop.dll`, `RPS4.exe.config`, the old uninstaller, readme, tiles and
  website links), as is the old "Programs and Features" entry;
- `vendor\exiftool.exe` gets version 65535.0.0.0 in the MSI (`Set-MsiFileVersion.ps1`, run after the build), because
  the old 9.72 file (9.7.2.0) has a higher version than the current ExifTool launcher (1.6) and Windows Installer would
  otherwise keep it.

The old copy of the pages in `C:\ProgramData\Random Photo Screensaver\data` is left alone and no longer used; a
customised `css\_custom.monitor.css` there would need copying into the install folder's `data\css`.

Later versions of this MSI upgrade it with `MajorUpgrade` (same `UpgradeCode`), removing the previous version first.

## Notes

- WiX 5 is used on purpose: MS-RL licensed without the Open Source Maintenance Fee (WiX 6+) or EULA (WiX 7).
- The package is x64 so it can write the 64-bit registry view and Program Files, where the original installer put RPS;
  the app itself is x86.
- Setup starts at once and shows only progress and a last page (`UI.wxs`, pictures in `ui`) with "Open the settings
  now", checked by default, after a new install and after an upgrade. The settings open as the user who started the
  setup, not elevated. Silent installs (`/qn`, `/qb`) show no page and don't open the settings.
- `Manufacturer` is a placeholder until branding and licensing are decided.
- Verified: upgrade of an installed 4.5 on a second PC (log: install folder found, old files and the old uninstall
  entry removed, `RPS5.exe`, `exiftool.exe` and the launcher replaced).
