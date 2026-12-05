using System;
using System.IO;
using System.IO.Compression;

namespace RevitMCP.Core.Walkthrough
{
    /// <summary>
    /// D-019：把 Revit 材質的 Cutouts 灰階圖（黑＝孔、白＝實）與板色合成為 PNG RGBA，供 GLB 材質 alphaMode=MASK 使用。
    /// 純函式、不依賴 Revit 與 System.Drawing，可在單元測試中直接驗證。
    /// </summary>
    public static class CutoutTexture
    {
        /// <summary>
        /// 合成 RGBA PNG。<paramref name="cutoutGray"/> 為 width*height 個 0..255 灰階值（Revit 規則：白＝不透明、黑＝透明）；
        /// <paramref name="invert"/> 為 true 時反向（黑＝實、白＝孔）。RGB 一律填 <paramref name="r"/>,<paramref name="g"/>,<paramref name="b"/>，
        /// 若給了 <paramref name="baseRgb"/>（width*height*3）則改用該底圖顏色。
        /// </summary>
        public static byte[] ComposePng(int width, int height, byte[] cutoutGray, byte r, byte g, byte b, bool invert = false, byte[] baseRgb = null)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "width/height must be positive");
            }

            if (cutoutGray == null || cutoutGray.Length != width * height)
            {
                throw new ArgumentException("cutoutGray length must equal width*height", nameof(cutoutGray));
            }

            if (baseRgb != null && baseRgb.Length != width * height * 3)
            {
                throw new ArgumentException("baseRgb length must equal width*height*3", nameof(baseRgb));
            }

            var raw = new byte[height * (1 + width * 4)];
            var o = 0;
            for (var y = 0; y < height; y++)
            {
                raw[o++] = 0; // filter: none
                for (var x = 0; x < width; x++)
                {
                    var i = y * width + x;
                    raw[o++] = baseRgb != null ? baseRgb[i * 3] : r;
                    raw[o++] = baseRgb != null ? baseRgb[i * 3 + 1] : g;
                    raw[o++] = baseRgb != null ? baseRgb[i * 3 + 2] : b;
                    raw[o++] = invert ? (byte)(255 - cutoutGray[i]) : cutoutGray[i];
                }
            }

            using (var png = new MemoryStream())
            {
                png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
                var ihdr = new byte[13];
                WriteBe(ihdr, 0, (uint)width);
                WriteBe(ihdr, 4, (uint)height);
                ihdr[8] = 8;  // bit depth
                ihdr[9] = 6;  // colour type RGBA
                WriteChunk(png, "IHDR", ihdr);
                WriteChunk(png, "IDAT", ZlibCompress(raw));
                WriteChunk(png, "IEND", new byte[0]);
                return png.ToArray();
            }
        }

        private static byte[] ZlibCompress(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var ds = new DeflateStream(ms, CompressionMode.Compress, true))
                {
                    ds.Write(data, 0, data.Length);
                }

                var adler = Adler32(data);
                var tail = new byte[4];
                WriteBe(tail, 0, adler);
                ms.Write(tail, 0, 4);
                return ms.ToArray();
            }
        }

        private static uint Adler32(byte[] data)
        {
            uint a = 1, b = 0;
            foreach (var d in data)
            {
                a = (a + d) % 65521;
                b = (b + a) % 65521;
            }

            return (b << 16) | a;
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4];
            WriteBe(len, 0, (uint)data.Length);
            s.Write(len, 0, 4);
            var typeBytes = new[] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
            s.Write(typeBytes, 0, 4);
            s.Write(data, 0, data.Length);
            var crcInput = new byte[4 + data.Length];
            Buffer.BlockCopy(typeBytes, 0, crcInput, 0, 4);
            Buffer.BlockCopy(data, 0, crcInput, 4, data.Length);
            var crc = new byte[4];
            WriteBe(crc, 0, Crc32(crcInput));
            s.Write(crc, 0, 4);
        }

        private static void WriteBe(byte[] buf, int offset, uint v)
        {
            buf[offset] = (byte)(v >> 24);
            buf[offset + 1] = (byte)(v >> 16);
            buf[offset + 2] = (byte)(v >> 8);
            buf[offset + 3] = (byte)v;
        }

        private static uint[] _crcTable;

        private static uint Crc32(byte[] data)
        {
            if (_crcTable == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    var c = n;
                    for (var k = 0; k < 8; k++)
                    {
                        c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    }

                    t[n] = c;
                }

                _crcTable = t;
            }

            var crc = 0xFFFFFFFFu;
            foreach (var d in data)
            {
                crc = _crcTable[(crc ^ d) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ 0xFFFFFFFFu;
        }
    }
}
