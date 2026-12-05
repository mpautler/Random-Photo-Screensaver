# Monitor Display Issue - Troubleshooting

## Resolution (root cause found)

The diagnosis below ("JavaScript is not running") was wrong: the ticking clock shows `monitor.js` ran.
The real causes:

1. **UI thread deadlock.** `Monitor.WebView_NavigationCompleted` made synchronous calls through
   `WebView2SyncWrapper` (`ExecuteScript`/`InvokeScript` → `task.GetAwaiter().GetResult()`).
   WebView2 completes async calls through the UI thread's message loop, and it holds back its callbacks
   while one of its own event handlers is still running. The first call (injecting the `window.external`
   shim) never returned, so body classes, `defaultShowHide()`, `showImage()` and the timer never ran.
   - Fix: the wrapper processes UI messages while waiting (`WaitPumpingMessages`), and the Monitor/Config
     `NavigationCompleted` handlers `BeginInvoke` their page setup so it runs after the handler returns.
   - Regression tests: `RPS.Tests/Runtime/WebView2SyncWrapperTests.cs` (without the fix, both sync
     tests time out after 30 s).
2. **Placeholders not cleared.** `monitor.js` `window.onload` checked `window.external.RunningFromRPS`,
   but the shim is injected after `onload`. It now checks `window.chrome.webview.hostObjects.monitor`.

Not yet confirmed by running the real screensaver (`/s`).

---

## Original notes

## Current Status
✅ Monitor forms are creating and showing
✅ WebView2 is initializing without COM errors
✅ HTML is loading (we see the structure with placeholders)
⚠️ JavaScript is not running or resources aren't loading
⚠️ Images are not displaying

## Symptoms from Screenshot
- Screen shows "#Loading#" text (from monitor.html line 21)
- Other placeholders visible: "#debug#", "#showInfo#", "#metadata#"
- File path shown at top: "C:\my pics\sub\folder\filename.jpg"
- Time displayed: "16:21:58"
- These placeholders should be replaced/hidden by JavaScript

## Diagnosis
The HTML structure is loading, but JavaScript files are not executing. This suggests:
1. Scripts aren't loading from the virtual host (`rps.local`)
2. CSP or CORS might be blocking script execution
3. Virtual host path might be incorrect

## Virtual Host Setup
Both Config and Monitor use identical virtual host setup:
```csharp
string dataFolder = Path.GetDirectoryName(Constants.getDataFolder(Constants.MonitorHtmlFile));
this.webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
	"rps.local", 
	dataFolder, 
	Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
browser.Navigate($"https://rps.local/{Constants.MonitorHtmlFile}");
```

## Scripts That Need to Load
From monitor.html:
- vendor/jquery-1.11.1.min.js
- vendor/jquery-ui.min.js
- vendor/moment.js
- vendor/jquery.waitforimages.min.js
- js/_monitor.js
- js/monitor.js

## Added Debug Logging
Added debug output to Monitor_Load to trace:
- WebView2 initialization
- Data folder path resolution
- Virtual host mapping setup
- Navigation URL

## Next Steps
1. Run screensaver mode and check debug output
2. Verify data folder path is correct
3. Check if virtual host is serving files
4. May need to check browser console for JavaScript errors
5. Ensure all data/**/*.* files are being copied to output

## Files Modified
- Monitor.cs - Added debug logging to Monitor_Load method
