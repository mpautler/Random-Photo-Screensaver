#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RPS {
    /// <summary>
    /// A release of this fork on GitHub, reduced to what the update check needs.
    /// </summary>
    public class UpdateRelease {
        public Version Version = new Version();
        public string Tag = "";
        public bool Prerelease;
        /// <summary>The release page on github.com (always https)</summary>
        public string PageUrl = "";
        /// <summary>Installer asset (.msi or .exe); null when the release has none</summary>
        public string? AssetName;
        public string? AssetUrl;
        public long AssetSize;
        /// <summary>Lower-case hex SHA-256 of the installer; null when unknown</summary>
        public string? Sha256;
        /// <summary>Asset holding the checksum (e.g. setup.exe.sha256 or SHA256SUMS), used when GitHub gives no digest</summary>
        public string? ChecksumAssetUrl;

        public bool HasInstaller { get { return this.AssetUrl != null; } }
        /// <summary>Only an installer with a known SHA-256 may be downloaded and run</summary>
        public bool CanVerify { get { return this.HasInstaller && this.Sha256 != null; } }
    }

    /// <summary>
    /// Checks this fork's GitHub Releases over HTTPS and downloads installers, verifying their SHA-256.
    /// Replaces the legacy check, which read an HTML page from the original project's site over HTTP.
    /// </summary>
    public static class UpdateChecker {
        public const string ApiBase = "https://api.github.com/repos/";
        public static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

        static readonly string[] InstallerExtensions = { ".msi", ".exe" };
        static readonly Regex Sha256Hex = new Regex("^[0-9a-f]{64}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex VersionInTag = new Regex(@"^[^\d]*(\d+(?:\.\d+){0,3})", RegexOptions.CultureInvariant);

        static readonly Lazy<HttpClient> client = new Lazy<HttpClient>(() => {
            // Redirects to GitHub's asset storage are followed; HttpClient never follows https -> http
            var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 });
            c.Timeout = Timeout.InfiniteTimeSpan; // per call, via CancellationToken
            // GitHub requires a User-Agent; keep it generic
            c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RandomPhotoScreensaver", Constants.getNiceVersion()));
            return c;
        });

        public static string ReleasesUrl(string repository) {
            return ApiBase + repository + "/releases?per_page=30";
        }

        /// <summary>Download URLs must point at this repository's releases on github.com</summary>
        public static string DownloadPrefix(string repository) {
            return "https://github.com/" + repository + "/releases/download/";
        }

        /// <summary>"v5.1.0", "5.1", "release-5.1.0.2" or "v5.1.0-beta.1" to a four-part Version; null if none</summary>
        public static Version? ParseVersion(string? tag) {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            Match m = VersionInTag.Match(tag.Trim());
            if (!m.Success) return null;
            int[] parts = m.Groups[1].Value.Split('.').Select(p => int.TryParse(p, out int n) ? n : -1).ToArray();
            if (parts.Any(p => p < 0)) return null;
            return new Version(parts[0], parts.Length > 1 ? parts[1] : 0, parts.Length > 2 ? parts[2] : 0, parts.Length > 3 ? parts[3] : 0);
        }

        /// <summary>True for semver-style prerelease tags: "v5.2.0-beta.1", "5.2-rc1"</summary>
        public static bool IsPrereleaseTag(string? tag) {
            if (string.IsNullOrWhiteSpace(tag)) return false;
            Match m = VersionInTag.Match(tag.Trim());
            return m.Success && tag.Trim().Length > m.Length && tag.Trim()[m.Length] == '-';
        }

        /// <summary>GitHub's asset digest ("sha256:&lt;hex&gt;") to lower-case hex; null for other algorithms or bad values</summary>
        public static string? ParseDigest(string? digest) {
            if (string.IsNullOrEmpty(digest)) return null;
            const string prefix = "sha256:";
            if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            string hex = digest.Substring(prefix.Length).Trim();
            return Sha256Hex.IsMatch(hex) ? hex.ToLowerInvariant() : null;
        }

        /// <summary>
        /// Finds the checksum for <paramref name="fileName"/> in a checksum file: either a bare hash, or
        /// sha256sum-style lines ("&lt;hex&gt;  name" or "&lt;hex&gt; *name").
        /// </summary>
        public static string? ParseChecksumFile(string? content, string? fileName) {
            if (string.IsNullOrEmpty(content)) return null;
            string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToArray();
            foreach (string line in lines) {
                string[] parts = line.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
                if (!Sha256Hex.IsMatch(parts[0])) continue;
                if (parts.Length == 1) {
                    if (lines.Length == 1) return parts[0].ToLowerInvariant();
                    continue;
                }
                string name = parts[1].Trim().TrimStart('*');
                if (string.Equals(Path.GetFileName(name), fileName, StringComparison.OrdinalIgnoreCase)) return parts[0].ToLowerInvariant();
            }
            return null;
        }

        /// <summary>True if the file exists and its SHA-256 equals <paramref name="sha256"/> (hex, any case)</summary>
        public static bool VerifySha256(string path, string? sha256) {
            if (string.IsNullOrEmpty(sha256) || !File.Exists(path)) return false;
            byte[] expected;
            try {
                expected = Convert.FromHexString(sha256.Trim());
            } catch (FormatException) {
                return false;
            }
            if (expected.Length != 32) return false;
            using (var stream = File.OpenRead(path)) {
                return CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), expected);
            }
        }

        static bool IsInstaller(string name) {
            return InstallerExtensions.Any(ext => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
        }

        static bool IsChecksumFor(string checksumName, string installerName) {
            return string.Equals(checksumName, installerName + ".sha256", StringComparison.OrdinalIgnoreCase)
                || string.Equals(checksumName, "SHA256SUMS", StringComparison.OrdinalIgnoreCase)
                || string.Equals(checksumName, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)
                || string.Equals(checksumName, "checksums.txt", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>One release object from the GitHub API; null for drafts and tags without a version</summary>
        public static UpdateRelease? ParseRelease(JToken? release, string repository) {
            if (release == null || release.Type != JTokenType.Object) return null;
            if ((bool?)release["draft"] == true) return null;
            string? tag = (string?)release["tag_name"];
            Version? version = ParseVersion(tag);
            if (tag == null || version == null) return null;

            var result = new UpdateRelease {
                Version = version,
                Tag = tag,
                // Also a prerelease when the tag has a suffix such as "-beta.1" or "-rc1", even if GitHub isn't told so
                Prerelease = (bool?)release["prerelease"] == true || IsPrereleaseTag(tag),
                PageUrl = (string?)release["html_url"] ?? "",
            };
            if (!result.PageUrl.StartsWith("https://github.com/" + repository + "/", StringComparison.OrdinalIgnoreCase)) {
                result.PageUrl = "https://github.com/" + repository + "/releases";
            }

            string prefix = DownloadPrefix(repository);
            var assets = (release["assets"] as JArray ?? new JArray()).OfType<JObject>()
                .Select(a => new { Name = (string?)a["name"] ?? "", Url = (string?)a["browser_download_url"] ?? "", Size = (long?)a["size"] ?? 0, Digest = (string?)a["digest"] })
                .Where(a => a.Name.Length > 0 && a.Url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Prefer .msi over .exe; Path.GetFileName guards against odd names, since the name becomes a local file name
            var installer = InstallerExtensions
                .Select(ext => assets.FirstOrDefault(a => a.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(a.Name) == a.Name))
                .FirstOrDefault(a => a != null);
            if (installer != null) {
                result.AssetName = installer.Name;
                result.AssetUrl = installer.Url;
                result.AssetSize = installer.Size;
                result.Sha256 = ParseDigest(installer.Digest);
                if (result.Sha256 == null) {
                    var checksum = assets.Where(a => !IsInstaller(a.Name) && IsChecksumFor(a.Name, installer.Name))
                        .OrderBy(a => a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                        .FirstOrDefault();
                    result.ChecksumAssetUrl = checksum?.Url;
                }
            }
            return result;
        }

        /// <summary>
        /// The newest release in a GitHub "list releases" response. Prereleases count only when
        /// <paramref name="includePrereleases"/> is set (the "beta and release candidate" setting).
        /// </summary>
        public static UpdateRelease? SelectLatest(string releasesJson, string repository, bool includePrereleases) {
            JToken root = JToken.Parse(releasesJson);
            IEnumerable<JToken> items = root is JArray array ? array : new[] { root };
            return items.Select(r => ParseRelease(r, repository))
                .OfType<UpdateRelease>()
                .Where(r => includePrereleases || !r.Prerelease)
                .OrderByDescending(r => r.Version)
                .FirstOrDefault();
        }

        /// <summary>
        /// Same rules as the legacy check: an ignored version raises the bar, and without the beta setting the
        /// revision number (used for beta and release candidate builds) is not counted.
        /// </summary>
        public static bool IsNewer(Version? current, Version? update, Version? ignored, bool includeRevisions) {
            if (current == null || update == null) return false;
            Version compareTo = current;
            if (ignored != null && compareTo.CompareTo(ignored) < 0) compareTo = ignored;
            if (!includeRevisions) update = new Version(update.Major, update.Minor, Math.Max(update.Build, 0));
            return compareTo.CompareTo(update) < 0;
        }

        /// <summary>
        /// Asks GitHub for the newest release. Returns null when the repository has no (matching) releases.
        /// Throws on network or API errors.
        /// </summary>
        public static async Task<UpdateRelease?> GetLatestReleaseAsync(string repository, bool includePrereleases, CancellationToken cancel = default) {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                cts.CancelAfter(ApiTimeout);
                var request = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl(repository));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
                using (HttpResponseMessage response = await client.Value.SendAsync(request, cts.Token).ConfigureAwait(false)) {
                    if (response.StatusCode == HttpStatusCode.NotFound) return null;
                    response.EnsureSuccessStatusCode();
                    string json = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
                    UpdateRelease? release = SelectLatest(json, repository, includePrereleases);
                    if (release != null && release.HasInstaller && release.Sha256 == null && release.ChecksumAssetUrl != null) {
                        string checksums = await client.Value.GetStringAsync(release.ChecksumAssetUrl, cts.Token).ConfigureAwait(false);
                        release.Sha256 = ParseChecksumFile(checksums, release.AssetName);
                    }
                    return release;
                }
            }
        }

        /// <summary>
        /// Downloads the installer to <paramref name="destination"/>. The file only appears there once its SHA-256
        /// matches; otherwise it is deleted and an <see cref="InvalidDataException"/> is thrown.
        /// </summary>
        public static async Task DownloadAsync(UpdateRelease? release, string destination, IProgress<int>? progress, CancellationToken cancel = default) {
            if (release == null || !release.CanVerify) throw new InvalidOperationException("The release has no installer with a SHA-256 checksum");
            string? folder = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string partial = destination + ".download";
            try {
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                    cts.CancelAfter(DownloadTimeout);
                    using (HttpResponseMessage response = await client.Value.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false)) {
                        response.EnsureSuccessStatusCode();
                        long total = response.Content.Headers.ContentLength ?? release.AssetSize;
                        using (Stream input = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false))
                        using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None)) {
                            byte[] buffer = new byte[81920];
                            long read = 0;
                            int lastPercent = -1, n;
                            while ((n = await input.ReadAsync(buffer, 0, buffer.Length, cts.Token).ConfigureAwait(false)) > 0) {
                                await output.WriteAsync(buffer, 0, n, cts.Token).ConfigureAwait(false);
                                read += n;
                                if (total > 0 && progress != null) {
                                    int percent = (int)Math.Min(100, read * 100 / total);
                                    if (percent != lastPercent) { progress.Report(percent); lastPercent = percent; }
                                }
                            }
                        }
                    }
                }
                if (!UpdateChecker.VerifySha256(partial, release.Sha256)) {
                    throw new InvalidDataException("Downloaded " + release.AssetName + " does not match its SHA-256 checksum");
                }
                if (File.Exists(destination)) File.Delete(destination);
                File.Move(partial, destination);
            } finally {
                if (File.Exists(partial)) File.Delete(partial);
            }
        }
    }
}
