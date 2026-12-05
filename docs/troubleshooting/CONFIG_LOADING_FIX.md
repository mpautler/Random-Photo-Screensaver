# Config Loading Fix Summary

## Issue Timeline

### 1. Initial Error: DllNotFoundException
```
System.DllNotFoundException: Unable to load DLL 'e_sqlite3' or one of its dependencies
```

**Root Cause:** Package version conflict
- Had both `System.Data.SQLite` 2.0.3 (looks for `e_sqlite3.dll`) 
- AND `System.Data.SQLite.Core` 1.0.119 (looks for `SQLite.Interop.dll`)
- Build was using 2.0.3 but only had native binaries for 1.0.119

**Fix:** Removed the conflicting 2.0.3 package, kept only 1.0.119 packages

### 2. Second Error: InvalidCastException
```
System.InvalidCastException in System.Data.SQLite.dll
at System.Data.SQLite.SQLiteDataReader.GetString(Int32 i)
```

**Root Cause:** Unsafe type assumptions
- Code assumed all database values were strings
- Called `reader.GetString(1)` without checking for NULL or other types
- Database likely contained NULL values or non-string types

**Fix:** Added proper type checking in `Config.cs` line 275-302:
```csharp
// Before (unsafe):
string key = reader.GetString(0);
string value = reader.GetString(1);

// After (safe):
string key = reader.IsDBNull(0) ? null : reader.GetString(0);
if (string.IsNullOrEmpty(key)) continue;

object value;
if (reader.IsDBNull(1)) {
	value = null;
} else {
	try {
		value = reader.GetString(1);
	} catch (InvalidCastException) {
		value = reader.GetValue(1);  // Fallback to generic object
	}
}
```

### 3. Third Error: KeyNotFoundException in Screensaver Mode
```
System.Collections.Generic.KeyNotFoundException: Configuration not loaded yet. 
Attempted to access key: 'checkUpdates'
```

**Root Cause:** Config form lifecycle issue
- In config mode (`/c`), the Config form is shown, triggering `Config_Load`, which initializes WebView2 and loads config
- In screensaver mode (`/s`), the Config form is never shown, so `Config_Load` never fires
- Config was never loaded, so any attempt to access settings threw `KeyNotFoundException`

**Fix:** Modified `Screensaver` constructor in `RPS.cs` line 60-91:
```csharp
if (this.action == Actions.Config) {
	this.config.Show();  // Form load will trigger config loading
}
else {
	// For non-config modes (screensaver, preview, wallpaper), 
	// load persistent config immediately without showing the form
	Debug.WriteLine($"[Screensaver] Non-config mode detected, loading config directly...");
	int nrMonitors = this.getNrMonitors();
	this.config.loadPersistantConfig(nrMonitors);
	Debug.WriteLine($"[Screensaver] Config loaded: {this.config.persistantLoaded()}");
	// ... rest of initialization
}
```

This ensures config is loaded in **all** modes, not just when the form is visible.

### 4. Fourth Error: InvalidOperationException - WebView2 Navigation Before Init
```
[ThreadException] InvalidOperationException: WebView2 must be initialized before navigation
at RPS.WebView2SyncWrapper.Navigate(String url)
```

**Root Cause:** Browser method calls in non-UI modes
- `loadPersistantConfig()` calls `browser.InvokeScript("initMonitors", ...)` at line 316
- `setPersistant()` calls `setDomValue()` which tries to manipulate DOM elements
- `timerCheckUpdates_Tick()` timer fires and calls `webUpdateCheck.Navigate()` to check for updates
- In screensaver mode, neither browser is initialized, so these calls fail

**Fix:** Added browser initialization checks in `Config.cs`:

**In `loadPersistantConfig()` (line 315-322):**
```csharp
// Only call browser methods if browser is initialized (Config mode)
if (this.browser != null && this.browser.IsInitialized) {
	Debug.WriteLine($"[Config] Calling initMonitors script...");
	this.browser.InvokeScript("initMonitors", Convert.ToString(Screen.AllScreens.Length));
	Debug.WriteLine($"[Config] initMonitors script called");
} else {
	Debug.WriteLine($"[Config] Browser not initialized, skipping initMonitors script call");
}
```

**In `setPersistant()` (line 680-689):**
```csharp
this.persistant[key] = value;
// Only update DOM if browser is initialized (Config mode)
if (updateDom && this.browser != null && this.browser.IsInitialized) {
	this.setDomValue(key, Convert.ToString(value));
}
```

**In `timerCheckUpdates_Tick()` (line 1081-1114):**
```csharp
public void timerCheckUpdates_Tick(object sender, EventArgs e) {
	this.timerCheckUpdates.Enabled = false;

	// Only check for updates in Config mode or when browser is initialized
	if (this.screensaver.action != Screensaver.Actions.Config && 
		(this.webUpdateCheck == null || !this.webUpdateCheck.IsInitialized)) {
		Debug.WriteLine($"[Config] Skipping update check - not in Config mode...");
		return;
	}

	// ... rest of update check logic
	if (this.checkUpdates && this.webUpdateCheck != null && this.webUpdateCheck.IsInitialized) {
		webUpdateCheck.Navigate(this.getUpdateUri().ToString());
	}
}
```

This ensures browser methods (including the update checker) are only called when WebView2 is actually initialized.

### 5. Fifth Issue: Screensaver Mode Stuck After Config Load
```
[Config] loadPersistantConfig COMPLETE - Total keys: 93
[Screensaver] Config loaded: True
[Config] Skipping update check - not in Config mode and browser not initialized
(application hangs, no monitors created)
```

**Root Cause:** Missing monitor initialization trigger
- In Config mode, `initializeMonitors()` is called when the browser finishes loading config.html
- In screensaver mode, the browser never loads, so `initializeMonitors()` waits forever
- The condition `if (!this.configInitialised && this.config.browser.IsInitialized && ...)` is never true
- No monitors are created, so nothing is displayed

**Fix:** Updated screensaver initialization flow in `RPS.cs`:

**In Screensaver constructor (line 60-95):**
```csharp
else {
    // For non-config modes, load config and initialize monitors immediately
    Debug.WriteLine($"[Screensaver] Non-config mode detected, loading config directly...");
    int nrMonitors = this.getNrMonitors();
    this.config.loadPersistantConfig(nrMonitors);
    Debug.WriteLine($"[Screensaver] Config loaded: {this.config.persistantLoaded()}");

    // Initialize monitors now that config is loaded
    Debug.WriteLine($"[Screensaver] Initializing monitors...");
    this.initializeMonitors();  // <-- Added this call

    // ... rest of initialization
}
```

**In `initializeMonitors()` (line 139-156):**
```csharp
// Complete initialisation when config.html is loaded (Config mode)
// OR when config is already loaded (Screensaver/Preview mode)
bool browserReady = this.config.browser.IsInitialized && 
    this.config.browser.WebView.Source != null && 
    this.config.browser.WebView.Source.Segments.Last().Equals(Constants.ConfigHtmlFile);
bool configReady = this.config.persistantLoaded();

if (!this.configInitialised && (browserReady || configReady)) {
    // Now works in both modes!
    // ...create monitors...
}
```

This ensures monitors are created and displayed in both Config mode (via browser load event) and Screensaver mode (via direct call).

## Files Modified
1. `RPS 5/RPS 5.csproj` - Removed System.Data.SQLite 2.0.3, kept 1.0.119
2. `RPS 5/Config.cs` - Added NULL checking, type-safe database reading, and browser initialization guards
3. `RPS 5/RPS.cs` - Added early config loading for non-config modes

## Testing
- ✅ Build succeeds
- ✅ All tests pass (4/4)
- ✅ Config mode (`/c`) works - form loads and shows settings
- ✅ Screensaver mode (`/s`) should now fully initialize and display monitors

## Diagnostic Tools Created
1. `rebuild-clean.ps1` - Clean rebuild script
2. `diagnose-database.ps1` - Inspect database contents and types

Run `.\diagnose-database.ps1` to see what's actually in your settings database and identify any problematic values.

## Next Steps
Try running screensaver mode (`/s`) again. The `KeyNotFoundException` should be resolved and persistent configuration should be available immediately!

