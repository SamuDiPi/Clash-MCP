using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ClashMcp.Core;

/// <summary>
/// A small writer of PDF pages, written here so that the program needs no library: A4 pages,
/// the two Helvetica faces every reader has (no font is embedded), lines, filled boxes and JPEG
/// pictures. Text is written in the Windows Latin alphabet, which has the Italian letters.
/// </summary>
public sealed class PdfWriter
{
    public const double PageWidth = 595.28, PageHeight = 841.89;

    readonly List<StringBuilder> _pages = new();
    readonly List<(byte[] Data, int Width, int Height, int Components)> _images = new();
    readonly Dictionary<byte[], int> _imageIndex = new(ReferenceEqualityComparer.Instance);
    StringBuilder _page = null!;

    public int PageCount => _pages.Count;

    public void NewPage()
    {
        _page = new StringBuilder();
        _pages.Add(_page);
    }

    /// <summary>The page being written, counted from 0. Footers are written on each page at the end.</summary>
    public void OnPage(int index) => _page = _pages[index];

    static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    static double Y(double top) => PageHeight - top;

    /// <summary>Writes one line of text with its baseline at <paramref name="top"/> points from the top of the page.</summary>
    public void Text(double x, double top, string text, double size, bool bold = false, (byte R, byte G, byte B)? color = null)
    {
        if (text.Length == 0) return;
        if (color is (byte r, byte g, byte b)) _page.Append(N(r / 255.0)).Append(' ').Append(N(g / 255.0)).Append(' ').Append(N(b / 255.0)).Append(" rg\n");
        _page.Append("BT /").Append(bold ? "F2" : "F1").Append(' ').Append(N(size)).Append(" Tf ").Append(N(x)).Append(' ').Append(N(Y(top))).Append(" Td (");
        foreach (char ch in text)
        {
            byte code = Code(ch);
            if (code is (byte)'(' or (byte)')' or (byte)'\\') _page.Append('\\');
            _page.Append((char)code);
        }
        _page.Append(") Tj ET\n");
        if (color is not null) _page.Append("0 0 0 rg\n");
    }

    public void Fill(double x, double top, double width, double height, (byte R, byte G, byte B) color)
    {
        _page.Append("q ").Append(N(color.R / 255.0)).Append(' ').Append(N(color.G / 255.0)).Append(' ').Append(N(color.B / 255.0)).Append(" rg ")
             .Append(N(x)).Append(' ').Append(N(Y(top + height))).Append(' ').Append(N(width)).Append(' ').Append(N(height)).Append(" re f Q\n");
    }

    public void Frame(double x, double top, double width, double height, double line = 0.5, byte gray = 150)
    {
        _page.Append("q ").Append(N(gray / 255.0)).Append(" G ").Append(N(line)).Append(" w ")
             .Append(N(x)).Append(' ').Append(N(Y(top + height))).Append(' ').Append(N(width)).Append(' ').Append(N(height)).Append(" re S Q\n");
    }

    public void Line(double x1, double top1, double x2, double top2, double line = 1, byte gray = 0)
    {
        _page.Append("q ").Append(N(gray / 255.0)).Append(" G ").Append(N(line)).Append(" w ")
             .Append(N(x1)).Append(' ').Append(N(Y(top1))).Append(" m ").Append(N(x2)).Append(' ').Append(N(Y(top2))).Append(" l S Q\n");
    }

    /// <summary>The width and height of a JPEG picture, or null when the data is not one this writer can place.</summary>
    public static (int Width, int Height, int Components)? JpegSize(byte[] data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return null;
        int i = 2;
        while (i + 9 < data.Length)
        {
            if (data[i] != 0xFF) return null;
            byte marker = data[i + 1];
            if (marker == 0xFF) { i++; continue; }
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; }
            int length = (data[i + 2] << 8) | data[i + 3];
            if (length < 2) return null;
            // Start of frame: every kind but the huffman table (C4), the arithmetic one (C8, CC).
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                int height = (data[i + 5] << 8) | data[i + 6], width = (data[i + 7] << 8) | data[i + 8], components = data[i + 9];
                return width > 0 && height > 0 && components is 1 or 3 or 4 ? (width, height, components) : null;
            }
            i += 2 + length;
        }
        return null;
    }

    /// <summary>Places a JPEG picture in the given box, keeping its proportions. Returns the height used, 0 when the data is no JPEG.</summary>
    public double Image(byte[] jpeg, double x, double top, double maxWidth, double maxHeight)
    {
        if (JpegSize(jpeg) is not (int w, int h, int components)) return 0;
        if (!_imageIndex.TryGetValue(jpeg, out int index))
        {
            index = _images.Count;
            _images.Add((jpeg, w, h, components));
            _imageIndex[jpeg] = index;
        }
        double scale = Math.Min(maxWidth / w, maxHeight / h);
        double width = w * scale, height = h * scale;
        _page.Append("q ").Append(N(width)).Append(" 0 0 ").Append(N(height)).Append(' ').Append(N(x)).Append(' ').Append(N(Y(top + height)))
             .Append(" cm /Im").Append(index).Append(" Do Q\n");
        Frame(x, top, width, height);
        return height;
    }

    // ---- text measure ------------------------------------------------------

    /// <summary>The code of a character in the Windows Latin alphabet, with a near letter for the ones it lacks.</summary>
    public static byte Code(char ch)
    {
        if (ch is >= ' ' and <= '~') return (byte)ch;
        if (ch is >= '\u00A0' and <= '\u00FF') return (byte)ch;
        return ch switch
        {
            '€' => 0x80, '‚' => 0x82, '„' => 0x84, '…' => 0x85, '‘' => 0x91, '’' => 0x92, '“' => 0x93, '”' => 0x94,
            '•' => 0x95, '–' => 0x96, '—' => 0x97, '™' => 0x99, '\t' => (byte)' ', '≥' => (byte)'>', '≤' => (byte)'<',
            '→' => (byte)'>', '−' => (byte)'-',
            _ => (byte)'?',
        };
    }

    // Widths of Helvetica and Helvetica-Bold, in thousandths of the size, for the codes 32 to 126.
    static readonly short[] Regular =
    {
        278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
        1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
        333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,556,556,333,500,278,556,500,722,500,500,500,334,260,334,584,
    };
    static readonly short[] Bold =
    {
        278,333,474,556,556,889,722,238,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,333,333,584,584,584,611,
        975,722,722,722,722,667,611,778,722,278,556,722,611,833,722,778,667,778,722,667,611,722,667,944,667,667,611,333,278,333,584,556,
        333,556,611,556,611,556,333,611,611,278,278,556,278,889,611,611,611,611,389,556,333,611,556,778,556,556,500,389,280,389,584,
    };

    static int Width(byte code, bool bold)
    {
        if (code is >= 32 and <= 126) return (bold ? Bold : Regular)[code - 32];
        // Accented letters are as wide as their plain letter.
        char plain = code switch
        {
            >= 0xC0 and <= 0xC5 => 'A', 0xC7 => 'C', >= 0xC8 and <= 0xCB => 'E', >= 0xCC and <= 0xCF => 'I', 0xD1 => 'N',
            >= 0xD2 and <= 0xD6 => 'O', >= 0xD9 and <= 0xDC => 'U', >= 0xE0 and <= 0xE5 => 'a', 0xE7 => 'c', >= 0xE8 and <= 0xEB => 'e',
            >= 0xEC and <= 0xEF => 'i', 0xF1 => 'n', >= 0xF2 and <= 0xF6 => 'o', >= 0xF9 and <= 0xFC => 'u',
            _ => '\0',
        };
        if (plain != '\0') return Width((byte)plain, bold) + (plain == 'i' && !bold ? 56 : 0);
        return code switch
        {
            0x97 or 0x85 => 1000, 0x91 or 0x92 => bold ? 278 : 222, 0x93 or 0x94 => bold ? 500 : 333, 0xB0 => 400,
            0xB7 or 0xA0 => 278, 0x95 => 350, 0xD7 or 0xB1 => 584,
            _ => 556,
        };
    }

    public static double Measure(string text, double size, bool bold = false)
    {
        int sum = 0;
        foreach (char ch in text) sum += Width(Code(ch), bold);
        return sum * size / 1000.0;
    }

    /// <summary>Breaks a text into lines no wider than <paramref name="width"/>; a word too long is cut.</summary>
    public static List<string> Wrap(string? text, double width, double size, bool bold = false)
    {
        var lines = new List<string>();
        foreach (string paragraph in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var line = new StringBuilder();
            foreach (string word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string next = line.Length == 0 ? word : line + " " + word;
                if (Measure(next, size, bold) <= width) { line.Clear().Append(next); continue; }
                if (line.Length > 0) { lines.Add(line.ToString()); line.Clear(); }
                string rest = word;
                while (Measure(rest, size, bold) > width && rest.Length > 1)
                {
                    int take = rest.Length - 1;
                    while (take > 1 && Measure(rest[..take], size, bold) > width) take--;
                    lines.Add(rest[..take]);
                    rest = rest[take..];
                }
                line.Append(rest);
            }
            lines.Add(line.ToString());
        }
        while (lines.Count > 1 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    // ---- the file ----------------------------------------------------------

    public byte[] ToBytes(string title, DateTime at)
    {
        var output = new MemoryStream();
        var offsets = new List<long>();
        void Raw(string s) { byte[] b = Encoding.Latin1.GetBytes(s); output.Write(b, 0, b.Length); }
        int Begin() { offsets.Add(output.Position); Raw($"{offsets.Count} 0 obj\n"); return offsets.Count; }
        void Stream(string dictionary, byte[] data)
        {
            Raw($"<<{dictionary} /Length {data.Length}>>\nstream\n");
            output.Write(data, 0, data.Length);
            Raw("\nendstream\nendobj\n");
        }

        Raw("%PDF-1.4\n%\u00E2\u00E3\u00CF\u00D3\n");
        // Fixed numbers: 1 catalog, 2 page tree, 3 and 4 the fonts, 5 the information; then pictures, then pages.
        int pageTreeId = 2;
        Begin(); Raw("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        int firstImage = 6, firstPage = firstImage + _images.Count;
        var kids = string.Join(" ", Enumerable.Range(0, _pages.Count).Select(i => $"{firstPage + 2 * i} 0 R"));
        Begin(); Raw($"<< /Type /Pages /Kids [{kids}] /Count {_pages.Count} >>\nendobj\n");
        Begin(); Raw("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");
        Begin(); Raw("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");
        Begin(); Raw($"<< /Title {Utf16(title)} /Producer (Clash-MCP {BuildInfo.Version}) /CreationDate (D:{at.ToLocalTime():yyyyMMddHHmmss}) >>\nendobj\n");

        foreach ((byte[] data, int w, int h, int components) in _images)
        {
            Begin();
            string space = components switch { 1 => "/DeviceGray", 4 => "/DeviceCMYK /Decode [1 0 1 0 1 0 1 0]", _ => "/DeviceRGB" };
            Stream($" /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace {space} /BitsPerComponent 8 /Filter /DCTDecode", data);
        }
        string images = string.Join(" ", Enumerable.Range(0, _images.Count).Select(i => $"/Im{i} {firstImage + i} 0 R"));
        for (int i = 0; i < _pages.Count; i++)
        {
            int id = Begin();
            Raw($"<< /Type /Page /Parent {pageTreeId} 0 R /MediaBox [0 0 {N(PageWidth)} {N(PageHeight)}] " +
                $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> /XObject << {images} >> >> /Contents {id + 1} 0 R >>\nendobj\n");
            Begin();
            Stream(" /Filter /FlateDecode", Deflate(Encoding.Latin1.GetBytes(_pages[i].ToString())));
        }

        long xref = output.Position;
        Raw($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) Raw($"{o:0000000000} 00000 n \n");
        Raw($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 5 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    static string Utf16(string s)
    {
        var hex = new StringBuilder("<FEFF");
        foreach (char ch in s) hex.Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
        return hex.Append('>').ToString();
    }

    static byte[] Deflate(byte[] data)
    {
        var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data, 0, data.Length);
        return output.ToArray();
    }
}
