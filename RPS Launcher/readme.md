Random Photo Screensaver Launcher
=================================

The small program Windows runs as the screensaver: `C:\Windows\Random Photo Screensaver.scr`. It keeps the rest of Random Photo Screensaver 5 (RPS 5) out of the Windows folder. It reads the installation folder from the registry:

`HKEY_LOCAL_MACHINE\Software\abScreensavers.com\Random Photo Screensaver\installFolder` (or the same key under `HKEY_CURRENT_USER`)

and starts the newest `RPS*.exe` there (by creation time), so don't put other programs with such a name, like `RPSRetire.exe`, in that folder. When Windows stops the launcher, RPS 5 stops with it.

It uses .NET Framework 4.8, which is part of Windows 10 and 11. The RPS 5 installer includes it. To build only the launcher, from the repository folder:

```powershell
dotnet build "RPS Launcher\RPS Launcher\RPS Launcher.csproj" -c Release
```

See the [main readme](https://github.com/mpautler/Random-Photo-Screensaver#readme) for downloads and for building everything.
