using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>
    /// The update check reads this fork's GitHub Releases (sample JSON follows the "list releases" API)
    /// and only runs installers whose SHA-256 matches.
    /// </summary>
    public class UpdateCheckerTests {
        const string Repo = "mpautler/Random-Photo-Screensaver";
        const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        static string Release(string tag, bool prerelease = false, bool draft = false, string? assets = null) {
            return "{\"tag_name\":\"" + tag + "\",\"draft\":" + (draft ? "true" : "false") + ",\"prerelease\":" + (prerelease ? "true" : "false")
                + ",\"html_url\":\"https://github.com/" + Repo + "/releases/tag/" + tag + "\",\"assets\":[" + (assets ?? "") + "]}";
        }

        static string Asset(string tag, string name, string? digest = null, string? url = null) {
            url = url ?? "https://github.com/" + Repo + "/releases/download/" + tag + "/" + name;
            return "{\"name\":\"" + name + "\",\"size\":1234,\"browser_download_url\":\"" + url + "\""
                + (digest != null ? ",\"digest\":\"" + digest + "\"" : ",\"digest\":null") + "}";
        }

        [Theory]
        [InlineData("v5.1.0", "5.1.0.0")]
        [InlineData("5.1", "5.1.0.0")]
        [InlineData("v5.1.2.3", "5.1.2.3")]
        [InlineData("v5.2.0-beta.1", "5.2.0.0")]
        [InlineData("release-6.0", "6.0.0.0")]
        public void ParseVersion_ReadsTags(string tag, string expected) {
            Assert.Equal(new Version(expected), UpdateChecker.ParseVersion(tag));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("latest")]
        public void ParseVersion_NullWithoutVersion(string? tag) {
            Assert.Null(UpdateChecker.ParseVersion(tag));
        }

        [Fact]
        public void ParseDigest_AcceptsOnlySha256() {
            Assert.Equal(Hash, UpdateChecker.ParseDigest("sha256:" + Hash.ToUpperInvariant()));
            Assert.Null(UpdateChecker.ParseDigest("md5:0123456789abcdef0123456789abcdef"));
            Assert.Null(UpdateChecker.ParseDigest("sha256:abc"));
            Assert.Null(UpdateChecker.ParseDigest(null));
        }

        [Fact]
        public void ParseChecksumFile_FindsTheInstallerLine() {
            string other = new string('1', 64);
            Assert.Equal(Hash, UpdateChecker.ParseChecksumFile(other + "  RPS4-portable.zip\n" + Hash + " *RPS4-setup.exe\n", "RPS4-setup.exe"));
            Assert.Equal(Hash, UpdateChecker.ParseChecksumFile(Hash + "\r\n", "RPS4-setup.exe"));
            Assert.Null(UpdateChecker.ParseChecksumFile(other + "  RPS4-portable.zip\n", "RPS4-setup.exe"));
            Assert.Null(UpdateChecker.ParseChecksumFile("not a hash  RPS4-setup.exe", "RPS4-setup.exe"));
        }

        [Fact]
        public void SelectLatest_TakesNewestPublishedRelease_WithDigest() {
            string json = "[" + Release("v5.2.0-rc1", prerelease: true) + "," + Release("v6.0.0", draft: true) + ","
                + Release("v5.1.0", assets: Asset("v5.1.0", "RPS4-5.1.0.exe", "sha256:" + Hash) + "," + Asset("v5.1.0", "RPS4-5.1.0.msi", "sha256:" + Hash)) + ","
                + Release("v5.0.1") + "]";
            UpdateRelease release = UpdateChecker.SelectLatest(json, Repo, includePrereleases: false)!;

            Assert.Equal(new Version(5, 1, 0, 0), release.Version);
            Assert.Equal("RPS4-5.1.0.msi", release.AssetName); // .msi preferred
            Assert.Equal(Hash, release.Sha256);
            Assert.True(release.CanVerify);
            Assert.Equal("https://github.com/" + Repo + "/releases/tag/v5.1.0", release.PageUrl);

            Assert.Equal(new Version(5, 2, 0, 0), UpdateChecker.SelectLatest(json, Repo, includePrereleases: true)!.Version);
        }

        [Theory]
        [InlineData("v5.2.0-beta.1", true)]
        [InlineData("5.2-rc1", true)]
        [InlineData("v5.2.0", false)]
        [InlineData("release-5.2.0", false)]
        public void IsPrereleaseTag_DetectsSuffix(string tag, bool expected) {
            Assert.Equal(expected, UpdateChecker.IsPrereleaseTag(tag));
        }

        [Fact]
        public void SelectLatest_PrereleaseTagNotFlagged_StillNeedsBetaSetting() {
            // Seen on a real repository: an "-alpha" tag published without GitHub's prerelease flag
            string json = "[" + Release("v6.0.0-alpha.1") + "," + Release("v5.1.0") + "]";
            Assert.Equal(new Version(5, 1, 0, 0), UpdateChecker.SelectLatest(json, Repo, includePrereleases: false)!.Version);
            Assert.Equal(new Version(6, 0, 0, 0), UpdateChecker.SelectLatest(json, Repo, includePrereleases: true)!.Version);
        }

        [Fact]
        public void SelectLatest_NoReleases_ReturnsNull() {
            Assert.Null(UpdateChecker.SelectLatest("[]", Repo, false));
        }

        [Fact]
        public void ParseRelease_WithoutDigest_UsesChecksumAsset() {
            string json = "[" + Release("v5.1.0", assets: Asset("v5.1.0", "RPS4-setup.exe") + "," + Asset("v5.1.0", "RPS4-setup.exe.sha256")) + "]";
            UpdateRelease release = UpdateChecker.SelectLatest(json, Repo, false)!;

            Assert.True(release.HasInstaller);
            Assert.False(release.CanVerify); // until the checksum asset is read
            Assert.EndsWith("/RPS4-setup.exe.sha256", release.ChecksumAssetUrl);
        }

        [Fact]
        public void ParseRelease_IgnoresAssetsOutsideThisRepository() {
            string json = "[" + Release("v5.1.0", assets: Asset("v5.1.0", "RPS4-setup.exe", "sha256:" + Hash, "https://example.com/RPS4-setup.exe") + ","
                + Asset("v5.1.0", "RPS4-setup2.exe", "sha256:" + Hash, "http://github.com/" + Repo + "/releases/download/v5.1.0/RPS4-setup2.exe")) + "]";
            UpdateRelease release = UpdateChecker.SelectLatest(json, Repo, false)!;

            Assert.Equal(new Version(5, 1, 0, 0), release.Version);
            Assert.False(release.HasInstaller);
            Assert.False(release.CanVerify);
        }

        [Fact]
        public void ParseRelease_UntrustedPageUrl_FallsBackToReleasesPage() {
            string json = "[{\"tag_name\":\"v5.1.0\",\"draft\":false,\"prerelease\":false,\"html_url\":\"https://example.com/x\",\"assets\":[]}]";
            Assert.Equal("https://github.com/" + Repo + "/releases", UpdateChecker.SelectLatest(json, Repo, false)!.PageUrl);
        }

        [Theory]
        [InlineData("5.0.0.0", "5.0.1", null, false, true)]
        [InlineData("5.0.0.0", "5.0.0", null, false, false)]
        [InlineData("5.0.0.0", "5.0.0.1", null, false, false)] // revision updates only with the beta setting
        [InlineData("5.0.0.0", "5.0.0.1", null, true, true)]
        [InlineData("5.0.0.0", "5.1.0", "5.1.0", false, false)] // ignored version
        [InlineData("5.0.0.0", "5.2.0", "5.1.0", false, true)]
        [InlineData("5.1.0.0", "5.0.0", null, false, false)]
        public void IsNewer_FollowsLegacyRules(string current, string update, string? ignored, bool includeRevisions, bool expected) {
            Version? ignoredVersion = ignored == null ? null : UpdateChecker.ParseVersion(ignored);
            Assert.Equal(expected, UpdateChecker.IsNewer(new Version(current), UpdateChecker.ParseVersion(update), ignoredVersion, includeRevisions));
        }

        [Fact]
        public async System.Threading.Tasks.Task DownloadAsync_KeepsFileOnlyWhenHashMatches() {
            byte[] content = Encoding.UTF8.GetBytes(new string('x', 200000));
            int port;
            using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0)) {
                probe.Start(); port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            }
            string prefix = "http://127.0.0.1:" + port + "/";
            using (var server = new System.Net.HttpListener()) {
                server.Prefixes.Add(prefix);
                server.Start();
                var serving = System.Threading.Tasks.Task.Run(async () => {
                    for (int i = 0; i < 2; i++) {
                        var ctx = await server.GetContextAsync();
                        ctx.Response.ContentLength64 = content.Length;
                        await ctx.Response.OutputStream.WriteAsync(content, 0, content.Length);
                        ctx.Response.Close();
                    }
                }, TestContext.Current.CancellationToken);
                string dir = Path.Combine(Path.GetTempPath(), "rps-download-" + Guid.NewGuid().ToString("N"));
                try {
                    string dest = Path.Combine(dir, "RPS4-setup.exe");
                    var release = new UpdateRelease { Version = new Version(5, 1, 0, 0), AssetName = "RPS4-setup.exe", AssetUrl = prefix + "RPS4-setup.exe",
                        Sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant() };
                    int lastProgress = -1;
                    await UpdateChecker.DownloadAsync(release, dest, new SyncProgress(p => lastProgress = p), TestContext.Current.CancellationToken);
                    Assert.True(UpdateChecker.VerifySha256(dest, release.Sha256));
                    Assert.Equal(100, lastProgress);
                    File.Delete(dest);

                    release.Sha256 = Hash; // wrong checksum
                    await Assert.ThrowsAsync<InvalidDataException>(() => UpdateChecker.DownloadAsync(release, dest, null, TestContext.Current.CancellationToken));
                    Assert.False(File.Exists(dest));
                    Assert.False(File.Exists(dest + ".download"));
                } finally {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                }
                await serving;
            }
        }

        sealed class SyncProgress : IProgress<int> {
            readonly Action<int> report;
            public SyncProgress(Action<int> report) { this.report = report; }
            public void Report(int value) { this.report(value); }
        }

        [Fact]
        public void VerifySha256_ComparesFileHash() {
            string path = Path.Combine(Path.GetTempPath(), "rps-sha256-" + Guid.NewGuid().ToString("N") + ".bin");
            try {
                byte[] content = Encoding.UTF8.GetBytes("installer bytes");
                File.WriteAllBytes(path, content);
                string hash = Convert.ToHexString(SHA256.HashData(content));

                Assert.True(UpdateChecker.VerifySha256(path, hash));
                Assert.True(UpdateChecker.VerifySha256(path, hash.ToLowerInvariant()));
                Assert.False(UpdateChecker.VerifySha256(path, Hash));
                Assert.False(UpdateChecker.VerifySha256(path, "not hex"));
                Assert.False(UpdateChecker.VerifySha256(path, null));
                Assert.False(UpdateChecker.VerifySha256(path + ".missing", hash));
            } finally {
                File.Delete(path);
            }
        }
    }
}
