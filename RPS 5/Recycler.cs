#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace RPS {
    /// <summary>Outcome of deleting a file with the Delete key.</summary>
    public sealed class RecycleResult {
        /// <summary>The file is gone (in the Recycle Bin, or deleted for good when <see cref="Permanent"/>).</summary>
        public bool Success { get; init; }
        public bool Permanent { get; init; }
        /// <summary>For the user: what happened, or why nothing changed.</summary>
        public string Message { get; init; } = "";
    }

    /// <summary>
    /// The Delete key's "Move to the Recycle Bin": moves the file without any Windows dialog (a dialog from the
    /// slideshow sits behind the full-screen window, and Cancel on Windows' "File Access Denied" didn't stop the old
    /// retry loop: #19). A file that is only locked for a moment (still being read) is tried again a few times; a
    /// folder without permission is reported straight away.
    /// Network shares, mapped network drives and removable drives have no Recycle Bin: Windows deletes from them
    /// permanently, so <see cref="HasRecycleBin"/> lets the caller ask first.
    /// </summary>
    public static class Recycler {
        public const int DefaultAttempts = 5;

        /// <summary>Whether a file deleted from this path goes to the Recycle Bin (local fixed drives only).</summary>
        public static bool HasRecycleBin(string path) {
            try {
                string full = Path.GetFullPath(path);
                if (full.StartsWith(@"\\", StringComparison.Ordinal)) return false; // \\server\share or \\?\
                string? root = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(root)) return false;
                return new DriveInfo(root).DriveType == DriveType.Fixed;
            } catch (Exception) {
                return false;
            }
        }

        /// <summary>
        /// Deletes <paramref name="path"/>: to the Recycle Bin, or permanently when <paramref name="permanent"/> (for
        /// drives without one; the caller has asked). Never shows a dialog.
        /// </summary>
        public static RecycleResult Delete(string path, bool permanent, int attempts = DefaultAttempts, TimeSpan? retryDelay = null) {
            string name = Path.GetFileName(path);
            TimeSpan delay = retryDelay ?? TimeSpan.FromSeconds(1);
            string? error = null;
            for (int attempt = 1; attempt <= Math.Max(1, attempts); attempt++) {
                if (!File.Exists(path)) {
                    return attempt == 1
                        ? new RecycleResult { Success = false, Message = "'" + name + "' was already gone" }
                        : Done(name, permanent);
                }
                bool locked;
                error = permanent ? DeleteNow(path, out locked) : MoveToRecycleBin(path, out locked);
                if (!File.Exists(path)) return Done(name, permanent);
                if (!locked) break;                 // no permission, read-only share, ...: trying again won't help
                if (attempt < attempts) Thread.Sleep(delay);
            }
            return new RecycleResult { Success = false, Permanent = permanent, Message = "'" + name + "' was not deleted: " + (error ?? "it is still there") };
        }

        static RecycleResult Done(string name, bool permanent) => new RecycleResult {
            Success = true, Permanent = permanent,
            Message = permanent ? "Deleted '" + name + "' (permanently: this drive has no Recycle Bin)" : "Moved '" + name + "' to the Recycle Bin",
        };

        static string? DeleteNow(string path, out bool locked) {
            locked = false;
            try {
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                File.Delete(path);
                return null;
            } catch (UnauthorizedAccessException) {
                return NoPermission(path);
            } catch (IOException e) {
                locked = IsLocked(path);
                return locked ? "it is in use" : e.Message;
            }
        }

        static string? MoveToRecycleBin(string path, out bool locked) {
            locked = false;
            int code;
            try {
                code = ShellDelete(path);
            } catch (Exception e) {
                return e.Message;
            }
            if (code == 0 && !File.Exists(path)) return null;
            // Why it's still there: in use (worth another try), no permission, or something else
            if (IsLocked(path)) { locked = true; return "it is in use"; }
            string? access = Retirer.CheckFolderAccess(Path.GetDirectoryName(path) ?? path);
            if (access != null) return access;
            if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) return "the file is read-only";
            return "Windows couldn't move it to the Recycle Bin (error 0x" + code.ToString("X") + ")";
        }

        static string NoPermission(string path) => "No permission to change files in '" + Path.GetDirectoryName(path) + "'";

        /// <summary>Whether another program has the file open so it can't be deleted (sharing violation).</summary>
        static bool IsLocked(string path) {
            try {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                return false;
            } catch (IOException e) {
                int win32 = e.HResult & 0xFFFF;
                return win32 == 32 || win32 == 33; // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
            } catch (Exception) {
                return false;
            }
        }

        // SHFileOperation with every kind of UI turned off. The shell wants an STA thread, so it runs on one.
        const uint FO_DELETE = 3;
        const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040, FOF_NOERRORUI = 0x0400;

        static int ShellDelete(string path) {
            int code = -1;
            Exception? failure = null;
            var thread = new Thread(() => {
                try { code = ShellDeleteOnThisThread(Path.GetFullPath(path)); } catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            thread.Join();
            if (failure != null) throw failure;
            return code;
        }

        static int ShellDeleteOnThisThread(string fullPath) {
            ushort flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT;
            string from = fullPath + "\0"; // the list ends with two NULs; the marshaller adds the second
            if (IntPtr.Size == 4) {
                var op = new SHFILEOPSTRUCT32 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                int r = SHFileOperation32(ref op);
                return r == 0 && op.fAnyOperationsAborted != 0 ? -2 : r;
            } else {
                var op = new SHFILEOPSTRUCT64 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                int r = SHFileOperation64(ref op);
                return r == 0 && op.fAnyOperationsAborted != 0 ? -2 : r;
            }
        }

        // The struct is packed on 32-bit Windows (shellapi.h: pshpack1.h), naturally aligned on 64-bit
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        struct SHFILEOPSTRUCT32 {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string? pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string? lpszProgressTitle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT64 {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string? pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string? lpszProgressTitle;
        }

        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 op);

        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 op);
    }
}
