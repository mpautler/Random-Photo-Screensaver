using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>Soft delete: a file goes into its folder's zip, and is only removed once the zip is checked.</summary>
    public sealed class RetirerTests : IDisposable {
        readonly string dir = Directory.CreateTempSubdirectory("rps-retire").FullName;

        public void Dispose() {
            try { Directory.Delete(this.dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        string MakeFile(string name, int size, int seed = 1) {
            var bytes = new byte[size];
            new Random(seed).NextBytes(bytes);
            string path = Path.Combine(this.dir, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        static byte[] EntryBytes(string zip, string entry) {
            using var z = ZipFile.OpenRead(zip);
            using var s = z.GetEntry(entry)!.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }

        string[] TempFiles() => Directory.GetFiles(this.dir, "*.rps-*");

        [Fact]
        public void Moves_the_file_into_a_new_zip_in_its_folder() {
            string photo = MakeFile("IMG_0001.jpg", 300_000);
            byte[] original = File.ReadAllBytes(photo);
            var r = Retirer.Retire(photo, "_retired.zip");
            Assert.True(r.Success, r.Message);
            Assert.True(r.SourceRemoved);
            Assert.False(File.Exists(photo));
            string zip = Path.Combine(this.dir, "_retired.zip");
            Assert.Equal(zip, r.ZipPath);
            Assert.Equal(original, EntryBytes(zip, "IMG_0001.jpg"));
            Assert.Equal("Retired 'IMG_0001.jpg' to _retired.zip", r.Message);
            Assert.Empty(TempFiles());
        }

        [Fact]
        public void Adds_to_an_existing_zip_and_keeps_what_was_in_it() {
            // A zip made by another tool, compressed
            string src = Path.Combine(this.dir, "src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "notes.txt"), new string('x', 50_000));
            File.WriteAllBytes(Path.Combine(src, "old.jpg"), new byte[] { 1, 2, 3 });
            string zip = Path.Combine(this.dir, "_retired.zip");
            ZipFile.CreateFromDirectory(src, zip, CompressionLevel.Optimal, false);
            string photo = MakeFile("new.jpg", 10_000);

            var r = Retirer.Retire(photo, null);
            Assert.True(r.Success, r.Message);
            using var z = ZipFile.OpenRead(zip);
            Assert.Equal(new[] { "new.jpg", "notes.txt", "old.jpg" }, z.Entries.Select(e => e.FullName).OrderBy(n => n));
            Assert.Equal(new string('x', 50_000), new StreamReader(z.GetEntry("notes.txt")!.Open()).ReadToEnd());
        }

        [Fact]
        public void A_name_already_in_the_zip_gets_a_number() {
            string photo = MakeFile("a.jpg", 100, 1);
            Assert.True(Retirer.Retire(photo, "_retired.zip").Success);
            photo = MakeFile("a.jpg", 200, 2);
            var r = Retirer.Retire(photo, "_retired.zip");
            Assert.True(r.Success, r.Message);
            Assert.Equal("a (2).jpg", r.EntryName);
            Assert.Equal(200, EntryBytes(r.ZipPath, "a (2).jpg").Length);
            Assert.Equal(100, EntryBytes(r.ZipPath, "a.jpg").Length);
        }

        [Fact]
        public void A_damaged_zip_is_left_alone_and_the_file_kept() {
            string zip = Path.Combine(this.dir, "_retired.zip");
            File.WriteAllBytes(zip, new byte[] { 0x50, 0x4B, 9, 9, 9, 9, 9, 9 });
            string photo = MakeFile("keep.jpg", 5_000);
            var r = Retirer.Retire(photo, "_retired.zip");
            Assert.False(r.Success);
            Assert.True(File.Exists(photo));
            Assert.Equal(new byte[] { 0x50, 0x4B, 9, 9, 9, 9, 9, 9 }, File.ReadAllBytes(zip));
            Assert.Contains("nothing was changed", r.Message);
            Assert.Empty(TempFiles());
        }

        [Fact]
        public void A_file_that_cant_be_read_is_kept_and_the_zip_unchanged() {
            string first = MakeFile("first.jpg", 1_000);
            Assert.True(Retirer.Retire(first, "_retired.zip").Success);
            string zip = Path.Combine(this.dir, "_retired.zip");
            byte[] before = File.ReadAllBytes(zip);
            string photo = MakeFile("locked.jpg", 1_000);
            using (new FileStream(photo, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
                var r = Retirer.Retire(photo, "_retired.zip");
                Assert.False(r.Success);
                Assert.Contains("nothing was changed", r.Message);
            }
            Assert.True(File.Exists(photo));
            Assert.Equal(before, File.ReadAllBytes(zip));
            Assert.Empty(TempFiles());
        }

        [Fact]
        public void If_the_original_cant_be_removed_it_says_so_and_the_copy_is_in_the_zip() {
            string photo = MakeFile("open.jpg", 1_000);
            using (new FileStream(photo, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                var r = Retirer.Retire(photo, "_retired.zip");
                Assert.True(r.Success, r.Message);
                Assert.False(r.SourceRemoved);
                Assert.Contains("couldn't be removed", r.Message);
                Assert.Equal(1_000, EntryBytes(r.ZipPath, "open.jpg").Length);
            }
            Assert.True(File.Exists(photo));
        }

        [Fact]
        public void A_folder_without_write_permission_is_reported_and_nothing_changes() {
            string folder = Path.Combine(this.dir, "readonly");
            Directory.CreateDirectory(folder);
            string photo = Path.Combine(folder, "p.jpg");
            File.WriteAllBytes(photo, new byte[100]);
            var me = WindowsIdentity.GetCurrent().User!;
            var info = new DirectoryInfo(folder);
            var deny = new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
            var acl = info.GetAccessControl();
            acl.AddAccessRule(deny);
            info.SetAccessControl(acl);
            try {
                Assert.Contains("No permission", Retirer.CheckFolderAccess(folder));
                var r = Retirer.Retire(photo, "_retired.zip");
                Assert.False(r.Success);
                Assert.Contains("No permission to change files", r.Message);
                Assert.Contains("was not retired", r.Message);
                Assert.True(File.Exists(photo));
                Assert.False(File.Exists(Path.Combine(folder, "_retired.zip")));
            } finally {
                acl = info.GetAccessControl();
                acl.RemoveAccessRule(deny);
                info.SetAccessControl(acl);
            }
            Assert.Null(Retirer.CheckFolderAccess(folder));
        }

        [Theory]
        [InlineData(null, "_retired.zip")]
        [InlineData("", "_retired.zip")]
        [InlineData("  old photos ", "old photos.zip")]
        [InlineData("_Retired.ZIP", "_Retired.ZIP")]
        [InlineData("..\\up.zip", "_retired.zip")]
        [InlineData("a:b.zip", "_retired.zip")]
        [InlineData("...", "_retired.zip")]
        public void Zip_names(string? name, string expected) {
            Assert.Equal(expected, Retirer.ZipNameOrDefault(name));
        }

        [Fact]
        public void Queued_files_for_the_same_zip_all_end_up_in_it() {
            var queue = new RetireQueue();
            var results = new List<RetireResult>();
            var paths = Enumerable.Range(1, 6).Select(i => MakeFile("q" + i + ".jpg", 20_000, i)).ToList();
            var tasks = paths.Select(p => queue.Enqueue(p, "_retired.zip", r => { lock (results) results.Add(r); })).ToArray();
            Assert.True(queue.WaitAll(TimeSpan.FromSeconds(30)));
            Assert.Equal(6, results.Count);
            Assert.All(results, r => Assert.True(r.Success && r.SourceRemoved, r.Message));
            using var z = ZipFile.OpenRead(Path.Combine(this.dir, "_retired.zip"));
            Assert.Equal(6, z.Entries.Count);
            Assert.Equal(0, queue.Pending);
        }

        [Fact]
        public void The_zip_itself_is_not_retired() {
            string photo = MakeFile("x.jpg", 10);
            Assert.True(Retirer.Retire(photo, "_retired.zip").Success);
            var r = Retirer.Retire(Path.Combine(this.dir, "_retired.zip"), "_retired.zip");
            Assert.False(r.Success);
            Assert.True(File.Exists(Path.Combine(this.dir, "_retired.zip")));
        }
    }
}
