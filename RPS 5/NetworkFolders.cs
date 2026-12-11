using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RPS {
    public enum NetworkFolderStatus { Found, NotFound, AccessDenied, Unreachable, Invalid }

    public class NetworkFolderCheck {
        public string path;
        public NetworkFolderStatus status;
        public string message;
        public bool ok => this.status == NetworkFolderStatus.Found;
    }

    /// <summary>
    /// Network folders in the settings (#18): turns what was typed into a UNC path and checks it without hanging the
    /// window when the server is asleep or gone. Never asks for credentials: a share that needs a sign-in is reported,
    /// and the user signs in once in File Explorer (Windows remembers it, and the screensaver uses the same sign-in).
    /// </summary>
    public static class NetworkFolders {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);

        static readonly char[] invalidNameChars = "<>\"|?*:".ToCharArray();

        /// <summary>
        /// A UNC path (\\server\share\folder) from what was typed or pasted: //server/share, server\share,
        /// smb://server/share, file://server/share, quotes and trailing slashes are all accepted. A local path (C:\...)
        /// is returned as is. Null if it isn't a folder path.
        /// </summary>
        public static string Normalize(string input) {
            if (input == null) return null;
            string s = input.Trim().Trim('"', '\'').Trim();
            if (s.Length == 0) return null;
            if (Regex.IsMatch(s, @"^[A-Za-z]:[\\/]")) {
                s = s.Replace('/', '\\');
                s = Regex.Replace(s, @"\\{2,}", "\\");
                return s.Length > 3 ? s.TrimEnd('\\') : s;
            }
            s = Regex.Replace(s, @"^(smb|file):", "", RegexOptions.IgnoreCase);
            s = s.Replace('/', '\\');
            string[] parts = s.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return null; // need a server and a share
            if (parts.Any(p => p.IndexOfAny(invalidNameChars) >= 0 || p.Trim().Length == 0)) return null;
            if (parts[0].Contains(' ')) return null; // computer names have no spaces
            return @"\\" + string.Join(@"\", parts.Select(p => p.Trim()));
        }

        public static bool IsNetworkPath(string path) {
            return path != null && path.StartsWith(@"\\");
        }

        /// <summary>Checks the folder on a background thread; gives up (Unreachable) after <paramref name="timeout"/>.</summary>
        public static NetworkFolderCheck Check(string input, TimeSpan? timeout = null) {
            string path = Normalize(input);
            if (path == null) {
                return new NetworkFolderCheck {
                    path = input, status = NetworkFolderStatus.Invalid,
                    message = @"That isn't a network folder. Type it as \\computer\share or \\computer\share\folder."
                };
            }
            TimeSpan wait = timeout ?? DefaultTimeout;
            var probe = Task.Run(() => Probe(path));
            if (!probe.Wait(wait)) {
                return new NetworkFolderCheck {
                    path = path, status = NetworkFolderStatus.Unreachable,
                    message = $"'{Server(path)}' didn't answer within {wait.TotalSeconds:0} seconds. Check it is switched on and connected to the network."
                };
            }
            return probe.Result;
        }

        static string Server(string path) {
            return IsNetworkPath(path) ? path.Substring(2).Split('\\')[0] : Path.GetPathRoot(path);
        }

        internal static NetworkFolderCheck Probe(string path) {
            var r = new NetworkFolderCheck { path = path };
            try {
                // Reading one entry also proves we may list the folder (Directory.Exists hides why it failed)
                using (var e = Directory.EnumerateFileSystemEntries(path).GetEnumerator()) e.MoveNext();
                r.status = NetworkFolderStatus.Found;
                r.message = $"Found '{path}'.";
            } catch (UnauthorizedAccessException) {
                Denied(r);
            } catch (DirectoryNotFoundException) {
                NotFound(r);
            } catch (IOException e) {
                switch (e.HResult & 0xFFFF) {
                    case 5: Denied(r); break;                          // ERROR_ACCESS_DENIED
                    case 1326: case 1327: case 1330: case 1331: case 1909: case 86: case 1244: // logon failure, password ...
                        r.status = NetworkFolderStatus.AccessDenied;
                        r.message = $"'{Server(path)}' needs a user name and password. Open {path} in File Explorer, sign in and tick 'Remember my credentials'; then try again. The screensaver uses the same sign-in.";
                        break;
                    case 67: // ERROR_BAD_NET_NAME: the server is there, the share isn't
                        r.status = NetworkFolderStatus.NotFound;
                        r.message = $"'{Server(path)}' answered, but has no share called '{path.Substring(2).Split('\\')[1]}'.";
                        break;
                    case 2: case 3: NotFound(r); break;
                    case 53: case 51: case 64: case 1222: case 1231: // bad net path, network unreachable, ...
                        r.status = NetworkFolderStatus.Unreachable;
                        r.message = $"Couldn't reach '{Server(path)}'. Check the name, and that it is switched on and connected to the network.";
                        break;
                    default:
                        r.status = NetworkFolderStatus.Unreachable;
                        r.message = $"Couldn't open '{path}': {e.Message}";
                        break;
                }
            } catch (Exception e) {
                r.status = NetworkFolderStatus.Unreachable;
                r.message = $"Couldn't open '{path}': {e.Message}";
            }
            return r;
        }

        static void Denied(NetworkFolderCheck r) {
            r.status = NetworkFolderStatus.AccessDenied;
            r.message = $"Windows has no permission to read '{r.path}'. Open it in File Explorer and sign in if asked (tick 'Remember my credentials'), or ask whoever shares it for read access.";
        }

        static void NotFound(NetworkFolderCheck r) {
            r.status = NetworkFolderStatus.NotFound;
            r.message = $"There is no folder '{r.path}'.";
        }

        /// <summary>The subfolders of a folder, or null if it didn't answer in time (an asleep server).</summary>
        public static string[] GetDirectories(string path, TimeSpan timeout) {
            var t = Task.Run(() => {
                try { return Directory.GetDirectories(path); } catch { return new string[0]; }
            });
            return t.Wait(timeout) ? t.Result : null;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

        /// <summary>The network path of a mapped drive ("Z:" → \\server\share), or null.</summary>
        public static string MappedDrivePath(string drive) {
            try {
                string local = drive.TrimEnd('\\');
                int length = 512;
                var sb = new StringBuilder(length);
                return WNetGetConnection(local, sb, ref length) == 0 ? sb.ToString() : null;
            } catch {
                return null;
            }
        }
    }
}
