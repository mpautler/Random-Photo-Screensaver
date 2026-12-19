using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RPS_Launcher {
    static class Program {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static int Main(string[] args) {
            const string HKLM = "HKEY_LOCAL_MACHINE\\";
            const string HKCU = "HKEY_CURRENT_USER\\";
            string installOrDownload = "Please try re-installing the screensaver.";
            string appName = "Random Photo Screensaver";
            string regSubKey = "Software\\abScreensavers.com\\" + appName;
            string regName = "installFolder";
            // Installers have written the key to the 64-bit and to the 32-bit registry view, so look in both
            string installDir = ReadInstallFolder(RegistryHive.LocalMachine, regSubKey, regName)
                ?? ReadInstallFolder(RegistryHive.CurrentUser, regSubKey, regName);
            if (installDir == null) {
                MessageBox.Show("No registry entries found for " + appName + "." + Environment.NewLine +
                    "(Missing key: " + HKLM + regSubKey + "\\" + regName + Environment.NewLine +
                    "or " + HKCU + regSubKey + "\\" + regName + ")" + Environment.NewLine + Environment.NewLine +
                    installOrDownload, "No Registry Entry Found",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 3;
            }
            if (!Directory.Exists(installDir)) {
                MessageBox.Show("The " + appName + " installation folder does not exists:" + Environment.NewLine +
                    "(" + installDir + ")" + Environment.NewLine + Environment.NewLine +
                    installOrDownload, "Installation Folder Not Found",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 3;
            }
            // Find file with latest creation date
            List<FileInfo> files = Directory.GetFiles(installDir, "RPS*.exe").Select(fn => new FileInfo(fn)).OrderByDescending(f => f.CreationTimeUtc).ToList();
            if (files.Count > 0) {
                // Windows ends a screensaver by killing this process (the preview, when you click Settings or pick another
                // screensaver). A job that kills its processes when this one goes takes RPS with it; otherwise the
                // preview kept running unseen and kept WebView2's data folder busy for the settings window.
                IntPtr job = KillOnCloseJob();
                Process p = Process.Start(Convert.ToString(files[0]), String.Join(" ", args));
                if (job != IntPtr.Zero && p != null) AssignProcessToJobObject(job, p.Handle);
                p.WaitForExit();
                // Check for updated version
            } else {
                MessageBox.Show("No " + appName + " executable found in:" + Environment.NewLine +
                    "(" + installDir + ")" + Environment.NewLine + Environment.NewLine +
                    installOrDownload, appName + " Not Found",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 2;

            }
            Console.WriteLine(installDir);
            return 0;
        }

        /// <summary>A job object whose processes are killed when its last handle closes (when this process ends, however).
        /// Zero if Windows refuses one; RPS then simply runs as before.</summary>
        static IntPtr KillOnCloseJob() {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return IntPtr.Zero;
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            int size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try {
                Marshal.StructureToPtr(info, buffer, false);
                if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, buffer, (uint)size)) {
                    CloseHandle(job);
                    return IntPtr.Zero;
                }
            } finally {
                Marshal.FreeHGlobal(buffer);
            }
            return job;
        }

        const int JobObjectExtendedLimitInformation = 9;
        const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_BASIC_LIMIT_INFORMATION {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        static string ReadInstallFolder(RegistryHive hive, string subKey, string name) {
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 }) {
                try {
                    using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                    using (RegistryKey key = root.OpenSubKey(subKey)) {
                        string value = key?.GetValue(name) as string;
                        if (!String.IsNullOrEmpty(value)) return value;
                    }
                } catch (Exception) {
                    // Unreadable view: try the next one
                }
            }
            return null;
        }
    }
}
