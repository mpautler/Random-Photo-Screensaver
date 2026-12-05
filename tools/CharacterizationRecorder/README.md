# Characterization tests (original vs. .NET 10)

These tests check that the .NET 10 / WebView2 version behaves the same as the original
.NET Framework 4.7.2 release (commit `ed592b2`) for logic that both versions share.

- `RPS.Tests/Characterization/Scenarios.cs` — the scenarios. Compiled into **both** this recorder
  (against the original `RPS4.exe`) and `RPS.Tests` (against the current `RPS 4` project).
- `RPS.Tests/Characterization/SettingsScenarios.cs` — settings stored in SQLite: how values are
  stored, read back and interpreted by `getPersistantBool`/`getPersistantString`/`getOrder`. Uses temp
  files only — never the real `settings.sqlite` in AppData/ProgramData.
- `RPS.Tests/Characterization/baseline.json` — results recorded from the original build (committed).
- `RPS.Tests/Characterization/settings-original.sqlite` — a settings file written by the original app
  (created by the recorder, committed). The `Settings.fromOriginalFile.*` scenarios read it with the
  current code, which is what an upgrading user's settings go through.
- `RPS.Tests/Characterization/CharacterizationTests.cs` — one test per scenario, comparing current
  results with the baseline.

`Utils` and `Constants` are `internal`, so the scenarios call them via reflection. That way neither codebase needs to change.

## Re-recording the baseline (after adding scenarios)

Run from the repository root (PowerShell):

```powershell
# 1. Check out and build the original code next to this repo (one time)
git worktree add --detach ..\RPS-original ed592b2
& "$(& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -prerelease -find MSBuild\**\Bin\MSBuild.exe)" "..\RPS-original\RPS 4\RPS 4.csproj" -p:Configuration=Debug -p:Platform=x86 -p:PostBuildEvent= -v:m

# 2. Build the recorder against it and record
dotnet build tools\CharacterizationRecorder
.\tools\CharacterizationRecorder\bin\Debug\net472\CharacterizationRecorder.exe RPS.Tests\Characterization\baseline.json

# 3. Verify the current code
dotnet test --project RPS.Tests\RPS.Tests.csproj
```

Use `-p:OriginalBin=<folder>` on step 2 if the original build lives elsewhere.

## Rules

- Never re-record the baseline from the *current* code — it must always come from `ed592b2`.
- If a test fails, either fix the regression or, if the change is intentional, record it in
  the scenario (e.g. a separate expected value) with a comment explaining why.
- Keep `Scenarios.cs` compatible with net472: no implicit usings, no nullable annotations.
  Format results by hand (e.g. doubles with `G17`, because `R` formats differently on .NET Core 3.0+).
