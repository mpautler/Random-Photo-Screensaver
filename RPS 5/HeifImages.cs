#nullable enable
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RPS {
    /// <summary>
    /// HEIC/HEIF photos (what phones save in "high efficiency" mode), which WebView2 can't show. They are recognised by
    /// their content, not their extension: phones and apps also save them with a .jpg name. Each one is converted once
    /// to a JPEG with the Windows HEIF decoder (WIC; built into Windows 11, it also needs the HEVC Video Extensions) and
    /// cached under %LOCALAPPDATA%\RandomPhotoScreensaver\HeifCache. Without the decoder the photo is skipped as before.
    /// The JPEG keeps the photo's pixels as stored and has no EXIF data: the screensaver turns it upright from the
    /// original's EXIF orientation, as it does for every photo (monitor.css sets image-orientation: none).
    /// </summary>
    public static class HeifImages {
        /// <summary>Major brands of HEIF still images (HEVC coded). AVIF ("avif", "avis") is left to the browser.</summary>
        static readonly string[] HeifBrands = { "heic", "heix", "heim", "heis", "hevc", "hevx" };
        /// <summary>Generic HEIF brands: HEIC only when an HEVC brand is also listed and AVIF isn't.</summary>
        static readonly string[] GenericBrands = { "mif1", "msf1", "heif" };

        internal const int JpegQuality = 90;
        internal const int MaxCachedFiles = 3000;

        public static string CacheFolder { get; set; } = Constants.getUserCacheFolder("HeifCache");

        /// <summary>Photos that couldn't be converted this session (no decoder, damaged file): not tried again.</summary>
        static readonly ConcurrentDictionary<string, bool> failed = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether the file starts with an ISO media "ftyp" box naming a HEIC brand.</summary>
        public static bool IsHeif(string? path) {
            if (string.IsNullOrEmpty(path)) return false;
            try {
                byte[] head = new byte[64];
                int read;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64)) {
                    read = stream.Read(head, 0, head.Length);
                }
                return IsHeifHeader(head, read);
            } catch (Exception) {
                return false;
            }
        }

        public static bool IsHeifHeader(byte[] head, int length) {
            if (length < 16 || Encoding.ASCII.GetString(head, 4, 4) != "ftyp") return false;
            int boxSize = (head[0] << 24) | (head[1] << 16) | (head[2] << 8) | head[3];
            if (boxSize < 16) return false;
            int end = Math.Min(Math.Min(boxSize, length), head.Length);
            string major = Encoding.ASCII.GetString(head, 8, 4);
            if (HeifBrands.Contains(major)) return true;
            if (!GenericBrands.Contains(major)) return false;
            // Compatible brands follow the major brand and its version
            var compatible = Enumerable.Range(0, Math.Max(0, (end - 16) / 4)).Select(i => Encoding.ASCII.GetString(head, 16 + i * 4, 4)).ToList();
            return compatible.Any(b => HeifBrands.Contains(b)) && !compatible.Any(b => b == "avif" || b == "avis");
        }

        /// <summary>Where the photo's JPEG is cached: one file per path, size and change time, so an edited photo is converted again.</summary>
        public static string CachedPath(string path) {
            var info = new FileInfo(path);
            string key = path.ToLowerInvariant() + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
            byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(key));
            return Path.Combine(CacheFolder, Convert.ToHexString(hash).ToLowerInvariant() + ".jpg");
        }

        /// <summary>
        /// The file to show for this photo: a cached JPEG for a HEIC photo, or null if it isn't HEIC or can't be
        /// converted (then the original is shown or skipped as before).
        /// </summary>
        public static string? DisplayPath(string? path) {
            if (string.IsNullOrEmpty(path) || failed.ContainsKey(path) || !IsHeif(path)) return null;
            try {
                string cached = CachedPath(path);
                if (File.Exists(cached)) {
                    try { File.SetLastAccessTimeUtc(cached, DateTime.UtcNow); } catch (Exception) { }
                    return cached;
                }
                Directory.CreateDirectory(CacheFolder);
                string temp = cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    ConvertToJpeg(path, temp);
                    File.Move(temp, cached, true);
                } finally {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                Prune();
                return cached;
            } catch (Exception e) {
                Debug.WriteLine("HEIF conversion of '" + path + "' failed: " + e.Message);
                failed[path] = true;
                return null;
            }
        }

        /// <summary>Keeps the cache to MaxCachedFiles, removing the photos shown longest ago.</summary>
        static void Prune() {
            try {
                var files = new DirectoryInfo(CacheFolder).GetFiles("*.jpg");
                if (files.Length <= MaxCachedFiles) return;
                foreach (var old in files.OrderBy(f => f.LastAccessTimeUtc).Take(files.Length - MaxCachedFiles * 9 / 10)) {
                    try { old.Delete(); } catch (Exception) { }
                }
            } catch (Exception) { }
        }

        /// <summary>Decodes the image with WIC and saves it as a JPEG. Throws if Windows has no decoder for it.</summary>
        public static void ConvertToJpeg(string source, string destination) {
            var factory = (IWICImagingFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_WICImagingFactory, true)!)!;
            IWICBitmapDecoder? decoder = null;
            IWICBitmapSource? frame = null;
            IWICFormatConverter? converter = null;
            try {
                Marshal.ThrowExceptionForHR(factory.CreateDecoderFromFilename(source, IntPtr.Zero, GENERIC_READ, WICDecodeMetadataCacheOnDemand, out decoder));
                Marshal.ThrowExceptionForHR(decoder.GetFrame(0, out object frameObject));
                frame = (IWICBitmapSource)frameObject;
                Marshal.ThrowExceptionForHR(factory.CreateFormatConverter(out converter));
                Guid bgr = GUID_WICPixelFormat32bppBGR;
                Marshal.ThrowExceptionForHR(converter.Initialize(frame, ref bgr, 0, IntPtr.Zero, 0, 0));
                Marshal.ThrowExceptionForHR(converter.GetSize(out uint width, out uint height));
                if (width == 0 || height == 0 || width > 30000 || height > 30000) throw new InvalidDataException("image size " + width + "x" + height);

                using var bitmap = new Bitmap((int)width, (int)height, PixelFormat.Format32bppRgb);
                var data = bitmap.LockBits(new Rectangle(0, 0, (int)width, (int)height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try {
                    uint stride = (uint)data.Stride;
                    Marshal.ThrowExceptionForHR(converter.CopyPixels(IntPtr.Zero, stride, checked(stride * height), data.Scan0));
                } finally {
                    bitmap.UnlockBits(data);
                }
                var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using var parameters = new EncoderParameters(1);
                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)JpegQuality);
                bitmap.Save(destination, jpeg, parameters);
            } finally {
                if (converter != null) Marshal.ReleaseComObject(converter);
                if (frame != null) Marshal.ReleaseComObject(frame);
                if (decoder != null) Marshal.ReleaseComObject(decoder);
                Marshal.ReleaseComObject(factory);
            }
        }

        #region WIC interop (only the methods used; earlier vtable slots are placeholders)

        static readonly Guid CLSID_WICImagingFactory = new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a");
        static readonly Guid GUID_WICPixelFormat32bppBGR = new Guid("6fddc324-4e03-4bfe-b185-3d77768dc90e");
        const uint GENERIC_READ = 0x80000000;
        const int WICDecodeMetadataCacheOnDemand = 0;

        [ComImport, Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IWICImagingFactory {
            [PreserveSig] int CreateDecoderFromFilename([MarshalAs(UnmanagedType.LPWStr)] string filename, IntPtr vendor, uint desiredAccess, int metadataOptions, out IWICBitmapDecoder decoder);
            void CreateDecoderFromStream();
            void CreateDecoderFromFileHandle();
            void CreateComponentInfo();
            void CreateDecoder();
            void CreateEncoder();
            void CreatePalette();
            [PreserveSig] int CreateFormatConverter(out IWICFormatConverter converter);
        }

        [ComImport, Guid("9edde9e7-8dee-47ea-99df-e6faf2ed44bf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IWICBitmapDecoder {
            void QueryCapability();
            void Initialize();
            void GetContainerFormat();
            void GetDecoderInfo();
            void CopyPalette();
            void GetMetadataQueryReader();
            void GetPreview();
            void GetColorContexts();
            void GetThumbnail();
            void GetFrameCount();
            [PreserveSig] int GetFrame(uint index, [MarshalAs(UnmanagedType.Interface)] out object frame);
        }

        [ComImport, Guid("00000120-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IWICBitmapSource {
            [PreserveSig] int GetSize(out uint width, out uint height);
            void GetPixelFormat();
            void GetResolution();
            void CopyPalette();
            [PreserveSig] int CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);
        }

        [ComImport, Guid("00000301-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IWICFormatConverter {
            // IWICBitmapSource
            [PreserveSig] int GetSize(out uint width, out uint height);
            void GetPixelFormat();
            void GetResolution();
            void CopyPalette();
            [PreserveSig] int CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);
            // IWICFormatConverter
            [PreserveSig] int Initialize(IWICBitmapSource source, ref Guid destinationFormat, int dither, IntPtr palette, double alphaThresholdPercent, int paletteTranslate);
        }

        #endregion
    }
}
