using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RPS.Tests.EndToEnd;

/// <summary>
/// A throwaway data folder for the program (RPS_DATA_FOLDER): settings.sqlite, the photo databases, logs and the
/// WebView2 data go there, never into the real AppData/ProgramData folders. Seeded with an empty photo folder and
/// update checks off, so the program neither indexes the user's Pictures nor goes online.
/// </summary>
public sealed class TestDataFolder : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "rps-e2e-" + Guid.NewGuid().ToString("N"));
    public string Photos => Path.Combine(Folder, "photos");
    public string SettingsFile => Path.Combine(Folder, "settings.sqlite");

    public TestDataFolder()
    {
        Directory.CreateDirectory(Photos);
        using var c = Open();
        var definition = typeof(RPS.Screensaver).Assembly.GetType("RPS.Constants")!
            .GetField("SettingsDefinition", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        Exec(c, (string)definition.GetType().GetMethod("CreateTableSQL")!.Invoke(definition, null)!);
        Set(c, "folders", Photos);
        Set(c, "checkUpdates", "no");
    }

    SqliteConnection Open()
    {
        var c = new SqliteConnection("Data Source=" + SettingsFile + ";Pooling=False");
        c.Open();
        return c;
    }

    static void Exec(SqliteConnection c, string sql)
    {
        using var command = new SqliteCommand(sql, c);
        command.ExecuteNonQuery();
    }

    static void Set(SqliteConnection c, string key, string value)
    {
        using var command = new SqliteCommand("INSERT OR REPLACE INTO Setting (key, value) VALUES (@k, @v)", c);
        command.Parameters.AddWithValue("@k", key);
        command.Parameters.AddWithValue("@v", value);
        command.ExecuteNonQuery();
    }

    /// <summary>Every setting stored in settings.sqlite, as text (null for NULL).</summary>
    public Dictionary<string, string?> ReadSettings()
    {
        var result = new Dictionary<string, string?>();
        using var c = Open();
        using var command = new SqliteCommand("SELECT key, value FROM Setting", c);
        using var reader = command.ExecuteReader();
        while (reader.Read()) result[reader.GetString(0)] = reader.IsDBNull(1) ? null : Convert.ToString(reader.GetValue(1));
        return result;
    }

    public void Dispose()
    {
        for (int i = 0; i < 5; i++)
        {
            try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); return; }
            catch (IOException) { Thread.Sleep(1000); } // WebView2 may still be closing its files
            catch (UnauthorizedAccessException) { Thread.Sleep(1000); }
        }
    }
}

/// <summary>
/// The real program opened as Screen Saver Settings (RPS5.exe /c) on a <see cref="TestDataFolder"/>, with its settings
/// page reachable through the Chrome DevTools Protocol. Alerts on the page are recorded instead of shown.
/// </summary>
public sealed class ConfigWindow : IDisposable
{
    static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);

    readonly Process process;
    readonly int port;
    ClientWebSocket? socket;
    int nextId;

    ConfigWindow(Process process, int port)
    {
        this.process = process;
        this.port = port;
    }

    /// <summary>Starts /c and waits until the settings are shown on the page (version filled in, filters read).</summary>
    public static ConfigWindow Open(TestDataFolder data)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "RPS5.exe");
        Assert.True(File.Exists(exe), "RPS5.exe not found next to the tests: " + exe);
        int port = FreePort();
        var start = new ProcessStartInfo(exe, "/c") { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        start.Environment["RPS_DATA_FOLDER"] = data.Folder;
        start.Environment["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"] = "--remote-debugging-port=" + port;
        var window = new ConfigWindow(Process.Start(start)!, port);
        try
        {
            window.WaitUntilLoaded();
        }
        catch
        {
            window.Dispose();
            throw;
        }
        return window;
    }

    static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    void WaitUntilLoaded()
    {
        var watch = Stopwatch.StartNew();
        string? lastError = null;
        while (watch.Elapsed < StartTimeout)
        {
            if (process.HasExited) throw new InvalidOperationException("RPS5 /c exited with code " + process.ExitCode);
            try
            {
                socket ??= Connect();
                if (socket != null &&
                    Eval<bool>("(function() { try { return typeof filters !== 'undefined' && filters.loaded === true && " +
                               "document.getElementById('version').textContent.trim().length > 0 && " +
                               "!!$.ui.fancytree.getTree('#transitionsFancyTree') && $.ui.fancytree.getTree('#transitionsFancyTree').count() > 0; } catch (e) { return false; } })()"))
                {
                    Eval<string>("window.__alerts = []; window.alert = function(m) { window.__alerts.push(String(m)); }; 'ok'");
                    return;
                }
            }
            catch (Exception e) when (e is HttpRequestException or WebSocketException or InvalidOperationException or IOException)
            {
                lastError = e.Message;
                socket?.Dispose();
                socket = null;
            }
            Thread.Sleep(500);
        }
        throw new TimeoutException("Settings page not loaded within " + StartTimeout.TotalSeconds + " s. " + lastError);
    }

    ClientWebSocket? Connect()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var targets = JArray.Parse(http.GetStringAsync("http://127.0.0.1:" + port + "/json").GetAwaiter().GetResult());
        var page = targets.FirstOrDefault(t => (string?)t["type"] == "page" && ((string?)t["url"] ?? "").Contains("config.html"));
        if (page == null) return null;
        var ws = new ClientWebSocket();
        ws.ConnectAsync(new Uri((string)page["webSocketDebuggerUrl"]!), CancellationToken.None).Wait(TimeSpan.FromSeconds(10));
        return ws;
    }

    /// <summary>Evaluates JavaScript on the settings page and returns its (JSON-serialisable) result.</summary>
    public T Eval<T>(string expression)
    {
        if (socket == null) throw new InvalidOperationException("not connected");
        int id = Interlocked.Increment(ref nextId);
        string message = JsonConvert.SerializeObject(new
        {
            id,
            method = "Runtime.evaluate",
            @params = new { expression, returnByValue = true, awaitPromise = true },
        });
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, cts.Token).GetAwaiter().GetResult();
        while (true)
        {
            var response = JObject.Parse(Receive(cts.Token));
            if ((int?)response["id"] != id) continue; // an event
            var result = response["result"]!;
            if (result["exceptionDetails"] != null)
                throw new InvalidOperationException("Page script failed: " + result["exceptionDetails"]!.ToString(Formatting.None));
            var value = result["result"]!["value"];
            return value == null || value.Type == JTokenType.Null ? default! : value.ToObject<T>()!;
        }
    }

    string Receive(CancellationToken token)
    {
        var text = new StringBuilder();
        var buffer = new byte[64 * 1024];
        WebSocketReceiveResult r;
        do
        {
            r = socket!.ReceiveAsync(buffer, token).GetAwaiter().GetResult();
            text.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
        } while (!r.EndOfMessage);
        return text.ToString();
    }

    /// <summary>Clicks Save settings; returns the alert it showed.</summary>
    public string ClickSave()
    {
        return Eval<string>("window.__alerts = []; $('#save').click(); window.__alerts.join(' | ')");
    }

    /// <summary>Closes the window with Escape, as a user does (closing saves the settings), and waits for the program to exit.</summary>
    public void CloseWithEscape()
    {
        Eval<string>("chrome.webview.postMessage({ type: 'keydown', keyCode: 27, ctrl: false, shift: false, alt: false }); 'sent'");
        socket?.Dispose();
        socket = null;
        Assert.True(process.WaitForExit(30000), "RPS5 /c did not exit after Escape");
    }

    public void Dispose()
    {
        socket?.Dispose();
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                process.WaitForExit(10000);
            }
        }
        catch (InvalidOperationException) { }
        process.Dispose();
        // WebView2's browser processes outlive the program briefly and hold the data folder
        Thread.Sleep(1500);
    }
}
