# COM Visibility Fix for Monitor Forms

## Problem
When trying to run screensaver mode, Monitor forms failed to initialize WebView2 with error:
```
WebView2 Initialization Error
Failed to initialize WebView2: WebView2 initialization failed:
Type 'RPS.Monitor' has a ComVisible(false) parent.
'System.Windows.Forms.Form' in its hierarchy, therefore
QueryInterface calls for IDispatch or class interfaces are
disallowed.
```

## Root Cause
- `Monitor` class was marked with `[ComVisible(true)]` to expose methods to JavaScript
- In .NET Framework, this worked fine with the legacy WebBrowser control
- In .NET Core/.NET 10, `System.Windows.Forms.Form` is not COM visible by default
- You cannot make a derived class COM visible if its base class is not COM visible
- WebView2's `AddHostObjectToScript` requires COM-visible objects for JavaScript interop

## Solution
**Separated COM visibility from the Form class:**

1. **Removed `[ComVisible(true)]` from Monitor class** (Monitor.cs line 22)
   - Form no longer needs to be COM visible
   - Follows .NET Core/.NET 10 best practices

2. **Created `MonitorHostObject` class** (new file: MonitorHostObject.cs)
   - Dedicated COM-visible wrapper for JavaScript interop
   - Marked with `[ComVisible(true)]` and `[ClassInterface(ClassInterfaceType.AutoDual)]`
   - Wraps only the methods JavaScript actually needs:
	 - `RunningFromRPS()` - Check if running from RPS
	 - `rotateImage(int degrees)` - Rotate the displayed image
	 - `saveDebug()` - Save debug HTML output
   - Uses `Invoke()` to marshal calls back to UI thread

3. **Updated Monitor_Load** (Monitor.cs line 155)
   ```csharp
   // Before:
   await browser.InitializeAsync(this, "monitor");

   // After:
   var hostObject = new MonitorHostObject(this);
   await browser.InitializeAsync(hostObject, "monitor");
   ```

## Architecture Pattern
This follows the same pattern used for Config:
- Config form → ConfigHostObject (COM-visible wrapper)
- Monitor form → MonitorHostObject (COM-visible wrapper)

Both forms can now use WebView2 without being COM visible themselves.

## JavaScript Access
JavaScript code can still call these methods via:
```javascript
window.chrome.webview.hostObjects.monitor.RunningFromRPS();
window.chrome.webview.hostObjects.monitor.rotateImage(90);
window.chrome.webview.hostObjects.monitor.saveDebug();
```

## Files Modified
- `RPS 4/Monitor.cs` - Removed `[ComVisible(true)]`, updated `Monitor_Load`
- `RPS 4/MonitorHostObject.cs` - New COM-visible host object class

## Testing
- ✅ Build succeeds
- ✅ All tests pass (4/4)
- ✅ Monitor forms can now initialize WebView2 in .NET 10
- ✅ JavaScript interop preserved through host object pattern
