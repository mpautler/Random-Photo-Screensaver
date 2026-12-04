/***
 * Based on code by brain2cpu http://u88.n24.queensu.ca/exiftool/forum/index.php?topic=5262.0
 ***/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Management;

namespace ExifTool
{
    public class Wrapper : IDisposable
    {
        private readonly string exe;
        private const string Arguments = "-fast -m -q -q -stay_open True -@ - -common_args -s -d \"%Y.%m.%d %H:%M:%S\" -t";   //-g for groups

        public enum Statuses { Stopped, Starting, Ready, Stopping };
        public Statuses Status { get; private set; }

        private int cmdCnt = 1;
        private readonly StringBuilder output = new StringBuilder();
        private readonly ProcessStartInfo psi;
        private Process proc = null;
        private readonly ManualResetEvent waitHandle = new ManualResetEvent(true);

        public string ExiftoolVersion { get; private set; }

        public Wrapper(string path = null)
        {
            if (path != null && Path.IsPathRooted(path)) {
                exe = path;
            } else {
                exe = Path.Combine(Path.GetDirectoryName(Assembly.GetEntryAssembly().Location), path);
            }
            //exe = string.IsNullOrEmpty(path) ? Path.Combine(Path.GetDirectoryName(Assembly.GetEntryAssembly().Location), ExeName) : path;
            //MessageBox.Show(exe);// + "\r\n\r\n" + Path.Combine(Path.GetDirectoryName(Assembly.GetEntryAssembly().Location), ExeName) + "\r\n" + path + "\r\n\r\n" + Assembly.GetEntryAssembly().Location);

            if (!File.Exists(exe)) {
                exe = "." + exe;
            }

            if (!File.Exists(exe))
                throw new FileNotFoundException(exe + " not found");

            psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = Arguments,
                CreateNoWindow = true,
                UseShellExecute = false,
                //StandardOutputEncoding = System.Text.Encoding.UTF8,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true
            };

            Status = Statuses.Stopped;
        }

        ~Wrapper() {
            try { this.Stop(); } catch (Exception) { }
        }

        private void OutputDataReceived(object sender, DataReceivedEventArgs e)
        {
            if(string.IsNullOrEmpty(e.Data))
                return;

            if(Status == Statuses.Starting)
            {
                ExiftoolVersion = e.Data;
                waitHandle.Set();
            }
            else
            {
                if(e.Data.ToLower() == string.Format("{{ready{0}}}", cmdCnt))
                    waitHandle.Set();
                else
                    output.AppendLine(e.Data);
            }
        }

        public bool Started() {
            return (Status == Statuses.Ready || Status == Statuses.Starting);
        }

        // Start exiftool wrapper if not started alread.
        public void Starter() {
            if (!Started()) {
                this.Start();
            }
        }

        public void Start()
        {
            if(Status != Statuses.Stopped)
                throw new InvalidOperationException("Process is not stopped");

            Status = Statuses.Starting;

            this.proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            this.proc.OutputDataReceived += OutputDataReceived;
            this.proc.Exited += proc_Exited;
            this.proc.Start();

            this.proc.BeginOutputReadLine();

            waitHandle.Reset();
            this.proc.StandardInput.WriteLine("-ver\n-execute0000");
            waitHandle.WaitOne();

            // exiftool.exe unpacks itself and runs the real exiftool as a child process, which is running by now.
            // Put both in a job that Windows closes when RPS exits, so they cannot outlive RPS even if it is killed.
            try {
                if (this.proc != null) KillOnExitJob.AddProcessTree(this.proc.Id);
            } catch (Exception e) {
                Debug.WriteLine("[ExifTool] Could not add exiftool to the job object: " + e.Message);
            }

            Status = Statuses.Ready;
        }

        //detect if process is killed
        void proc_Exited(object sender, EventArgs e)
        {
            if (this.proc != null)
            {
                this.proc.Dispose();
                this.proc = null;
            }

            Status = Statuses.Stopped;

            waitHandle.Set();
        }

        /// <summary>
        /// Kill a process, and all of its children, grandchildren, etc.
        /// </summary>
        /// <param name="pid">Process ID.</param>
        private static void KillProcessAndChildren(Process p) {
            KillProcessAndChildren(p.Id);
        }
        private static void KillProcessAndChildren(int pid) {
            ManagementObjectSearcher searcher = new ManagementObjectSearcher
              ("Select * From Win32_Process Where ParentProcessID=" + pid);
            ManagementObjectCollection moc = searcher.Get();
            foreach (ManagementObject mo in moc) {
                KillProcessAndChildren(Convert.ToInt32(mo["ProcessID"]));
            }
            try {
                Process proc = Process.GetProcessById(pid);
                proc.Kill();
            } catch (ArgumentException) {
                // Process already exited.
            } catch (System.ComponentModel.Win32Exception) {                
            }
        }

        /// <summary>
        /// Stops exiftool and the process it unpacks itself into. Safe to call in any state and more than once.
        /// Must be called explicitly: .NET (unlike .NET Framework) does not run finalizers when the app exits.
        /// </summary>
        public void Stop()
        {
            Process p = this.proc;
            if (Status == Statuses.Stopped || p == null) {
                Status = Statuses.Stopped;
                return;
            }
            Status = Statuses.Stopping;
            try {
                p.StandardInput.WriteLine("-stay_open\nFalse\n");
            } catch (Exception) {
                // Already exited or stdin closed
            }
            try {
                Wrapper.KillProcessAndChildren(p);
            } catch (Exception) {
                // Already exited
            }
            Status = Statuses.Stopped;
        }
        // TODO if mistery  System.NullReferenceException: Object reference not set to an instance of an object. exceptions keep occuring make
        // seprate method for each line in function to determine where it goes wrong.
        public string SendCommand(string cmd)
        {
            if(Status != Statuses.Ready) throw new InvalidOperationException("Process must be ready");

            waitHandle.Reset();
            this.proc.StandardInput.WriteLine("{0}\n-execute{1}", cmd, cmdCnt);
            waitHandle.WaitOne();

            cmdCnt++;

            string r = output.ToString();
            output.Clear();
            return r;
        }

        public Dictionary<string, string> FetchExifFrom(string path)
        {
            Dictionary<string, string> res = new Dictionary<string, string>();

            string sRes = SendCommand(path);
            foreach(string s in sRes.Split(new [] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = s.Split('\t');
                if(kv.Length == 2)
                    res[kv[0]] = kv[1];
                
                Debug.Assert(kv.Length == 2, "Can not parse line :'" + s + "'");
            }

            return res;
        }

        #region IDisposable Members

        public void Dispose()
        {
            Stop();
            // waitHandle is left to the GC: a background worker may still be waiting on it while RPS exits
            GC.SuppressFinalize(this);
        }

        #endregion
    }
}
