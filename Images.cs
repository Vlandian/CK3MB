using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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
        public byte[] Png(bool opaque = false) {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Bitmap(opaque)));
            using (var stream = new MemoryStream()) { encoder.Save(stream); return stream.ToArray(); }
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
        static extern IntPtr LoadLibrary(string file);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll")]
        static extern bool FreeLibrary(IntPtr module);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void Decode(int format, IntPtr source, [Out] byte[] destination, int width, int height);
        static readonly Lazy<Decode> Decoder = new Lazy<Decode>(() => {
            string dir = Path.Combine(Path.GetTempPath(), "CK3ModelBrowser-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "PdxDds.dll");
            using (var source = typeof(ImageData).Assembly.GetManifestResourceStream("PdxDds.dll"))
            using (var file = File.Create(path)) source.CopyTo(file);
            var module = LoadLibrary(path);
            if (module == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            AppDomain.CurrentDomain.ProcessExit += (sender, args) => {
                FreeLibrary(module);
                try { File.Delete(path); Directory.Delete(dir); } catch (IOException) { }
            };
            return (Decode)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, "decode_bc"), typeof(Decode));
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
                throw new InvalidDataException("Повреждён заголовок DDS.");
            int width = BitConverter.ToInt32(data, 16), height = BitConverter.ToInt32(data, 12);
            if (width <= 0 || height <= 0 || (long)width * height > 67108864)
                throw new InvalidDataException("Неподдерживаемый размер DDS.");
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
                if (data.Length < 148) throw new InvalidDataException("Повреждён заголовок DDS DX10.");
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
                if (offset + length > data.Length) throw new InvalidDataException("Обрезаны блоки DDS.");
                var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
                try { Decoder.Value(format, IntPtr.Add(pinned.AddrOfPinnedObject(), offset), pixels, width, height); }
                finally { pinned.Free(); }
            } else {
                if ((BitConverter.ToInt32(data, 80) & 4) != 0 && four != "DX10") throw new NotSupportedException("DDS " + four);
                if (bits != 8 && bits != 16 && bits != 24 && bits != 32) throw new NotSupportedException("DDS RGB " + bits);
                int packed = width * (bits / 8);
                int pitch = (BitConverter.ToInt32(data, 8) & 8) != 0 ? BitConverter.ToInt32(data, 20) : packed;
                if (pitch < packed || offset + (long)pitch * height > data.Length) throw new InvalidDataException("Обрезаны строки DDS.");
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
}
