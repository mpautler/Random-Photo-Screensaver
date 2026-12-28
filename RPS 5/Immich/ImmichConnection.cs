#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RPS {
    /// <summary>
    /// The Immich server address and API key, in a file only this Windows user can read (encrypted with the Windows
    /// data protection API). They are not in settings.sqlite: that file is shared by everyone on the computer and its
    /// values are handed to the settings page. The address is encrypted with the key, so nobody can point the key at
    /// another server by changing a setting.
    /// </summary>
    public sealed record ImmichConnection(string Server, string Key) {
        public const string FileName = "immich-connection.dat";
        static readonly byte[] Purpose = Encoding.UTF8.GetBytes("RPS Immich connection");

        // The key must not end up in a log or message through ToString
        public override string ToString() => this.Server;

        /// <summary>The saved connection, or null if there is none or it belongs to another user or computer.</summary>
        public static ImmichConnection? Load(string file) {
            try {
                if (!File.Exists(file)) return null;
                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(file), Purpose, DataProtectionScope.CurrentUser);
                using var json = JsonDocument.Parse(plain);
                string? server = json.RootElement.GetProperty("server").GetString(), key = json.RootElement.GetProperty("key").GetString();
                return string.IsNullOrEmpty(server) || string.IsNullOrEmpty(key) ? null : new ImmichConnection(server, key);
            } catch (Exception e) when (e is CryptographicException || e is IOException || e is UnauthorizedAccessException || e is JsonException || e is System.Collections.Generic.KeyNotFoundException || e is InvalidOperationException) {
                System.Diagnostics.Debug.WriteLine("ImmichConnection: " + e.Message);
                return null;
            }
        }

        public void Save(string file) {
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(new { server = this.Server, key = this.Key });
            byte[] cipher = ProtectedData.Protect(plain, Purpose, DataProtectionScope.CurrentUser);
            CryptographicOperations.ZeroMemory(plain);
            string? folder = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string temp = file + ".tmp";
            File.WriteAllBytes(temp, cipher);
            File.Move(temp, file, true);
        }

        public static void Forget(string file) {
            if (File.Exists(file)) File.Delete(file);
        }
    }
}
