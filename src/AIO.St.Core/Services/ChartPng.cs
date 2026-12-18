using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace AIO.St.Core.Services;

/// <summary>
/// Minimal dependency-free raster canvas with a PNG encoder (RGB, 8 bit, zlib).
/// Used to draw report charts (temperature lines, benchmark bars) without
/// System.Drawing / SkiaSharp so it works on any .NET 8 platform.
/// Coordinates and sizes are "logical" pixels; the canvas renders at
/// <c>supersample</c>x and box-filters down for simple anti-aliasing.
/// </summary>
internal sealed class ChartCanvas
{
    public readonly struct Rgb
    {
        public readonly byte R, G, B;

        public Rgb(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }

        public static Rgb FromHex(string hex)
        {
            var s = (hex ?? "").TrimStart('#');
            if (s.Length < 6)
            {
                return new Rgb(0, 0, 0);
            }
            return new Rgb(
                Convert.ToByte(s.Substring(0, 2), 16),
                Convert.ToByte(s.Substring(2, 2), 16),
                Convert.ToByte(s.Substring(4, 2), 16));
        }
    }

    public static readonly Rgb White = new(255, 255, 255);
    public static readonly Rgb Black = new(31, 36, 48);

    private readonly int _logicalW;
    private readonly int _logicalH;
    private readonly int _ss;
    private readonly int _w;
    private readonly int _h;
    private readonly byte[] _px;

    public ChartCanvas(int width, int height, int supersample = 2)
    {
        _logicalW = Math.Max(1, width);
        _logicalH = Math.Max(1, height);
        _ss = Math.Max(1, supersample);
        _w = _logicalW * _ss;
        _h = _logicalH * _ss;
        _px = new byte[_w * _h * 3];
        for (int i = 0; i < _px.Length; i++)
        {
            _px[i] = 255;
        }
    }

    public int Width => _logicalW;
    public int Height => _logicalH;

    private void SetPixel(int x, int y, Rgb c)
    {
        if (x < 0 || y < 0 || x >= _w || y >= _h) return;
        int i = (y * _w + x) * 3;
        _px[i] = c.R;
        _px[i + 1] = c.G;
        _px[i + 2] = c.B;
    }

    public void FillRect(double x, double y, double w, double h, Rgb color)
    {
        int x0 = (int)Math.Floor(x * _ss);
        int y0 = (int)Math.Floor(y * _ss);
        int x1 = (int)Math.Ceiling((x + w) * _ss);
        int y1 = (int)Math.Ceiling((y + h) * _ss);
        x0 = Math.Max(0, x0);
        y0 = Math.Max(0, y0);
        x1 = Math.Min(_w, x1);
        y1 = Math.Min(_h, y1);
        for (int py = y0; py < y1; py++)
        {
            for (int px = x0; px < x1; px++)
            {
                SetPixel(px, py, color);
            }
        }
    }

    public void DrawLine(double x1, double y1, double x2, double y2, double thickness, Rgb color)
    {
        double half = Math.Max(0.5, thickness / 2.0);
        double minX = Math.Min(x1, x2) - half - 1;
        double maxX = Math.Max(x1, x2) + half + 1;
        double minY = Math.Min(y1, y2) - half - 1;
        double maxY = Math.Max(y1, y2) + half + 1;

        int px0 = Math.Max(0, (int)Math.Floor(minX * _ss));
        int py0 = Math.Max(0, (int)Math.Floor(minY * _ss));
        int px1 = Math.Min(_w - 1, (int)Math.Ceiling(maxX * _ss));
        int py1 = Math.Min(_h - 1, (int)Math.Ceiling(maxY * _ss));

        double dx = x2 - x1;
        double dy = y2 - y1;
        double len2 = dx * dx + dy * dy;
        double halfS = half;

        for (int py = py0; py <= py1; py++)
        {
            double ly = (py + 0.5) / _ss;
            for (int px = px0; px <= px1; px++)
            {
                double lx = (px + 0.5) / _ss;
                double t = len2 <= 1e-9 ? 0 : ((lx - x1) * dx + (ly - y1) * dy) / len2;
                if (t < 0) t = 0;
                else if (t > 1) t = 1;
                double cx = x1 + t * dx;
                double cy = y1 + t * dy;
                double ddx = lx - cx;
                double ddy = ly - cy;
                if (ddx * ddx + ddy * ddy <= halfS * halfS)
                {
                    SetPixel(px, py, color);
                }
            }
        }
    }

    public void DrawCircle(double cx, double cy, double radius, Rgb color)
    {
        double r2 = radius * radius;
        int px0 = Math.Max(0, (int)Math.Floor((cx - radius - 1) * _ss));
        int py0 = Math.Max(0, (int)Math.Floor((cy - radius - 1) * _ss));
        int px1 = Math.Min(_w - 1, (int)Math.Ceiling((cx + radius + 1) * _ss));
        int py1 = Math.Min(_h - 1, (int)Math.Ceiling((cy + radius + 1) * _ss));
        for (int py = py0; py <= py1; py++)
        {
            double ly = (py + 0.5) / _ss;
            for (int px = px0; px <= px1; px++)
            {
                double lx = (px + 0.5) / _ss;
                double dx = lx - cx;
                double dy = ly - cy;
                if (dx * dx + dy * dy <= r2)
                {
                    SetPixel(px, py, color);
                }
            }
        }
    }

    public void DrawPolyline(IReadOnlyList<(double X, double Y)> points, double thickness, Rgb color)
    {
        if (points == null || points.Count == 0) return;
        if (points.Count == 1)
        {
            DrawCircle(points[0].X, points[0].Y, Math.Max(1, thickness), color);
            return;
        }
        for (int i = 1; i < points.Count; i++)
        {
            DrawLine(points[i - 1].X, points[i - 1].Y, points[i].X, points[i].Y, thickness, color);
        }
    }

    // ------------------------------------------------------------------ 5x7 text

    private static readonly Dictionary<char, string[]> Font = BuildFont();

    private static Dictionary<char, string[]> BuildFont()
    {
        var f = new Dictionary<char, string[]>();
        void Add(char c, string rows)
        {
            var parts = rows.Split('/');
            f[c] = parts;
        }

        Add('0', "01110/10001/10011/10101/11001/10001/01110");
        Add('1', "00100/01100/00100/00100/00100/00100/01110");
        Add('2', "01110/10001/00001/00010/00100/01000/11111");
        Add('3', "11110/00001/00001/01110/00001/00001/11110");
        Add('4', "00010/00110/01010/10010/11111/00010/00010");
        Add('5', "11111/10000/11110/00001/00001/10001/01110");
        Add('6', "00110/01000/10000/11110/10001/10001/01110");
        Add('7', "11111/00001/00010/00100/01000/01000/01000");
        Add('8', "01110/10001/10001/01110/10001/10001/01110");
        Add('9', "01110/10001/10001/01111/00001/00010/01100");
        Add('.', "00000/00000/00000/00000/00000/00110/00110");
        Add(',', "00000/00000/00000/00000/00110/00100/01000");
        Add('-', "00000/00000/00000/11111/00000/00000/00000");
        Add(':', "00000/00110/00110/00000/00110/00110/00000");
        Add('/', "00001/00010/00010/00100/01000/01000/10000");
        Add('%', "11000/11001/00010/00100/01000/10011/00011");
        Add('+', "00000/00100/00100/11111/00100/00100/00000");
        Add('?', "01110/10001/00001/00010/00100/00000/00100");
        Add('\u00B0', "01100/10010/10010/01100/00000/00000/00000");
        Add('C', "01110/10001/10000/10000/10000/10001/01110");
        Add('G', "01110/10001/10000/10111/10001/10001/01111");
        Add('P', "11110/10001/10001/11110/10000/10000/10000");
        Add('U', "10001/10001/10001/10001/10001/10001/01110");
        Add('s', "00000/00000/01111/10000/01110/00001/11110");
        Add('S', "01111/10000/10000/01110/00001/00001/11110");
        Add('M', "10001/11011/10101/10101/10001/10001/10001");
        Add('B', "11110/10001/10001/11110/10001/10001/11110");
        Add('A', "01110/10001/10001/11111/10001/10001/10001");
        Add('H', "10001/10001/10001/11111/10001/10001/10001");
        Add('E', "11111/10000/10000/11110/10000/10000/11111");
        Add('T', "11111/00100/00100/00100/00100/00100/00100");
        Add('D', "11110/10001/10001/10001/10001/10001/11110");
        Add('O', "01110/10001/10001/10001/10001/10001/01110");
        Add('N', "10001/11001/10101/10011/10001/10001/10001");
        return f;
    }

    /// <summary>Draws ASCII text using the built-in 5x7 bitmap font. Unsupported chars become '?'.</summary>
    public void DrawText(double x, double y, string? text, double pixelScale, Rgb color, bool alignRight = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        double scale = Math.Max(0.5, pixelScale);
        double charAdvance = 6 * scale;
        double totalW = text.Length * charAdvance - scale;
        double startX = alignRight ? x - totalW : x;
        double curX = startX;

        foreach (char raw in text)
        {
            char c = raw;
            if (c == ' ')
            {
                curX += charAdvance;
                continue;
            }
            if (c != 's' && char.IsLower(c))
            {
                c = char.ToUpperInvariant(c);
            }

            if (!Font.TryGetValue(c, out var glyph))
            {
                glyph = Font['?'];
            }

            for (int row = 0; row < glyph.Length && row < 7; row++)
            {
                string line = glyph[row];
                for (int col = 0; col < line.Length && col < 5; col++)
                {
                    if (line[col] == '1')
                    {
                        FillRect(curX + col * scale, y + row * scale, scale, scale, color);
                    }
                }
            }

            curX += charAdvance;
        }
    }

    // ------------------------------------------------------------------ PNG output

    /// <summary>Box-filters the supersampled buffer back to logical size and encodes as PNG.</summary>
    public byte[] ToPng()
    {
        int w = _logicalW;
        int h = _logicalH;
        var rgb = new byte[w * h * 3];
        int ss = _ss;
        int samples = ss * ss;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int sr = 0, sg = 0, sb = 0;
                for (int dy = 0; dy < ss; dy++)
                {
                    int py = y * ss + dy;
                    for (int dx = 0; dx < ss; dx++)
                    {
                        int px = x * ss + dx;
                        int i = (py * _w + px) * 3;
                        sr += _px[i];
                        sg += _px[i + 1];
                        sb += _px[i + 2];
                    }
                }
                int o = (y * w + x) * 3;
                rgb[o] = (byte)(sr / samples);
                rgb[o + 1] = (byte)(sg / samples);
                rgb[o + 2] = (byte)(sb / samples);
            }
        }

        return EncodePng(w, h, rgb);
    }

    private static byte[] EncodePng(int width, int height, byte[] rgb)
    {
        using var ms = new MemoryStream();

        // PNG signature
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

        // IHDR
        var ihdr = new byte[13];
        WriteUInt32BE(ihdr, 0, (uint)width);
        WriteUInt32BE(ihdr, 4, (uint)height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 2;  // color type: truecolor RGB
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(ms, "IHDR", ihdr);

        // IDAT: raw scanlines with filter byte 0, zlib compressed
        int rowBytes = width * 3;
        var raw = new byte[height * (rowBytes + 1)];
        for (int y = 0; y < height; y++)
        {
            int dst = y * (rowBytes + 1);
            raw[dst] = 0;
            Buffer.BlockCopy(rgb, y * rowBytes, raw, dst + 1, rowBytes);
        }

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(raw, 0, raw.Length);
        }
        WriteChunk(ms, "IDAT", compressed.ToArray());

        // IEND
        WriteChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    private static void WriteChunk(MemoryStream ms, string type, byte[] data)
    {
        var len = new byte[4];
        WriteUInt32BE(len, 0, (uint)data.Length);
        ms.Write(len, 0, 4);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        ms.Write(typeBytes, 0, 4);
        if (data.Length > 0)
        {
            ms.Write(data, 0, data.Length);
        }

        uint crc = Crc32.Compute(typeBytes, data);
        var crcBytes = new byte[4];
        WriteUInt32BE(crcBytes, 0, crc);
        ms.Write(crcBytes, 0, 4);
    }

    private static void WriteUInt32BE(byte[] buf, int offset, uint value)
    {
        buf[offset] = (byte)(value >> 24);
        buf[offset + 1] = (byte)(value >> 16);
        buf[offset + 2] = (byte)(value >> 8);
        buf[offset + 3] = (byte)value;
    }

    private static class Crc32
    {
        private static readonly uint[] Table = BuildTable();

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }
                table[n] = c;
            }
            return table;
        }

        public static uint Compute(byte[] type, byte[] data)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in type)
            {
                crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }
            foreach (byte b in data)
            {
                crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }
            return crc ^ 0xFFFFFFFFu;
        }
    }
}
