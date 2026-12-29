#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;

namespace RPS {
    /// <summary>Puts the program in Program Files and makes the task in Windows Task Scheduler that runs it every night.</summary>
    public static class Nightly {
        public const string TaskName = "RPS Retire";

        // Program Files: only administrators can replace a program there that runs unattended
        public static string InstalledFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RPS Retire", "RPSRetire.exe");

        public static bool IsAdministrator {
            get {
                using var user = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        /// <summary>
        /// The \\server\share path of a path on a mapped drive: tasks, and windows opened as administrator, don't have
        /// the drive letters of the desktop. Other paths stay as they are.
        /// </summary>
        public static string WithoutMappedDrive(string path, Func<char, string?>? remote = null) {
            if (path.Length < 2 || path[1] != ':' || !char.IsAsciiLetter(path[0])) return path;
            string? share = (remote ?? RemotePath)(path[0]);
            return string.IsNullOrEmpty(share) ? path : share.TrimEnd('\\') + path.Substring(2);
        }

        static string? RemotePath(char drive) {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Network\" + drive);
            return key?.GetValue("RemotePath") as string;
        }

        /// <summary>
        /// The task: every day at <paramref name="time"/>, or as soon as possible after it if the computer was off.
        /// The key can only be read by the user who entered it, so it runs as that user.
        /// </summary>
        public static string TaskXml(string program, string? configFolder, TimeOnly time, string userSid, bool signedOutToo) {
            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            string arguments = "--apply" + (configFolder == null ? "" : " --config \"" + configFolder.TrimEnd('\\') + "\"");
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>" + Environment.NewLine + new XElement(ns + "Task", new XAttribute("version", "1.2"),
                new XElement(ns + "RegistrationInfo",
                    new XElement(ns + "Description", "Moves photos tagged RPS/Retire in Immich into a zip in their own folder. Problems are in " + IssueLog.FileName + ".")),
                new XElement(ns + "Triggers", new XElement(ns + "CalendarTrigger",
                    new XElement(ns + "StartBoundary", DateTime.Today.ToString("yyyy-MM-dd") + "T" + time.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)),
                    new XElement(ns + "ScheduleByDay", new XElement(ns + "DaysInterval", 1)))),
                new XElement(ns + "Principals", new XElement(ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(ns + "UserId", userSid),
                    new XElement(ns + "LogonType", signedOutToo ? "Password" : "InteractiveToken"),
                    new XElement(ns + "RunLevel", "LeastPrivilege"))),
                new XElement(ns + "Settings",
                    new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(ns + "DisallowStartIfOnBatteries", false),
                    new XElement(ns + "StopIfGoingOnBatteries", false),
                    new XElement(ns + "StartWhenAvailable", true),
                    new XElement(ns + "ExecutionTimeLimit", "PT0S")), // no limit: it would be stopped halfway
                new XElement(ns + "Actions", new XAttribute("Context", "Author"), new XElement(ns + "Exec",
                    new XElement(ns + "Command", "\"" + program + "\""),
                    new XElement(ns + "Arguments", arguments))));
        }

        /// <summary>Copies this program to Program Files; the copy there is replaced.</summary>
        public static void CopyProgram(string source, string target) {
            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return;
            // Built for development it needs the files next to it; only the published file works on its own
            if (File.Exists(Path.ChangeExtension(source, ".dll"))) throw new ArgumentException("This is a development build. Install the single file made with: dotnet publish \"RPS Retire\" -c Release");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }

        /// <summary>Makes or replaces the task. With <paramref name="signedOutToo"/>, Windows itself asks for the password here.</summary>
        public static bool CreateTask(string xml, string user, bool signedOutToo) {
            string file = Path.Combine(Path.GetTempPath(), "rps-retire-task-" + Guid.NewGuid().ToString("N") + ".xml");
            try {
                File.WriteAllText(file, xml, Encoding.Unicode);
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe")) { UseShellExecute = false };
                foreach (string a in new[] { "/Create", "/TN", TaskName, "/XML", file, "/F" }) start.ArgumentList.Add(a);
                if (signedOutToo) foreach (string a in new[] { "/RU", user, "/RP", "*" }) start.ArgumentList.Add(a);
                using Process process = Process.Start(start)!;
                process.WaitForExit();
                return process.ExitCode == 0;
            } finally {
                File.Delete(file);
            }
        }
    }
}
