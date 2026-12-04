using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NavaPlayer.Services;

/// <summary>
/// Minimal QR Code encoder (ISO/IEC 18004, byte mode, error correction level M), after Project
/// Nayuki's reference implementation. Enough for the phone-remote link; no package needed.
/// </summary>
public sealed class QrCode
{
    public int Size { get; }
    private readonly bool[,] _modules;   // [y, x], true = dark
    private readonly bool[,] _isFunction;
    private readonly int _version;

    private const int EclM = 1;          // index into the tables (L, M, Q, H)
    private const int EclMFormatBits = 0;

    private static readonly int[][] EccCodewordsPerBlock =
    {
        new[] { -1, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
        new[] { -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 },
        new[] { -1, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
        new[] { -1, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
    };

    private static readonly int[][] NumErrorCorrectionBlocks =
    {
        new[] { -1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 },
        new[] { -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 },
        new[] { -1, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68 },
        new[] { -1, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81 },
    };

    public static QrCode Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        for (int ver = 1; ver <= 40; ver++)
        {
            int capacityBits = NumDataCodewords(ver) * 8;
            int countBits = ver <= 9 ? 8 : 16;
            int used = 4 + countBits + data.Length * 8;
            if (data.Length >= 1 << countBits || used > capacityBits) continue;

            var bits = new List<bool>(capacityBits);
            void Append(int value, int len) { for (int i = len - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); }
            Append(0b0100, 4);                       // byte mode
            Append(data.Length, countBits);
            foreach (var b in data) Append(b, 8);
            Append(0, Math.Min(4, capacityBits - bits.Count));   // terminator
            Append(0, (8 - bits.Count % 8) % 8);                 // to a byte boundary
            for (int pad = 0xEC; bits.Count < capacityBits; pad ^= 0xEC ^ 0x11) Append(pad, 8);

            var codewords = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) codewords[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            return new QrCode(ver, codewords);
        }
        throw new ArgumentException("Text too long for a QR code.");
    }

    private QrCode(int version, byte[] dataCodewords)
    {
        _version = version;
        Size = version * 4 + 17;
        _modules = new bool[Size, Size];
        _isFunction = new bool[Size, Size];
        DrawFunctionPatterns();
        DrawCodewords(AddEccAndInterleave(dataCodewords));

        // the mask with the lowest penalty
        int best = 0;
        long bestPenalty = long.MaxValue;
        for (int m = 0; m < 8; m++)
        {
            ApplyMask(m);
            DrawFormatBits(m);
            long p = Penalty();
            if (p < bestPenalty) { best = m; bestPenalty = p; }
            ApplyMask(m); // XOR again = undo
        }
        ApplyMask(best);
        DrawFormatBits(best);
    }

    public bool IsDark(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size && _modules[y, x];

    // ------------------------------------------------------------ layout

    private void SetFunction(int x, int y, bool dark)
    {
        _modules[y, x] = dark;
        _isFunction[y, x] = true;
    }

    private void DrawFunctionPatterns()
    {
        for (int i = 0; i < Size; i++)
        {
            SetFunction(6, i, i % 2 == 0);
            SetFunction(i, 6, i % 2 == 0);
        }
        DrawFinder(3, 3);
        DrawFinder(Size - 4, 3);
        DrawFinder(3, Size - 4);

        var align = AlignmentPositions();
        int n = align.Length;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                if (!(i == 0 && j == 0 || i == 0 && j == n - 1 || i == n - 1 && j == 0))
                    DrawAlignment(align[i], align[j]);

        DrawFormatBits(0);
        DrawVersion();
    }

    private void DrawFinder(int x, int y)
    {
        for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
            {
                int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                int xx = x + dx, yy = y + dy;
                if (xx >= 0 && xx < Size && yy >= 0 && yy < Size) SetFunction(xx, yy, dist != 2 && dist != 4);
            }
    }

    private void DrawAlignment(int x, int y)
    {
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                SetFunction(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
    }

    private int[] AlignmentPositions()
    {
        if (_version == 1) return Array.Empty<int>();
        int n = _version / 7 + 2;
        int step = (_version * 8 + n * 3 + 5) / (n * 4 - 4) * 2;
        var result = new int[n];
        result[0] = 6;
        for (int i = n - 1, pos = Size - 7; i >= 1; i--, pos -= step) result[i] = pos;
        return result;
    }

    private void DrawFormatBits(int mask)
    {
        int data = EclMFormatBits << 3 | mask;
        int rem = data;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int bits = (data << 10 | rem) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;

        for (int i = 0; i <= 5; i++) SetFunction(8, i, Bit(i));
        SetFunction(8, 7, Bit(6));
        SetFunction(8, 8, Bit(7));
        SetFunction(7, 8, Bit(8));
        for (int i = 9; i < 15; i++) SetFunction(14 - i, 8, Bit(i));

        for (int i = 0; i < 8; i++) SetFunction(Size - 1 - i, 8, Bit(i));
        for (int i = 8; i < 15; i++) SetFunction(8, Size - 15 + i, Bit(i));
        SetFunction(8, Size - 8, true);
    }

    private void DrawVersion()
    {
        if (_version < 7) return;
        int rem = _version;
        for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        long bits = (long)_version << 12 | (long)rem;
        for (int i = 0; i < 18; i++)
        {
            bool bit = ((bits >> i) & 1) != 0;
            int a = Size - 11 + i % 3, b = i / 3;
            SetFunction(a, b, bit);
            SetFunction(b, a, bit);
        }
    }

    private void DrawCodewords(byte[] data)
    {
        int i = 0;
        for (int right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < Size; vert++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? Size - 1 - vert : vert;
                    if (!_isFunction[y, x] && i < data.Length * 8)
                    {
                        _modules[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
                }
        }
    }

    private void ApplyMask(int mask)
    {
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                if (_isFunction[y, x]) continue;
                bool invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                };
                if (invert) _modules[y, x] = !_modules[y, x];
            }
    }

    /// <summary>Runs of five or more, 2×2 blocks and dark/light balance (the finder-look-alike rule is left out).</summary>
    private long Penalty()
    {
        long p = 0;
        for (int y = 0; y < Size; y++)
        {
            int run = 1;
            for (int x = 1; x < Size; x++)
            {
                if (_modules[y, x] == _modules[y, x - 1]) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                else run = 1;
            }
        }
        for (int x = 0; x < Size; x++)
        {
            int run = 1;
            for (int y = 1; y < Size; y++)
            {
                if (_modules[y, x] == _modules[y - 1, x]) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                else run = 1;
            }
        }
        for (int y = 0; y < Size - 1; y++)
            for (int x = 0; x < Size - 1; x++)
            {
                bool c = _modules[y, x];
                if (c == _modules[y, x + 1] && c == _modules[y + 1, x] && c == _modules[y + 1, x + 1]) p += 3;
            }
        int dark = 0;
        foreach (var m in _modules) if (m) dark++;
        int total = Size * Size;
        int k = (int)((Math.Abs(dark * 20L - total * 10L) + total - 1) / total) - 1;
        p += Math.Max(0, k) * 10;
        return p;
    }

    // ------------------------------------------------------------ error correction

    private static int NumRawDataModules(int ver)
    {
        int result = (16 * ver + 128) * ver + 64;
        if (ver >= 2)
        {
            int n = ver / 7 + 2;
            result -= (25 * n - 10) * n - 55;
            if (ver >= 7) result -= 36;
        }
        return result;
    }

    private static int NumDataCodewords(int ver) =>
        NumRawDataModules(ver) / 8 - EccCodewordsPerBlock[EclM][ver] * NumErrorCorrectionBlocks[EclM][ver];

    private byte[] AddEccAndInterleave(byte[] data)
    {
        int numBlocks = NumErrorCorrectionBlocks[EclM][_version];
        int blockEccLen = EccCodewordsPerBlock[EclM][_version];
        int rawCodewords = NumRawDataModules(_version) / 8;
        int numShortBlocks = numBlocks - rawCodewords % numBlocks;
        int shortBlockLen = rawCodewords / numBlocks;

        var blocks = new byte[numBlocks][];
        var divisor = RsDivisor(blockEccLen);
        for (int i = 0, k = 0; i < numBlocks; i++)
        {
            int len = shortBlockLen - blockEccLen + (i < numShortBlocks ? 0 : 1);
            var dat = data.AsSpan(k, len).ToArray();
            k += len;
            var block = new byte[shortBlockLen + 1];
            Array.Copy(dat, block, dat.Length);
            var ecc = RsRemainder(dat, divisor);
            Array.Copy(ecc, 0, block, block.Length - blockEccLen, ecc.Length);
            blocks[i] = block;
        }

        var result = new byte[rawCodewords];
        for (int i = 0, k = 0; i < blocks[0].Length; i++)
            for (int j = 0; j < blocks.Length; j++)
                if (i != shortBlockLen - blockEccLen || j >= numShortBlocks) // skip the pad byte of short blocks
                    result[k++] = blocks[j][i];
        return result;
    }

    private static byte[] RsDivisor(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < result.Length; j++)
            {
                result[j] = (byte)RsMultiply(result[j], root);
                if (j + 1 < result.Length) result[j] ^= result[j + 1];
            }
            root = RsMultiply(root, 0x02);
        }
        return result;
    }

    private static byte[] RsRemainder(byte[] data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var b in data)
        {
            int factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (int i = 0; i < result.Length; i++) result[i] ^= (byte)RsMultiply(divisor[i], factor);
        }
        return result;
    }

    private static int RsMultiply(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return z;
    }

    // ------------------------------------------------------------ output

    /// <summary>Crisp vector image: dark modules on white with the standard 4-module quiet zone.</summary>
    public DrawingImage ToImage(Color dark, Color light)
    {
        const int quiet = 4;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    if (!_modules[y, x]) continue;
                    ctx.BeginFigure(new Point(x + quiet, y + quiet), true, true);
                    ctx.LineTo(new Point(x + quiet + 1, y + quiet), false, false);
                    ctx.LineTo(new Point(x + quiet + 1, y + quiet + 1), false, false);
                    ctx.LineTo(new Point(x + quiet, y + quiet + 1), false, false);
                }
        }
        geo.Freeze();
        var group = new DrawingGroup();
        int full = Size + quiet * 2;
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(light), null, new RectangleGeometry(new Rect(0, 0, full, full))));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(dark), null, geo));
        group.Freeze();
        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    /// <summary>PNG with <paramref name="scale"/> pixels per module (tests and sharing).</summary>
    public byte[] ToPng(int scale = 8)
    {
        const int quiet = 4;
        int full = (Size + quiet * 2) * scale;
        var pixels = new byte[full * full];
        for (int py = 0; py < full; py++)
            for (int px = 0; px < full; px++)
                pixels[py * full + px] = IsDark(px / scale - quiet, py / scale - quiet) ? (byte)0 : (byte)255;
        var bmp = BitmapSource.Create(full, full, 96, 96, PixelFormats.Gray8, null, pixels, full);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
