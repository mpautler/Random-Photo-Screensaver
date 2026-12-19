using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace RPS.Tests.Runtime;

/// <summary>
/// Runtime tests that host a real WebView2 in a small off-screen window on its own STA/UI thread.
/// They need the WebView2 Runtime (included in Windows 11).
/// </summary>
[System.Runtime.InteropServices.ComVisible(true)]
[System.Runtime.InteropServices.ClassInterface(System.Runtime.InteropServices.ClassInterfaceType.AutoDual)]
public class TestHostObject
{
    public string Echo(string value) => value;
}

public class WebView2SyncWrapperTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(30);

    // A WebView2 data folder of the tests' own: not the installed program's (in LocalAppData), which WebView2 refuses
    // to share while that program is open (0x8007139F), and which tests shouldn't write to anyway
    static WebView2SyncWrapperTests()
    {
        WebView2Helper.UserDataFolderOverride ??= Path.Combine(Path.GetTempPath(), "rps-tests-webview2");
    }

    /// <summary>
    /// Runs <paramref name="onPageLoaded"/> on the UI thread once a page has loaded in a WebView2 wrapped by
    /// WebView2SyncWrapper, exactly as Monitor/Config do from their NavigationCompleted handlers.
    /// Returns false if the UI thread did not finish within the watchdog (i.e. it deadlocked).
    /// </summary>
    private static bool RunOnWebView(Func<WebView2SyncWrapper, Task<string?>> onPageLoaded, out string? result, out Exception? error)
        => RunOnWebView(onPageLoaded, null, null, "<html><body><div id='x'>hello</div></body></html>", out result, out error);

    private static bool RunOnWebView(Func<WebView2SyncWrapper, Task<string?>> onPageLoaded, object? hostObject,
        Func<WebView2SyncWrapper, Task>? beforeNavigate, string html, out string? result, out Exception? error)
    {
        string? r = null;
        Exception? err = null;
        var thread = new Thread(() =>
        {
            using var form = new Form
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-3000, -3000),
                Size = new Size(200, 200),
            };
            var webView = new WebView2 { Dock = DockStyle.Fill };
            form.Controls.Add(webView);
            var wrapper = new WebView2SyncWrapper(webView);

            form.Load += async (_, _) =>
            {
                try
                {
                    await wrapper.InitializeAsync(hostObject, "test");
                    if (beforeNavigate != null) await beforeNavigate(wrapper);
                    // Same pattern as Monitor/Config: NavigationCompleted only reads the event args and
                    // BeginInvokes the page work, which then makes synchronous wrapper calls.
                    var done = new TaskCompletionSource<string?>();
                    webView.NavigationCompleted += (_, e) =>
                    {
                        bool isSuccess = e.IsSuccess;
                        form.BeginInvoke(new Action(async () =>
                        {
                            try
                            {
                                Assert.True(isSuccess, "navigation failed");
                                done.TrySetResult(await onPageLoaded(wrapper));
                            }
                            catch (Exception ex)
                            {
                                done.TrySetException(ex);
                            }
                        }));
                    };
                    webView.CoreWebView2.NavigateToString(html);
                    r = await done.Task;
                }
                catch (Exception ex)
                {
                    err = ex;
                }
                finally
                {
                    form.Close();
                }
            };
            Application.Run(form);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true; // a deadlocked UI thread must not keep the test host alive
        thread.Start();
        bool finished = thread.Join(Watchdog);
        result = r;
        error = err;
        return finished;
    }

    [Fact]
    public void AsyncExecuteScript_ReturnsResult()
    {
        // Control: proves WebView2 itself works in this environment, so a failure below is the wrapper's fault.
        bool finished = RunOnWebView(async w => await w.CoreWebView2.ExecuteScriptAsync("1+1"), out var result, out var error);

        Assert.True(finished, "async ExecuteScriptAsync did not complete");
        Assert.Null(error);
        Assert.Equal("2", result);
    }

    [Fact]
    public void SyncExecuteScript_OnUiThread_DoesNotDeadlock()
    {
        // Monitor.WebView_NavigationCompleted calls browser.ExecuteScript(...) / InvokeScript(...) synchronously.
        bool finished = RunOnWebView(w => Task.FromResult<string?>(w.ExecuteScript("1+1")), out var result, out var error);

        Assert.True(finished, $"WebView2SyncWrapper.ExecuteScript blocked the UI thread for over {Watchdog.TotalSeconds}s (deadlock)");
        Assert.Null(error);
        Assert.Equal("2", result);
    }

    [Fact]
    public void ExternalShim_ReturnsValuesSynchronously_DuringPageLoad()
    {
        // config.js/monitor.js use IE's window.external synchronously while the page loads, e.g.
        // JSON.parse(window.external.getInitialFoldersJSON(0)) and checks in window.onload.
        const string page = @"<html><body><script>
            window.__inline = typeof window.external.Echo === 'function' ? JSON.parse(window.external.Echo('[1,2]')).length : 'missing';
            window.onload = function() { window.__onload = window.external.Echo('onload'); };
        </script></body></html>";

        bool finished = RunOnWebView(
            w => Task.FromResult<string?>(w.ExecuteScript("JSON.stringify([window.__inline, window.__onload])")),
            new TestHostObject(),
            w => w.AddScriptOnDocumentCreatedAsync(WebView2Helper.BuildExternalShimScript("test", typeof(TestHostObject))),
            page, out var result, out var error);

        Assert.True(finished, "page with window.external calls did not finish");
        Assert.Null(error);
        Assert.Equal("\"[2,\\\"onload\\\"]\"", result);
    }

    [Fact]
    public void Elements_BehaveLikeLegacyHtmlElement()
    {
        // Config.setDomValue/setPersistant rely on the legacy WebBrowser semantics: GetElementById returns null for
        // a missing element, TagName is the tag, GetAttribute returns "" if missing, and setting checked/value
        // changes the live control even after the user changed it.
        const string page = @"<html><body>
            <div id='x'>hello</div>
            <input id='cb' type='checkbox' checked />
            <input id='txt' value='initial' />
        </body></html>";

        bool finished = RunOnWebView(w =>
        {
            var parts = new List<string>();
            parts.Add("missing=" + (w.GetElementById("sequentialStartImageId") == null));
            var div = w.GetElementById("x");
            parts.Add("div=" + (div != null) + "," + div?.TagName + "," + div?.InnerText);
            var txt = w.GetElementById("txt")!;
            parts.Add("type='" + txt.GetAttribute("type") + "'");

            // the user unticks the box, then the app ticks it again (e.g. setPersistant from a shortcut key)
            w.ExecuteScript("document.getElementById('cb').checked = false");
            var cb = w.GetElementById("cb")!;
            cb.SetAttribute("checked", "true");
            parts.Add("checked=" + w.ExecuteScript("document.getElementById('cb').checked"));
            cb.SetAttribute("checked", "");
            parts.Add("unchecked=" + w.ExecuteScript("document.getElementById('cb').checked"));

            w.ExecuteScript("document.getElementById('txt').value = 'typed'");
            txt.SetAttribute("value", "set");
            parts.Add("value=" + w.ExecuteScript("document.getElementById('txt').value"));
            return Task.FromResult<string?>(string.Join(";", parts));
        }, null, null, page, out var result, out var error);

        Assert.True(finished, "element calls did not finish");
        Assert.Null(error);
        Assert.Equal("missing=True;div=True,DIV,hello;type='';checked=true;unchecked=false;value=\"set\"", result);
    }

    [Fact]
    public void ApplySettingsToPage_ShowsSavedSettings_AndReturnsPageDefaults()
    {
        // Config.applyPersistantToPage: saved settings go into the settings page's controls (the legacy
        // loadPersistantConfig did this through the IE DOM); controls without a saved setting report their default.
        const string page = @"<html><body>
            <input type='number' id='timeout' value='10' />
            <input type='checkbox' id='videosMute' checked />
            <input type='checkbox' id='saved0' checked />
            <input type='checkbox' id='newBox' />
            <div id='clockM1'><input type='radio' name='clockM1' value='none' checked /><input type='radio' name='clockM1' value='current' /></div>
            <div id='orderG'><input type='radio' name='order' value='random' checked /><input type='radio' name='order' value='sequential' /></div>
            <textarea id='folders'></textarea>
            <textarea id='clockFormatM1'>HH:mm:ss</textarea>
            <select id='mouseSensitivity'><option value='high'>h</option><option value='medium'>m</option></select>
        </body></html>";
        var script = (string)typeof(RPS.Config).GetField("ApplySettingsToPageScript", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        const string settings = @"{""timeout"":""25"",""videosMute"":""False"",""saved0"":""0"",""clockM1"":""current"",""folders"":""C:\\Photos &amp; more"",""mouseSensitivity"":""medium"",""filters"":""x""}";
        const string decoded = @"{""timeout"":""25"",""videosMute"":""False"",""saved0"":""0"",""clockM1"":""current"",""folders"":""C:\\Photos & more"",""mouseSensitivity"":""medium"",""filters"":""x""}";

        bool finished = RunOnWebView(w =>
        {
            string defaults = w.ExecuteScript(script + "(" + settings + ", " + decoded + ")");
            string dom = w.ExecuteScript(@"JSON.stringify([document.getElementById('timeout').value,
                document.getElementById('videosMute').checked, document.getElementById('saved0').checked,
                document.querySelector('input[name=clockM1]:checked').value, document.getElementById('folders').value,
                document.getElementById('mouseSensitivity').value])");
            return Task.FromResult<string?>(defaults + "|" + dom);
        }, null, null, page, out var result, out var error);

        Assert.True(finished, "script did not finish");
        Assert.Null(error);
        var parts = result!.Split('|');
        Assert.Equal(@"[[""newBox"",false,""checkbox""],[""order"",""random"",""radio""],[""clockFormatM1"",""HH:mm:ss"",""textarea""]]", parts[0]);
        Assert.Equal(@"""[\""25\"",false,false,\""current\"",\""C:\\\\Photos & more\"",\""medium\""]""", parts[1]);
    }

    [Fact]
    public void SyncInvokeScript_OnUiThread_DoesNotDeadlock()
    {
        bool finished = RunOnWebView(w => Task.FromResult<string?>(Convert.ToString(w.InvokeScript("String", "abc"))), out var result, out var error);

        Assert.True(finished, $"WebView2SyncWrapper.InvokeScript blocked the UI thread for over {Watchdog.TotalSeconds}s (deadlock)");
        Assert.Null(error);
        // Like the legacy WebBrowser.InvokeScript: the JavaScript string itself, not its JSON encoding
        Assert.Equal("abc", result);
    }
}
