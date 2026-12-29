#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// RPSRetire install [--time hh:mm] [--config folder]  copy it to Program Files and run it every night
    /// Exit codes: 0 done, 1 some photos were skipped or failed, 2 it couldn't run.
    /// </summary>
    public static class RetireCommand {
        sealed record Settings(List<PathMapping> Folders, string ZipName);

        const string Usage = @"RPS Retire - moves photos tagged RPS/Retire in Immich into a zip in their own folder

  RPSRetire setup      Enter the Immich address, API key and folders (first time)
  RPSRetire            Show what would be moved; changes nothing
  RPSRetire --apply    Move the photos into the zip, and change their tag to RPS/Retired
  RPSRetire install    Copy the program to Program Files and run it with --apply every night (as administrator)

  --limit <n>          Handle at most this many photos
  --time <hh:mm>       With install: when to run, 03:00 if left out
  --config <folder>    Keep the settings and log here instead of in your user profile

Problems of --apply are written to issues.log in the folder with the settings; if all goes well, nothing is.";

        /// <summary>How long Immich gets to write the .xmp files of the photos just moved.</summary>
        internal static TimeSpan SidecarDelay = TimeSpan.FromSeconds(20);

        public static async Task<int> RunAsync(string[] args) {
            bool apply = false, setup = false, install = false;
            int limit = int.MaxValue;
            TimeOnly? time = null;
            string? config = null;
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RPS Retire");
            for (int i = 0; i < args.Length; i++) {
                switch (args[i].ToLowerInvariant()) {
                    case "setup": setup = true; break;
                    case "install": install = true; break;
                    case "--time" when i + 1 < args.Length && TimeOnly.TryParseExact(args[i + 1], new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly t): time = t; i++; break;
                    case "--apply": apply = true; break;
                    case "--limit" when i + 1 < args.Length && int.TryParse(args[i + 1], out int n) && n > 0: limit = n; i++; break;
                    case "--config" when i + 1 < args.Length: folder = config = Path.GetFullPath(args[++i]); break;
                    case "--help": case "-h": case "/?": Console.WriteLine(Usage); return 0;
                    default:
                        // A mistyped option must not start a run that wasn't meant
                        Console.Error.WriteLine("Unknown option: " + args[i] + Environment.NewLine + Environment.NewLine + Usage);
                        return 2;
                }
            }
            if ((setup ? 1 : 0) + (install ? 1 : 0) + (apply ? 1 : 0) > 1 || time != null && !install) {
                Console.Error.WriteLine("These options don't go together" + Environment.NewLine + Environment.NewLine + Usage);
                return 2;
            }
            // Only --apply is run unattended; the rest is said to whoever is at the screen
            IssueLog? log = apply ? new IssueLog(folder) : null;
            using var stop = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
            try {
                Directory.CreateDirectory(folder);
                return setup ? await Setup(folder, stop.Token) : install ? Install(folder, config, time ?? new TimeOnly(3, 0)) : await Run(folder, log, limit, stop.Token);
            } catch (OperationCanceledException) {
                return Stopped(log, "Stopped. What was moved until now is complete.");
            } catch (Exception e) {
                bool expected = e is ImmichException || e is ArgumentException || e is IOException || e is UnauthorizedAccessException || e is JsonException;
                return Stopped(log, expected ? e.Message : e.ToString());
            }
        }

        /// <summary>The run couldn't start or finish.</summary>
        static int Stopped(IssueLog? log, string why) {
            Console.Error.WriteLine(why);
            log?.Add("stopped  " + why);
            return 2;
        }

        static (ImmichConnection connection, Settings settings)? Saved(string folder) {
            ImmichConnection? connection = ImmichConnection.Load(Path.Combine(folder, ImmichConnection.FileName));
            string file = Path.Combine(folder, "settings.json");
            Settings? settings = File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) : null;
            if (connection == null || settings?.Folders == null || settings.Folders.Count == 0) return null;
            return (connection, settings with { Folders = settings.Folders.Select(f => f with { Local = Nightly.WithoutMappedDrive(f.Local) }).ToList() });
        }

        static string NotSetUp => "Not set up for this Windows user yet (" + Environment.UserName + "). Run: RPSRetire setup";

        static async Task<int> Run(string folder, IssueLog? log, int limit, CancellationToken cancel) {
            bool apply = log != null;
            if (Saved(folder) is not var (connection, settings)) return Stopped(log, NotSetUp);
            // Two runs at the same time (a scheduled one and one by hand) would fight over the zips
            FileStream one;
            try {
                one = new FileStream(Path.Combine(folder, "running.lock"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            } catch (IOException) {
                return Stopped(log, "RPS Retire is already running");
            }
            using (one)
            using (var client = new ImmichClient(connection.Server, connection.Key)) {
                Console.WriteLine(apply ? "Moving photos tagged " + ImmichTags.Retire + " into " + YearlyZip.Name(settings.ZipName, DateTime.Now.Year)
                    : "Only showing what would be done; nothing is changed. Add --apply to move the photos.");
                var runner = new RetireRunner(client, new PathMapper(settings.Folders), settings.ZipName, apply);
                var reports = await runner.RunAsync(r => {
                    Console.WriteLine((r.Outcome == RetireOutcome.Listed ? "would do" : r.Outcome.ToString().ToLowerInvariant()) + "  " + r.Path + "  " + r.Message);
                    log?.Add(r);
                }, limit, cancel);
                bool sidecars = log == null || await Sidecars(folder, runner, log, cancel);
                int Count(RetireOutcome o) => reports.Count(r => r.Outcome == o);
                Console.WriteLine();
                Console.WriteLine(reports.Count == 0 ? "No photos are tagged " + ImmichTags.Retire + "."
                    : (apply ? Count(RetireOutcome.Retired) + " retired" : Count(RetireOutcome.Listed) + " would be retired") + ", " + Count(RetireOutcome.Skipped) + " skipped, " + Count(RetireOutcome.Failed) + " failed");
                return Count(RetireOutcome.Skipped) + Count(RetireOutcome.Failed) > 0 || !sidecars ? 1 : 0;
            }
        }

        /// <summary>
        /// Moves the .xmp files of the photos moved in this run and the last few days (see RetireRunner.SweepSidecars).
        /// False if one couldn't be moved.
        /// </summary>
        static async Task<bool> Sidecars(string folder, RetireRunner runner, IssueLog log, CancellationToken cancel) {
            string file = Path.Combine(folder, "moved.json");
            var moved = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            try {
                if (File.Exists(file)) foreach (var m in JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(file))!) moved[m.Key] = m.Value;
            } catch (JsonException) { }
            foreach (string path in runner.Moved) moved[path] = DateTime.UtcNow;
            foreach (string old in moved.Where(m => DateTime.UtcNow - m.Value > TimeSpan.FromDays(7)).Select(m => m.Key).ToList()) moved.Remove(old);
            File.WriteAllText(file, JsonSerializer.Serialize(moved)); // before the wait: if it is stopped now, the next run does it
            if (runner.Moved.Count > 0) await Task.Delay(SidecarDelay, cancel);
            bool ok = true;
            foreach (RetireReport r in runner.SweepSidecars(moved.Keys, cancel)) {
                Console.WriteLine(r.Outcome.ToString().ToLowerInvariant() + "  " + r.Path + "  " + r.Message);
                log.Add(r);
                ok &= r.Outcome != RetireOutcome.Failed;
            }
            return ok;
        }

        static int Install(string folder, string? config, TimeOnly time) {
            string program = Nightly.WithoutMappedDrive(Environment.ProcessPath!);
            if (!Nightly.IsAdministrator) {
                Console.Error.WriteLine("This needs a Terminal opened as administrator (right-click Start > Terminal (Admin)). Run there:");
                Console.Error.WriteLine("  & \"" + program + "\" install" + (time == new TimeOnly(3, 0) ? "" : " --time " + time.ToString("HH:mm", CultureInfo.InvariantCulture)) + (config == null ? "" : " --config \"" + config + "\""));
                return 2;
            }
            if (Saved(folder) is not var (_, settings)) {
                Console.Error.WriteLine(NotSetUp);
                Console.Error.WriteLine("If another user did the setup, install it as that user: only they can read the API key.");
                return 2;
            }
            foreach (PathMapping f in settings.Folders.Where(f => !Directory.Exists(f.Local))) Console.WriteLine("Note: " + f.Local + " can't be reached from here. If the task can't either, " + IssueLog.FileName + " will say so.");
            Console.WriteLine("The task runs as " + Environment.UserName + ". To run it when you are signed out too, Windows needs your password (not a PIN);");
            Console.WriteLine("Windows asks for it and keeps it, RPS Retire doesn't see it. Otherwise it runs only while you are signed in (a locked screen is fine).");
            bool signedOutToo = Ask("Run it when you are signed out too? (y/n) ").Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);

            using var user = System.Security.Principal.WindowsIdentity.GetCurrent();
            Nightly.CopyProgram(Environment.ProcessPath!, Nightly.InstalledFile);
            Console.WriteLine("Program: " + Nightly.InstalledFile);
            string xml = Nightly.TaskXml(Nightly.InstalledFile, config, time, user.User!.Value, signedOutToo);
            if (!Nightly.CreateTask(xml, user.Name, signedOutToo)) {
                Console.Error.WriteLine("The task wasn't made; see the message above. Run install again to retry.");
                return 2;
            }
            Console.WriteLine("Runs every day at " + time.ToString("HH:mm", CultureInfo.InvariantCulture) + " (task \"" + Nightly.TaskName + "\" in Task Scheduler).");
            Console.WriteLine("Problems: " + new IssueLog(folder).File + " (made when there is one)");
            Console.WriteLine("To try it now, which moves the tagged photos: schtasks /Run /TN \"" + Nightly.TaskName + "\"");
            return 0;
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
            Console.WriteLine("The photos go into a zip in their own folder. {Year} in its name is replaced by the year, for a new zip every year.");
            string zip = YearlyZip.Pattern(Ask("Name of the zip (Enter for " + YearlyZip.Default + "): "));

            new ImmichConnection(server, key).Save(Path.Combine(folder, ImmichConnection.FileName));
            File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(new Settings(mappings, zip), new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine();
            Console.WriteLine("Saved. RPSRetire shows what would be moved; RPSRetire --apply moves it; RPSRetire install does that every night.");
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
    }
}
