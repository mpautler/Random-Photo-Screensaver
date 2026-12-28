#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace RPS {
    /// <summary>
    /// Serves photos and videos to the monitor pages from any path the user can read: local, mapped and USB drives and
    /// network shares (\\server\share). WebView2 blocks file:// URLs, and folder mappings
    /// (SetVirtualHostNameToFolderMapping) did not work for network shares, so the app answers these requests itself.
    /// Byte ranges are supported so videos can seek.
    /// </summary>
    public static class PhotoServer {
        public const string Host = "rps-file.local";
        const string Prefix = "https://" + Host + "/media?path=";

        static readonly Dictionary<string, string> ContentTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { ".jpg", "image/jpeg" }, { ".jpeg", "image/jpeg" }, { ".jpe", "image/jpeg" }, { ".jfif", "image/jpeg" },
            { ".png", "image/png" }, { ".gif", "image/gif" }, { ".bmp", "image/bmp" }, { ".webp", "image/webp" },
            { ".tif", "image/tiff" }, { ".tiff", "image/tiff" }, { ".ico", "image/x-icon" }, { ".svg", "image/svg+xml" },
            { ".avif", "image/avif" },
            { ".mp4", "video/mp4" }, { ".m4v", "video/mp4" }, { ".mov", "video/quicktime" }, { ".webm", "video/webm" },
            { ".ogv", "video/ogg" }, { ".ogg", "video/ogg" }, { ".mkv", "video/x-matroska" }, { ".avi", "video/x-msvideo" },
            { ".wmv", "video/x-ms-wmv" }, { ".mpg", "video/mpeg" }, { ".mpeg", "video/mpeg" }, { ".3gp", "video/3gpp" },
        };

        /// <summary>URL for a file; the whole path goes in the query, so any character in it is fine.</summary>
        public static string UrlFor(string path) {
            return Prefix + Uri.EscapeDataString(path);
        }

        /// <summary>The file path from a URL made by UrlFor, or null for any other URL.</summary>
        public static string? PathFromUrl(string? url) {
            if (url == null || !url.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
            string query = url.Substring(Prefix.Length);
            int end = query.IndexOfAny(new[] { '&', '#' });
            if (end >= 0) query = query.Substring(0, end);
            string path = Uri.UnescapeDataString(query);
            return Path.IsPathFullyQualified(path) || ImmichPath.Is(path) ? path : null;
        }

        public static string ContentTypeFor(string path) {
            return ContentTypes.TryGetValue(Path.GetExtension(path) ?? "", out string? type) ? type : "application/octet-stream";
        }

        /// <summary>
        /// Parses a single "bytes=start-end" range (also "start-" and "-suffix") against the file length.
        /// Returns false when there is no usable range (the whole file is sent).
        /// </summary>
        public static bool TryParseRange(string? header, long length, out long start, out long end) {
            start = 0; end = length - 1;
            if (string.IsNullOrEmpty(header) || length <= 0) return false;
            header = header.Trim();
            if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
            string spec = header.Substring(6).Trim();
            if (spec.Contains(",")) return false; // multiple ranges: send the whole file
            int dash = spec.IndexOf('-');
            if (dash < 0) return false;
            string a = spec.Substring(0, dash).Trim(), b = spec.Substring(dash + 1).Trim();
            if (a.Length == 0) {
                if (!long.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out long suffix) || suffix <= 0) return false;
                start = Math.Max(0, length - suffix);
                return true;
            }
            if (!long.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out long first) || first >= length) return false;
            long last = length - 1;
            if (b.Length > 0) {
                if (!long.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out last) || last < first) return false;
                last = Math.Min(last, length - 1);
            }
            start = first;
            end = last;
            return true;
        }

        /// <summary>
        /// Most bytes sent for one range request. Videos ask for "bytes=0-" (everything); WebView2 keeps the response
        /// in RPS's own (32-bit) process, so answering with a whole large video ran it out of memory and RPS crashed
        /// (1.2 GB video: 400 MB after 6 s, then Chromium's out-of-memory exit 0xE0000008). Video players ask for the
        /// rest in further range requests.
        /// </summary>
        public const long MaxRangeBytes = 4 * 1024 * 1024;

        /// <summary>The range limited to <see cref="MaxRangeBytes"/> from its start.</summary>
        public static long LimitRangeEnd(long start, long end) {
            return Math.Min(end, start + MaxRangeBytes - 1);
        }

        /// <summary>
        /// Where videos of an Immich library come from. The pages never see the server's address or the key: RPS asks
        /// the server and hands the page the bytes.
        /// </summary>
        public static ImmichSource? Immich { get; set; }

        static async Task RespondFromImmich(CoreWebView2Environment environment, CoreWebView2WebResourceRequestedEventArgs e, ImmichSource source, string id, string? range) {
            using CoreWebView2Deferral deferral = e.GetDeferral();
            try {
                // The length isn't known here: only the start of the range matters, the answer says how long the video is
                TryParseRange(range, long.MaxValue, out long start, out long end);
                ImmichRange part = await source.GetVideoAsync(id, start, LimitRangeEnd(start, end));
                string headers = "Content-Type: " + part.ContentType + "\r\nAccept-Ranges: bytes\r\nCache-Control: no-cache\r\nAccess-Control-Allow-Origin: *\r\nContent-Length: " + part.Bytes.Length
                               + (part.ContentRange != null ? "\r\nContent-Range: " + part.ContentRange : "");
                e.Response = environment.CreateWebResourceResponse(new MemoryStream(part.Bytes), part.Status, part.Status == 206 ? "Partial Content" : "OK", headers);
            } catch (Exception ex) when (ex is ImmichException || ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) {
                Debug.WriteLine($"[PhotoServer] Immich video {id}: {ex.Message}");
                try { e.Response = environment.CreateWebResourceResponse(null, 502, "Bad Gateway", "Access-Control-Allow-Origin: *"); } catch (Exception) { } // window closed meanwhile
            }
        }

        /// <summary>Starts answering requests for UrlFor URLs in this WebView.</summary>
        public static void Register(CoreWebView2 core) {
            core.AddWebResourceRequestedFilter("https://" + Host + "/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (sender, e) => {
                string? path = PathFromUrl(e.Request.Uri);
                if (path == null) return;
                string? range = e.Request.Headers.Contains("Range") ? e.Request.Headers.GetHeader("Range") : null;
                string? immichId = ImmichPath.IdOf(path);
                if (immichId != null) {
                    if (Immich != null) _ = RespondFromImmich(core.Environment, e, Immich, immichId, range);
                    return;
                }
                e.Response = Respond(core.Environment, path, range);
            };
        }

        static CoreWebView2WebResourceResponse Respond(CoreWebView2Environment environment, string path, string? range) {
            FileStream? stream = null;
            try {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
                long length = stream.Length;
                // The pages are on other virtual hosts (rps-monitorN.local), so allow script reads (fetch, canvas) as well
                string headers = "Content-Type: " + ContentTypeFor(path) + "\r\nAccept-Ranges: bytes\r\nCache-Control: no-cache\r\nAccess-Control-Allow-Origin: *";
                if (TryParseRange(range, length, out long start, out long end)) {
                    end = LimitRangeEnd(start, end);
                    stream.Seek(start, SeekOrigin.Begin);
                    headers += "\r\nContent-Range: bytes " + start + "-" + end + "/" + length + "\r\nContent-Length: " + (end - start + 1);
                    return environment.CreateWebResourceResponse(new RangeStream(stream, end - start + 1), 206, "Partial Content", headers);
                }
                headers += "\r\nContent-Length: " + length;
                return environment.CreateWebResourceResponse(stream, 200, "OK", headers);
            } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) {
                stream?.Dispose();
                Debug.WriteLine($"[PhotoServer] {path}: {ex.Message}");
                int status = ex is FileNotFoundException || ex is DirectoryNotFoundException ? 404 : 403;
                return environment.CreateWebResourceResponse(null, status, status == 404 ? "Not Found" : "Forbidden", "Access-Control-Allow-Origin: *");
            }
        }

        /// <summary>Read-only view of the next <c>length</c> bytes of a stream (disposes it).</summary>
        sealed class RangeStream : Stream {
            readonly Stream inner;
            long remaining;

            public RangeStream(Stream inner, long length) { this.inner = inner; this.remaining = length; }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count) {
                if (remaining <= 0) return 0;
                int read = inner.Read(buffer, offset, (int)Math.Min(count, remaining));
                remaining -= read;
                return read;
            }

            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        }
    }
}
