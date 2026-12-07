#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;

namespace ExifTool {
    /// <summary>
    /// A Windows job object that kills its processes when RPS exits, however it exits (including being killed),
    /// because Windows closes the job's only handle with the RPS process.
    /// </summary>
    public static class KillOnExitJob {
        const int JobObjectExtendedLimitInformation = 9;
        const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
        const uint PROCESS_TERMINATE = 0x0001;
        const uint PROCESS_SET_QUOTA = 0x0100;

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
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int cbInfo);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        // Deliberately never closed: Windows closes it when RPS exits, which kills the processes in the job
        static readonly Lazy<IntPtr> job = new Lazy<IntPtr>(Create);

        static IntPtr Create() {
            IntPtr handle = CreateJobObject(IntPtr.Zero, null);
            if (handle == IntPtr.Zero) throw new Win32Exception();
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf(info))) {
                var error = new Win32Exception();
                CloseHandle(handle);
                throw error;
            }
            return handle;
        }

        /// <summary>Adds a process to the job. Processes it starts afterwards join the job automatically.</summary>
        public static void Add(int processId) {
            IntPtr process = OpenProcess(PROCESS_SET_QUOTA | PROCESS_TERMINATE, false, processId);
            if (process == IntPtr.Zero) throw new Win32Exception();
            try {
                if (!AssignProcessToJobObject(job.Value, process)) throw new Win32Exception();
            } finally {
                CloseHandle(process);
            }
        }

        /// <summary>Adds a process and the child processes it has already started</summary>
        public static void AddProcessTree(int processId) {
            Add(processId);
            foreach (int child in ChildProcessIds(processId)) {
                try {
                    AddProcessTree(child);
                } catch (Win32Exception) {
                    // Child already exited
                }
            }
        }

        static List<int> ChildProcessIds(int processId) {
            var ids = new List<int>();
            using (var searcher = new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Process WHERE ParentProcessId=" + processId))
            using (ManagementObjectCollection results = searcher.Get()) {
                foreach (ManagementObject mo in results) {
                    using (mo) ids.Add(Convert.ToInt32(mo["ProcessId"]));
                }
            }
            return ids;
        }
    }
}
