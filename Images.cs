using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using static CK3Browser.UiText;

namespace CK3Browser {
    internal sealed class ImageData {
        public int Width, Height, Compression;
        public byte[] RGBA;
        public BitmapSource Bitmap(bool opaque = false) {
            var bytes = (byte[])RGBA.Clone();
            for (int i = 0; i < bytes.Length; i += 4) {
                byte r = bytes[i]; bytes[i] = bytes[i + 2]; bytes[i + 2] = r;
                if (opaque) bytes[i + 3] = 255;
            }
            var image = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, bytes, Width * 4);
            image.Freeze();
            return image;
        }
        public byte[] Encode(string format, bool opaque = false) {
            format = ImageFormats.Normalize(format);
            if (format == "tga") return Tga(opaque);
            BitmapEncoder encoder;
            switch (format) {
                case "png": encoder = new PngBitmapEncoder(); break;
                case "jpg": encoder = new JpegBitmapEncoder { QualityLevel = 95 }; break;
                case "tiff": encoder = new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw }; break;
                case "bmp": encoder = new BmpBitmapEncoder(); break;
                default: throw new NotSupportedException(T("Формат изображения: ", "Unsupported image format: ") + format);
            }
            BitmapSource bitmap = Bitmap(opaque || format == "jpg" || format == "bmp");
            if (format == "jpg" || format == "bmp") bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = new MemoryStream()) { encoder.Save(stream); return stream.ToArray(); }
        }
        byte[] Tga(bool opaque) {
            if (Width > UInt16.MaxValue || Height > UInt16.MaxValue) throw new NotSupportedException(T("Размер изображения превышает предел TGA.", "The image is too large for TGA."));
            var result = new byte[18 + RGBA.Length];
            result[2] = 2; // Uncompressed true color.
            result[12] = (byte)Width; result[13] = (byte)(Width >> 8);
            result[14] = (byte)Height; result[15] = (byte)(Height >> 8);
            result[16] = 32;
            result[17] = 0x28; // Top-left origin and eight alpha bits.
            for (int i = 0; i < RGBA.Length; i += 4) {
                result[18 + i] = RGBA[i + 2]; result[19 + i] = RGBA[i + 1];
                result[20 + i] = RGBA[i]; result[21 + i] = opaque ? (byte)255 : RGBA[i + 3];
            }
            return result;
        }
        public ImageData NormalMap() {
            var data = (byte[])RGBA.Clone();
            for (int i = 0; i < data.Length; i += 4) {
                int r = Compression == 5 ? data[i] : data[i + 1];
                int g = Compression == 5 ? data[i + 1] : data[i + 3];
                double x = r / 127.5 - 1, y = g / 127.5 - 1;
                data[i] = (byte)r; data[i + 1] = (byte)g;
                data[i + 2] = (byte)Math.Round(127.5 + 127.5 * Math.Sqrt(Math.Max(0, 1 - x*x - y*y)));
                data[i + 3] = 255;
            }
            return new ImageData { Width = Width, Height = Height, RGBA = data };
        }
        public ImageData MetallicRoughness() {
            var data = (byte[])RGBA.Clone();
            for (int i = 0; i < data.Length; i += 4) {
                data[i] = 255; data[i + 1] = data[i + 3]; data[i + 3] = 255;
            }
            return new ImageData { Width = Width, Height = Height, RGBA = data };
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void Decode(int format, IntPtr source, [Out] byte[] destination, int width, int height);
        static readonly Lazy<Decode> Decoder = new Lazy<Decode>(() => {
            const uint SearchSystem32 = 0x800;
            using (ReleaseFiles.OpenVerified("PdxDds.dll", ReleaseHashes.Decoder)) {
                var module = LoadLibraryEx(ReleaseFiles.PathFor("PdxDds.dll"), IntPtr.Zero, SearchSystem32);
                if (module == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                return (Decode)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "decode_bc"), typeof(Decode));
            }
        });

        public static ImageData Read(string path) {
            if (!Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase)) {
                using (var stream = File.OpenRead(path)) {
                    var src = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                    var converted = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                    byte[] raw = new byte[checked(4 * src.PixelWidth * src.PixelHeight)];
                    converted.CopyPixels(raw, src.PixelWidth * 4, 0);
                    for (int i = 0; i < raw.Length; i += 4) { byte red = raw[i]; raw[i] = raw[i + 2]; raw[i + 2] = red; }
                    return new ImageData { Width = src.PixelWidth, Height = src.PixelHeight, RGBA = raw };
                }
            }
            var data = File.ReadAllBytes(path);
            if (data.Length < 128 || BitConverter.ToUInt32(data, 0) != 0x20534444 ||
                BitConverter.ToInt32(data, 4) != 124 || BitConverter.ToInt32(data, 76) != 32)
                throw new InvalidDataException(T("Повреждён заголовок DDS.", "Invalid DDS header."));
            int width = BitConverter.ToInt32(data, 16), height = BitConverter.ToInt32(data, 12);
            if (width <= 0 || height <= 0 || (long)width * height > 67108864)
                throw new InvalidDataException(T("Неподдерживаемый размер DDS.", "Unsupported DDS dimensions."));
            string four = System.Text.Encoding.ASCII.GetString(data, 84, 4);
            int offset = 128, format = 0;
            if (four == "DXT1") format = 1;
            if (four == "DXT2" || four == "DXT3") format = 2;
            if (four == "DXT4" || four == "DXT5" || four == "RXGB") format = 3;
            if (four == "ATI1" || four == "BC4U") format = 4;
            if (four == "ATI2" || four == "BC5U") format = 5;
            int bits = BitConverter.ToInt32(data, 88);
            var masks = new uint[4];
            for (int i = 0; i < masks.Length; i++) masks[i] = BitConverter.ToUInt32(data, 92 + 4*i);
            if (four == "DX10") {
                if (data.Length < 148) throw new InvalidDataException(T("Повреждён заголовок DDS DX10.", "Invalid DDS DX10 header."));
                offset = 148;
                int dxgi = BitConverter.ToInt32(data, 128);
                if (dxgi >= 71 && dxgi <= 84) format = (dxgi - 71) / 3 + 1;
                if (dxgi == 83 || dxgi == 84) format = 5;
                if (dxgi == 95 || dxgi == 96) format = dxgi == 95 ? 6 : 8;
                if (dxgi == 98 || dxgi == 99) format = 7;
                if (dxgi == 28 || dxgi == 29) { bits = 32; masks = new uint[] {255, 65280, 16711680, 4278190080}; }
                else if (dxgi == 87 || dxgi == 91) { bits = 32; masks = new uint[] {16711680, 65280, 255, 4278190080}; }
                else if (dxgi == 61) { bits = 8; masks = new uint[] {255, 255, 255, 0}; }
                else if (format == 0) throw new NotSupportedException("DDS DXGI " + dxgi);
            }
            var pixels = new byte[width * height * 4];
            if (format != 0) {
                long length = ((width + 3L) / 4) * ((height + 3L) / 4) * (format == 1 || format == 4 ? 8 : 16);
                if (offset + length > data.Length) throw new InvalidDataException(T("Обрезаны блоки DDS.", "Truncated DDS blocks."));
                var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
                try { Decoder.Value(format, IntPtr.Add(pinned.AddrOfPinnedObject(), offset), pixels, width, height); }
                finally { pinned.Free(); }
            } else {
                if ((BitConverter.ToInt32(data, 80) & 4) != 0 && four != "DX10") throw new NotSupportedException("DDS " + four);
                if (bits != 8 && bits != 16 && bits != 24 && bits != 32) throw new NotSupportedException("DDS RGB " + bits);
                int packed = width * (bits / 8);
                int pitch = (BitConverter.ToInt32(data, 8) & 8) != 0 ? BitConverter.ToInt32(data, 20) : packed;
                if (pitch < packed || offset + (long)pitch * height > data.Length) throw new InvalidDataException(T("Обрезаны строки DDS.", "Truncated DDS rows."));
                if (masks[0] != 0 && masks[1] == 0 && masks[2] == 0) masks[1] = masks[2] = masks[0];
                var shifts = new int[4];
                for (int i = 0; i < 4; i++) {
                    uint mask = masks[i];
                    while (mask != 0 && (mask & 1) == 0) { shifts[i]++; mask >>= 1; }
                }
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) {
                    int from = offset + y * pitch + x * (bits / 8);
                    uint pixel = 0;
                    for (int k = 0; k < bits / 8; k++) pixel |= (uint)data[from + k] << (k * 8);
                    for (int ch = 0; ch < 4; ch++) {
                        uint mask = masks[ch];
                        pixels[(y * width + x) * 4 + ch] = mask == 0 ? (byte)(ch == 3 ? 255 : 0) :
                            (byte)((((pixel & mask) >> shifts[ch]) * 255UL) / (mask >> shifts[ch]));
                    }
                }
            }
            return new ImageData { Width = width, Height = height, Compression = format, RGBA = pixels };
        }
    }

    internal static class ImageFormats {
        public static readonly string[] Extensions = { "png", "tiff", "jpg", "bmp", "tga" };
        public const string SaveFilter = "PNG (*.png)|*.png|TIFF (*.tiff)|*.tiff|JPEG (*.jpg)|*.jpg|BMP (*.bmp)|*.bmp|TGA (*.tga)|*.tga";
        public static string Normalize(string extension) {
            string format = extension.TrimStart('.').ToLowerInvariant();
            if (format == "jpeg") return "jpg";
            if (format == "tif") return "tiff";
            return format;
        }
        public static bool Supports(string format) { return Extensions.Contains(Normalize(format)); }
    }
}
