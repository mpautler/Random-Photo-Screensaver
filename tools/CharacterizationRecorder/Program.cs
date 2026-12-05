using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace RPS.Characterization {
    static class Program {
        static int Main(string[] args) {
            if (args.Length != 1) {
                Console.Error.WriteLine("Usage: CharacterizationRecorder <output baseline.json>");
                return 1;
            }
            // settings.sqlite as written by the original app; the .NET 10 tests read this file
            string fixture = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])), SettingsScenarios.FixtureFileName);
            SettingsScenarios.WriteFixture(fixture);
            SettingsScenarios.FixtureFile = fixture;

            var results = Scenarios.Run();
            string json = JsonConvert.SerializeObject(results, Formatting.Indented);
            File.WriteAllText(args[0], json + Environment.NewLine, new UTF8Encoding(false));
            Console.WriteLine("Recorded " + results.Count + " scenarios from " + typeof(jsonFolder).Assembly.Location + " to " + Path.GetFullPath(args[0]));
            return 0;
        }
    }
}
