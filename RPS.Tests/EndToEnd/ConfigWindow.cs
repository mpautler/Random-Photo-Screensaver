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

    public string StoreFile => Path.Combine(Folder, "store.sqlite");
    public string MetaFile => Path.Combine(Folder, "meta.sqlite");

    /// <summary>
    /// A photo index as the program writes it (tables from its own definitions): <paramref name="photos"/> photos with
    /// metadata, all marked shown in this "every photo once" round.
    /// </summary>
    public void SeedIndex(int photos)
    {
        var constants = typeof(RPS.Screensaver).Assembly.GetType("RPS.Constants")!;
        string Sql(string field)
        {
            var definition = constants.GetField(field, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            return (string)definition.GetType().GetMethod("CreateTableSQL")!.Invoke(definition, null)!;
        }
        using (var store = new SqliteConnection("Data Source=" + StoreFile + ";Pooling=False"))
        {
            store.Open();
            Exec(store, Sql("FileNodesDefinition"));
            Exec(store, "CREATE TABLE IF NOT EXISTS Shown (id INTEGER PRIMARY KEY);");
            for (int i = 1; i <= photos; i++)
            {
                string path = Path.Combine(Photos, "photo" + i + ".jpg");
                using var insert = new SqliteCommand("INSERT INTO FileNodes (path, parentpath, filename) VALUES (@p, @pp, @f); INSERT INTO Shown (id) VALUES (last_insert_rowid());", store);
                insert.Parameters.AddWithValue("@p", path);
                insert.Parameters.AddWithValue("@pp", Photos + "\\");
                insert.Parameters.AddWithValue("@f", Path.GetFileName(path));
                insert.ExecuteNonQuery();
            }
        }
        using (var meta = new SqliteConnection("Data Source=" + MetaFile + ";Pooling=False"))
        {
            meta.Open();
            Exec(meta, Sql("MetadataDefinition"));
            for (int i = 1; i <= photos; i++)
            {
                using var insert = new SqliteCommand("INSERT INTO Metadata (id, `all`, taken) VALUES (@id, @all, '2020-01-01 10:00:00');", meta);
                insert.Parameters.AddWithValue("@id", i);
                insert.Parameters.AddWithValue("@all", "Model\tTest camera");
                insert.ExecuteNonQuery();
            }
        }
    }

    /// <summary>Rows in the photo index, its metadata and the "every photo once" round, and the last id handed out.</summary>
    public (long photos, long metadata, long shown, long lastId) IndexCounts()
    {
        long Scalar(SqliteConnection c, string sql)
        {
            using var command = new SqliteCommand(sql, c);
            return Convert.ToInt64(command.ExecuteScalar() ?? 0L);
        }
        using var store = new SqliteConnection("Data Source=" + StoreFile + ";Mode=ReadOnly;Pooling=False");
        store.Open();
        using var meta = new SqliteConnection("Data Source=" + MetaFile + ";Mode=ReadOnly;Pooling=False");
        meta.Open();
        return (Scalar(store, "SELECT COUNT(*) FROM FileNodes"), Scalar(meta, "SELECT COUNT(*) FROM Metadata"),
                Scalar(store, "SELECT COUNT(*) FROM Shown"), Scalar(store, "SELECT IFNULL((SELECT seq FROM sqlite_sequence WHERE name = 'FileNodes'), 0)"));
    }

    public void SetSetting(string key, string value)
    {
        using var c = Open();
        Set(c, key, value);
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
    readonly string dataFolder;
    readonly string page, ready;
    ClientWebSocket? socket;
    int nextId;

    ConfigWindow(Process process, int port, string dataFolder, string page, string ready)
    {
        this.page = page;
        this.ready = ready;
        this.process = process;
        this.port = port;
        this.dataFolder = dataFolder;
    }

    /// <summary>Starts /c and waits until the settings are shown on the page (version filled in, filters read).</summary>
    public static ConfigWindow Open(TestDataFolder data) => Open(data, "/c", "config.html",
        "(function() { try { return typeof filters !== 'undefined' && filters.loaded === true && " +
        "document.getElementById('version').textContent.trim().length > 0 && " +
        "!!$.ui.fancytree.getTree('#transitionsFancyTree') && $.ui.fancytree.getTree('#transitionsFancyTree').count() > 0; } catch (e) { return false; } })()");

    /// <summary>
    /// Starts the slideshow (RPS5.exe /s) and waits for its first photo or video. Covers the screens until disposed;
    /// the mouse is ignored, so a moving mouse doesn't end the test.
    /// </summary>
    public static ConfigWindow OpenSlideshow(TestDataFolder data)
    {
        data.SetSetting("mouseSensitivity", "none");
        data.SetSetting("wallpaperChange", "never");
        return Open(data, "/s", "monitor.html", "(function() { var m = document.querySelector('#rolodex img, #rolodex video'); return !!m && (m.tagName != 'IMG' || m.naturalWidth > 0); })()");
    }

    static ConfigWindow Open(TestDataFolder data, string arguments, string page, string ready)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "RPS5.exe");
        Assert.True(File.Exists(exe), "RPS5.exe not found next to the tests: " + exe);
        int port = FreePort();
        var start = new ProcessStartInfo(exe, arguments) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        start.Environment["RPS_DATA_FOLDER"] = data.Folder;
        start.Environment["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"] = "--remote-debugging-port=" + port;
        var window = new ConfigWindow(Process.Start(start)!, port, data.Folder, page, ready);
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
                if (socket != null && Eval<bool>(ready))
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
        throw new TimeoutException("Settings page not loaded within " + StartTimeout.TotalSeconds + " s. " + lastError + " " + Diagnose());
    }

    /// <summary>What the program shows when the page doesn't come up (a message box, no WebView2 processes, ...).</summary>
    string Diagnose()
    {
        try
        {
            process.Refresh();
            int webViews = Process.GetProcessesByName("msedgewebview2").Length;
            string text = $"[RPS5 running: {!process.HasExited}; window: '{process.MainWindowTitle}'; msedgewebview2 processes: {webViews}";
            // Was the debugging port passed to the browser, and did it open one? (WebView2 writes the port it listens on)
            foreach (string f in Directory.GetFiles(Path.Combine(dataFolder, "WebView2"), "DevToolsActivePort", SearchOption.AllDirectories))
                text += "; DevToolsActivePort: " + File.ReadAllText(f).Replace('\n', ' ').Trim();
            text += "; WEBVIEW2 env: " + string.Join(", ", Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(k => k.StartsWith("WEBVIEW2", StringComparison.OrdinalIgnoreCase)));
            try
            {
                var browser = BrowserCommandLine();
                text += "; browser: " + (browser == null ? "(not found)" : browser.Length > 600 ? browser.Substring(0, 600) : browser);
            }
            catch (Exception e)
            {
                text += "; browser: " + e.Message;
            }
            return text + "]";
        }
        catch (Exception e)
        {
            return "[" + e.Message + "]";
        }
    }

    /// <summary>The command line of this window's WebView2 browser process (the one without --type=).</summary>
    string? BrowserCommandLine()
    {
        var psi = new ProcessStartInfo("powershell.exe",
            "-NoProfile -Command \"Get-CimInstance Win32_Process -Filter \\\"Name='msedgewebview2.exe'\\\" | Where-Object { $_.CommandLine -notmatch '--type=' -and $_.CommandLine -match [regex]::Escape('" + dataFolder.Replace("'", "''") + "') } | Select-Object -First 1 -ExpandProperty CommandLine\"")
        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(15000);
        return output.Length > 0 ? output : null;
    }

    ClientWebSocket? Connect()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var targets = JArray.Parse(http.GetStringAsync("http://127.0.0.1:" + port + "/json").GetAwaiter().GetResult());
        var page = targets.FirstOrDefault(t => (string?)t["type"] == "page" && ((string?)t["url"] ?? "").Contains(this.page));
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

    /// <summary>Waits until the expression is true on the page.</summary>
    public void WaitFor(string expression, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!Eval<bool>("!!(" + expression + ")"))
        {
            Assert.True(watch.Elapsed.TotalSeconds < seconds, "Not true within " + seconds + " s: " + expression + " Page: " + Eval<string>("document.body.innerText.substring(0, 1500)"));
            Thread.Sleep(200);
        }
    }

    /// <summary>Presses a key on the page, as the program receives it.</summary>
    public void Press(int keyCode, bool ctrl = false) =>
        Eval<string>("chrome.webview.postMessage({ type: 'keydown', keyCode: " + keyCode + ", ctrl: " + (ctrl ? "true" : "false") + ", shift: false, alt: false }); 'sent'");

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
