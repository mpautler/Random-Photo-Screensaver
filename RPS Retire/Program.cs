#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RPS {
    /// <summary>
    /// RPSRetire [--apply] [--limit n] [--config folder]   list (or with --apply, move) the photos tagged RPS/Retire
    /// RPSRetire setup [--config folder]                   enter the server, key and folders
    /// Exit codes: 0 done, 1 some photos were skipped or failed, 2 it couldn't run.
    /// </summary>
    static class Program {
        sealed record Settings(List<PathMapping> Folders, string ZipName);

        const string Usage = @"RPS Retire - moves photos tagged RPS/Retire in Immich into a zip in their own folder

  RPSRetire setup      Enter the Immich address, API key and folders (first time)
  RPSRetire            Show what would be moved; changes nothing
  RPSRetire --apply    Move the photos into the zip, and change their tag to RPS/Retired

  --limit <n>          Handle at most this many photos
  --config <folder>    Keep the settings and log here instead of in your user profile";

        static async Task<int> Main(string[] args) {
            Console.OutputEncoding = Encoding.UTF8;
            bool apply = false, setup = false;
            int limit = int.MaxValue;
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RPS Retire");
            for (int i = 0; i < args.Length; i++) {
                switch (args[i].ToLowerInvariant()) {
                    case "setup": setup = true; break;
                    case "--apply": apply = true; break;
                    case "--limit" when i + 1 < args.Length && int.TryParse(args[i + 1], out int n) && n > 0: limit = n; i++; break;
                    case "--config" when i + 1 < args.Length: folder = Path.GetFullPath(args[++i]); break;
                    case "--help": case "-h": case "/?": Console.WriteLine(Usage); return 0;
                    default:
                        // A mistyped option must not start a run that wasn't meant
                        Console.Error.WriteLine("Unknown option: " + args[i] + Environment.NewLine + Environment.NewLine + Usage);
                        return 2;
                }
            }
            using var stop = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
            try {
                Directory.CreateDirectory(folder);
                return setup ? await Setup(folder, stop.Token) : await Run(folder, apply, limit, stop.Token);
            } catch (OperationCanceledException) {
                Console.Error.WriteLine("Stopped. What was moved until now is complete.");
                return 2;
            } catch (Exception e) when (e is ImmichException || e is ArgumentException || e is IOException || e is UnauthorizedAccessException || e is JsonException) {
                Console.Error.WriteLine(e.Message);
                if (!setup) Log(folder, "stopped: " + e.Message);
                return 2;
            }
        }

        static async Task<int> Run(string folder, bool apply, int limit, CancellationToken cancel) {
            ImmichConnection? connection = ImmichConnection.Load(Path.Combine(folder, ImmichConnection.FileName));
            string file = Path.Combine(folder, "settings.json");
            Settings? settings = File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) : null;
            if (connection == null || settings?.Folders == null || settings.Folders.Count == 0) {
                Console.Error.WriteLine("Not set up for this Windows user yet (" + Environment.UserName + "). Run: RPSRetire setup");
                return 2;
            }
            // Two runs at the same time (a scheduled one and one by hand) would fight over the zips
            FileStream one;
            try {
                one = new FileStream(Path.Combine(folder, "running.lock"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            } catch (IOException) {
                Console.Error.WriteLine("RPS Retire is already running");
                return 2;
            }
            using (one)
            using (var client = new ImmichClient(connection.Server, connection.Key)) {
                Console.WriteLine(apply ? "Moving photos tagged " + ImmichTags.Retire + " into " + Retirer.ZipNameOrDefault(settings.ZipName)
                    : "Only showing what would be done; nothing is changed. Add --apply to move the photos.");
                var runner = new RetireRunner(client, new PathMapper(settings.Folders), settings.ZipName, apply);
                var reports = await runner.RunAsync(r => {
                    string line = (r.Outcome == RetireOutcome.Listed ? "would do" : r.Outcome.ToString().ToLowerInvariant()) + "  " + r.Path + "  " + r.Message;
                    Console.WriteLine(line);
                    if (apply) Log(folder, line);
                }, limit, cancel);
                if (apply) await Sidecars(folder, runner, cancel);
                int Count(RetireOutcome o) => reports.Count(r => r.Outcome == o);
                Console.WriteLine();
                Console.WriteLine(reports.Count == 0 ? "No photos are tagged " + ImmichTags.Retire + "."
                    : (apply ? Count(RetireOutcome.Retired) + " retired" : Count(RetireOutcome.Listed) + " would be retired") + ", " + Count(RetireOutcome.Skipped) + " skipped, " + Count(RetireOutcome.Failed) + " failed");
                return Count(RetireOutcome.Skipped) + Count(RetireOutcome.Failed) > 0 ? 1 : 0;
            }
        }

        /// <summary>
        /// Moves the .xmp files of the photos moved in this run and the last few days (see RetireRunner.SweepSidecars).
        /// </summary>
        static async Task Sidecars(string folder, RetireRunner runner, CancellationToken cancel) {
            string file = Path.Combine(folder, "moved.json");
            var moved = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            try {
                if (File.Exists(file)) foreach (var m in JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(file))!) moved[m.Key] = m.Value;
            } catch (JsonException) { }
            foreach (string path in runner.Moved) moved[path] = DateTime.UtcNow;
            foreach (string old in moved.Where(m => DateTime.UtcNow - m.Value > TimeSpan.FromDays(7)).Select(m => m.Key).ToList()) moved.Remove(old);
            File.WriteAllText(file, JsonSerializer.Serialize(moved)); // before the wait: if it is stopped now, the next run does it
            if (runner.Moved.Count > 0) await Task.Delay(TimeSpan.FromSeconds(20), cancel);
            foreach (RetireReport r in runner.SweepSidecars(moved.Keys, cancel)) {
                string line = r.Outcome.ToString().ToLowerInvariant() + "  " + r.Path + "  " + r.Message;
                Console.WriteLine(line);
                Log(folder, line);
            }
        }

        static async Task<int> Setup(string folder, CancellationToken cancel) {
            Console.WriteLine("The API key needs these permissions: asset.read, tag.read, tag.create, tag.asset. It is stored encrypted, for");
            Console.WriteLine("the Windows user " + Environment.UserName + " only: a scheduled task has to run as the same user.");
            Console.WriteLine();
            string server = ImmichClient.NormalizeServer(Ask("Immich address: "));
            string key = AskSecret("API key (not shown): ").Trim();
            if (key.Length == 0) throw new ArgumentException("No key was entered; nothing was saved");
            using var client = new ImmichClient(server, key);
            if (!await client.PingAsync(cancel)) throw new ImmichException("No Immich server answers at " + server);
            IReadOnlyList<string> granted = await client.PermissionsAsync(cancel);
            string[] missing = new[] { "asset.read", "tag.read", "tag.create", "tag.asset" }.Where(p => !granted.Contains(p) && !granted.Contains("all")).ToArray();
            if (missing.Length > 0) throw new ImmichException("The key lacks: " + string.Join(", ", missing) + "; nothing was saved");

            Console.WriteLine("Connected. Now say where this computer finds the photos. Some of their paths in Immich:");
            var sample = (await client.SearchAsync(ImmichFilter.Base(null), true, null, cancel)).Assets.Where(a => a.LibraryId != null).ToList();
            foreach (ImmichAsset a in sample.GroupBy(a => a.ParentPath).Take(5).Select(g => g.First())) Console.WriteLine("  " + a.OriginalPath);
            var mappings = new List<PathMapping>();
            while (true) {
                Console.WriteLine();
                string from = Ask(mappings.Count == 0 ? "Folder in Immich (the start of those paths, such as /mnt/photos): " : "Another folder in Immich (Enter if that was all): ").Trim();
                if (from.Length == 0) {
                    if (mappings.Count == 0) throw new ArgumentException("No folder was entered; nothing was saved");
                    break;
                }
                string to = Ask("The same folder on this computer (such as \\\\nas\\photos): ").Trim();
                if (!Path.IsPathFullyQualified(to) || !Directory.Exists(to)) { Console.WriteLine("That folder can't be reached."); continue; }
                var mapping = new PathMapping(from, to);
                var covered = sample.Select(a => new PathMapper(new[] { mapping }).Map(a.OriginalPath)).Where(p => p != null).Take(20).ToList();
                int found = covered.Count(p => File.Exists(p));
                Console.WriteLine(covered.Count == 0 ? "None of the photos looked at are in that folder in Immich." : found + " of " + covered.Count + " photos tried were found there.");
                if (found == 0 && !Ask("Use it anyway? (y/n) ").Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) continue;
                mappings.Add(mapping);
            }
            string zip = Retirer.ZipNameOrDefault(Ask("Name of the zip (Enter for " + Retirer.DefaultZipName + "): "));

            new ImmichConnection(server, key).Save(Path.Combine(folder, ImmichConnection.FileName));
            File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(new Settings(mappings, zip), new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine();
            Console.WriteLine("Saved. RPSRetire shows what would be moved; RPSRetire --apply moves it.");
            return 0;
        }

        static string Ask(string question) {
            Console.Write(question);
            return Console.ReadLine() ?? "";
        }

        static string AskSecret(string question) {
            Console.Write(question);
            if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
            var text = new StringBuilder();
            while (true) {
                ConsoleKeyInfo k = Console.ReadKey(true);
                if (k.Key == ConsoleKey.Enter) break;
                if (k.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
                else if (k.KeyChar >= ' ') text.Append(k.KeyChar);
            }
            Console.WriteLine();
            return text.ToString();
        }

        static void Log(string folder, string line) {
            try {
                string file = Path.Combine(folder, "retire.log");
                if (File.Exists(file) && new FileInfo(file).Length > 5000000) File.Move(file, Path.Combine(folder, "retire.old.log"), true);
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine);
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
