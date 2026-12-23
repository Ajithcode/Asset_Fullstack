using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace A360.SharedPlatform.Api.ReportingEngine.ExportApi;

/// <summary>A bar of the export's chart.</summary>
public sealed record ReportChartBar(string Label, double Value);

/// <summary>What a PDF, Word or PowerPoint export shows: title, summary, chart and the rows as text.</summary>
public sealed record ReportDocument(
    string Title,
    string? Subtitle,
    IReadOnlyList<(string Label, string Value)> Summary,
    string? ChartTitle,
    IReadOnlyList<ReportChartBar> Chart,
    IReadOnlyList<string> Columns,
    IReadOnlyList<string[]> Rows,
    string? Note,
    DateTime GeneratedAt);

/// <summary>
/// Report files people read rather than process: PDF (written here, optionally AES-128 password protected), Word
/// (.docx) and PowerPoint (.pptx) through the Open XML SDK. Charts are simple bar charts of the report's totals.
/// </summary>
public static class ReportDocumentWriter
{
    // ── PDF ─────────────────────────────────────────────────────────────────

    private const double PageWidth = 842, PageHeight = 595, Margin = 36;

    private static readonly Encoding WinAnsi = CreateWinAnsi();

    private static Encoding CreateWinAnsi()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback);
    }

    /// <summary>A landscape A4 PDF; with <paramref name="password"/> it opens only with that password.</summary>
    public static byte[] Pdf(ReportDocument document, string? password = null, string? watermark = null)
    {
        var pages = new List<StringBuilder>();
        StringBuilder page = null!;
        double y = 0;

        void NewPage()
        {
            page = new StringBuilder();
            pages.Add(page);
            y = PageHeight - Margin;
            Text(page, Margin, 18, 7.5, $"{document.Title} · generated {document.GeneratedAt:dd MMM yyyy HH:mm} UTC", false, 0.45);
        }

        NewPage();
        Text(page, Margin, y - 18, 18, document.Title, true, 0.1);
        y -= 26;
        if (document.Subtitle is { Length: > 0 } subtitle)
        {
            Text(page, Margin, y - 11, 10, subtitle, false, 0.35);
            y -= 18;
        }

        y -= 6;
        if (document.Summary.Count > 0)
        {
            Text(page, Margin, y - 12, 12, "Summary", true, 0.15);
            y -= 20;
            foreach (var (label, value) in document.Summary)
            {
                Text(page, Margin, y - 10, 9.5, label, false, 0.4);
                Text(page, Margin + 170, y - 10, 9.5, Fit(value, 9.5, PageWidth - 2 * Margin - 170), true, 0.1);
                y -= 15;
            }

            y -= 10;
        }

        if (document.Chart.Count > 0)
        {
            var bars = document.Chart.Take(15).ToList();
            var height = 22 + bars.Count * 17;
            if (y - height < Margin) NewPage();
            Text(page, Margin, y - 12, 12, document.ChartTitle ?? "Chart", true, 0.15);
            y -= 24;
            var max = Math.Max(bars.Max(b => b.Value), 1e-9);
            var labelWidth = 160.0;
            var barSpace = PageWidth - 2 * Margin - labelWidth - 70;
            foreach (var bar in bars)
            {
                Text(page, Margin, y - 10, 9, Fit(bar.Label, 9, labelWidth - 8), false, 0.25);
                var width = Math.Max(1, barSpace * Math.Max(0, bar.Value) / max);
                page.Append(Inv($"0.263 0.094 1 rg {Margin + labelWidth:0.##} {y - 12:0.##} {width:0.##} 11 re f\n"));
                Text(page, Margin + labelWidth + width + 6, y - 10, 9, Number(bar.Value), true, 0.15);
                y -= 17;
            }

            y -= 12;
        }

        if (document.Columns.Count > 0)
        {
            var widths = Widths(document.Columns, document.Rows, PageWidth - 2 * Margin);
            const double rowHeight = 15, size = 8;

            void Header()
            {
                page.Append(Inv($"0.263 0.094 1 rg {Margin:0.##} {y - rowHeight:0.##} {PageWidth - 2 * Margin:0.##} {rowHeight:0.##} re f\n"));
                var x = Margin;
                for (var c = 0; c < document.Columns.Count; c++)
                {
                    Text(page, x + 3, y - 10.5, size, Fit(document.Columns[c], size, widths[c] - 6), true, 1, white: true);
                    x += widths[c];
                }

                y -= rowHeight;
            }

            if (y - 3 * rowHeight < Margin) NewPage();
            Header();
            for (var r = 0; r < document.Rows.Count; r++)
            {
                if (y - rowHeight < Margin + 10)
                {
                    NewPage();
                    Header();
                }

                if (r % 2 == 1) page.Append(Inv($"0.95 0.95 0.98 rg {Margin:0.##} {y - rowHeight:0.##} {PageWidth - 2 * Margin:0.##} {rowHeight:0.##} re f\n"));
                var x = Margin;
                var row = document.Rows[r];
                for (var c = 0; c < document.Columns.Count; c++)
                {
                    Text(page, x + 3, y - 10.5, size, Fit(c < row.Length ? row[c] : "", size, widths[c] - 6), false, 0.1);
                    x += widths[c];
                }

                y -= rowHeight;
            }
        }

        if (document.Note is { Length: > 0 } note)
        {
            if (y - 20 < Margin) NewPage();
            Text(page, Margin, y - 16, 8.5, note, false, 0.4);
        }

        for (var i = 0; i < pages.Count; i++)
        {
            Text(pages[i], PageWidth - Margin - 60, 18, 7.5, $"Page {i + 1} of {pages.Count}", false, 0.45);
            if (watermark is { Length: > 0 }) Watermark(pages[i], watermark);
        }

        return PdfFile.Build(pages.Select(p => WinAnsi.GetBytes(p.ToString())).ToList(), password);
    }

    private static void Text(StringBuilder page, double x, double y, double size, string text, bool bold, double gray, bool white = false)
    {
        var color = white ? "1 1 1" : Inv($"{gray:0.##} {gray:0.##} {gray:0.##}");
        page.Append(Inv($"BT {color} rg /{(bold ? "F2" : "F1")} {size:0.##} Tf {x:0.##} {y:0.##} Td ({Escape(text)}) Tj ET\n"));
    }

    /// <summary>Faint capitals from corner to corner, over the page's content.</summary>
    private static void Watermark(StringBuilder page, string text)
    {
        const double angle = Math.PI / 6, em = 0.62;   // Helvetica-Bold capitals are about 0.62 em wide
        var size = Math.Min(90, 680 / (text.Length * em));
        var half = text.Length * em * size / 2;
        var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
        var (x, y) = (PageWidth / 2 - half * cos + size * 0.36 * sin, PageHeight / 2 - half * sin - size * 0.36 * cos);
        page.Append(Inv($"q /G0 gs 0.4 0.4 0.45 rg BT /F2 {size:0.##} Tf {cos:0.####} {sin:0.####} {-sin:0.####} {cos:0.####} {x:0.##} {y:0.##} Tm ({Escape(text)}) Tj ET Q\n"));
    }

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '\\' or '(' or ')') builder.Append('\\').Append(ch);
            else if (ch is '\r' or '\n' or '\t') builder.Append(' ');
            else if (!char.IsControl(ch)) builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>Helvetica is about half an em wide per character on average; cut text to fit with an ellipsis.</summary>
    private static string Fit(string text, double size, double width)
    {
        var max = Math.Max(1, (int)(width / (size * 0.52)));
        return text.Length <= max ? text : text[..Math.Max(0, max - 1)] + "…";
    }

    private static double[] Widths(IReadOnlyList<string> columns, IReadOnlyList<string[]> rows, double total)
    {
        var weights = columns.Select((c, i) =>
            Math.Clamp(Math.Max(c.Length, rows.Take(200).Select(r => i < r.Length ? r[i].Length : 0).DefaultIfEmpty(0).Max()), 4, 40)).Select(w => (double)w).ToArray();
        var sum = weights.Sum();
        return weights.Select(w => total * w / sum).ToArray();
    }

    private static string Number(double value) =>
        Math.Abs(value % 1) < 1e-9 ? value.ToString("#,0", CultureInfo.InvariantCulture) : value.ToString("#,0.##", CultureInfo.InvariantCulture);

    /// <summary>The PDF objects, cross-reference table and (optionally) the standard security handler with AES-128.</summary>
    private static class PdfFile
    {
        private static readonly byte[] Padding =
        [
            0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
            0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A
        ];

        private const int Permissions = -4;

        public static byte[] Build(IReadOnlyList<byte[]> contents, string? password)
        {
            // 1 catalog, 2 pages, 3 F1, 4 F2, then per page: page object, content stream; encrypt dictionary last.
            var objects = new List<Func<int, byte[]>>();
            var fileId = RandomNumberGenerator.GetBytes(16);
            byte[]? key = null;
            string? encryptDictionary = null;
            if (password is not null)
            {
                var owner = Owner(RandomNumberGenerator.GetBytes(16), Pad(WinAnsi.GetBytes(password)));
                key = Key(Pad(WinAnsi.GetBytes(password)), owner, fileId);
                var user = User(key, fileId);
                encryptDictionary = $"<< /Filter /Standard /V 4 /R 4 /Length 128 /CF << /StdCF << /AuthEvent /DocOpen /CFM /AESV2 /Length 16 >> >> /StmF /StdCF /StrF /StdCF /O <{Hex(owner)}> /U <{Hex(user)}> /P {Permissions} >>";
            }

            var pageCount = contents.Count;
            var kids = string.Join(" ", Enumerable.Range(0, pageCount).Select(i => $"{5 + i * 2} 0 R"));
            objects.Add(_ => Ascii("<< /Type /Catalog /Pages 2 0 R >>"));
            objects.Add(_ => Ascii($"<< /Type /Pages /Kids [{kids}] /Count {pageCount} >>"));
            objects.Add(_ => Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
            objects.Add(_ => Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));
            for (var i = 0; i < pageCount; i++)
            {
                var content = contents[i];
                var contentNumber = 6 + i * 2;
                objects.Add(_ => Ascii(
                    $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> /ExtGState << /G0 << /ca 0.16 >> >> >> /Contents {contentNumber} 0 R >>"));
                objects.Add(number =>
                {
                    var data = key is null ? content : Encrypt(key, number, content);
                    return [.. Ascii($"<< /Length {data.Length} >>\nstream\n"), .. data, .. Ascii("\nendstream")];
                });
            }

            if (encryptDictionary is not null) objects.Add(_ => Ascii(encryptDictionary));

            using var output = new MemoryStream();
            void Write(byte[] bytes) => output.Write(bytes);
            Write([.. Ascii("%PDF-1.6\n%"), 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
            var offsets = new List<long>();
            for (var i = 0; i < objects.Count; i++)
            {
                offsets.Add(output.Position);
                Write(Ascii($"{i + 1} 0 obj\n"));
                Write(objects[i](i + 1));
                Write(Ascii("\nendobj\n"));
            }

            var xref = output.Position;
            var table = new StringBuilder($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
            foreach (var offset in offsets) table.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            var encrypt = encryptDictionary is null ? "" : $" /Encrypt {objects.Count} 0 R";
            table.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R{encrypt} /ID [<{Hex(fileId)}> <{Hex(fileId)}>] >>\nstartxref\n{xref}\n%%EOF\n");
            Write(Ascii(table.ToString()));
            return output.ToArray();
        }

        private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

        private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

        private static byte[] Pad(byte[] password) => [.. password.Take(32), .. Padding.Take(32 - Math.Min(32, password.Length))];

        /// <summary>Algorithm 3 (revision 3+): the O entry.</summary>
        private static byte[] Owner(byte[] ownerPassword, byte[] paddedUser)
        {
            var hash = MD5.HashData(Pad(ownerPassword));
            for (var i = 0; i < 50; i++) hash = MD5.HashData(hash);
            var result = Rc4(hash, paddedUser);
            for (var round = 1; round <= 19; round++) result = Rc4(hash.Select(b => (byte)(b ^ round)).ToArray(), result);
            return result;
        }

        /// <summary>Algorithm 2: the file key (16 bytes).</summary>
        private static byte[] Key(byte[] paddedUser, byte[] owner, byte[] fileId)
        {
            var hash = MD5.HashData([.. paddedUser, .. owner, .. BitConverter.GetBytes(Permissions), .. fileId]);
            for (var i = 0; i < 50; i++) hash = MD5.HashData(hash);
            return hash;
        }

        /// <summary>Algorithm 5 (revision 3+): the U entry.</summary>
        private static byte[] User(byte[] key, byte[] fileId)
        {
            var result = Rc4(key, MD5.HashData([.. Padding, .. fileId]));
            for (var round = 1; round <= 19; round++) result = Rc4(key.Select(b => (byte)(b ^ round)).ToArray(), result);
            return [.. result, .. new byte[16]];
        }

        /// <summary>AESV2: a per-object key, a random IV in front, AES-128-CBC with PKCS#7 padding.</summary>
        private static byte[] Encrypt(byte[] key, int objectNumber, byte[] data)
        {
            var objectKey = MD5.HashData([.. key, (byte)objectNumber, (byte)(objectNumber >> 8), (byte)(objectNumber >> 16), 0, 0, .. "sAlT"u8.ToArray()]);
            using var aes = Aes.Create();
            aes.Key = objectKey;
            var iv = RandomNumberGenerator.GetBytes(16);
            return [.. iv, .. aes.EncryptCbc(data, iv, PaddingMode.PKCS7)];
        }

        private static byte[] Rc4(byte[] key, byte[] data)
        {
            var s = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            for (int i = 0, j = 0; i < 256; i++)
            {
                j = (j + s[i] + key[i % key.Length]) & 0xFF;
                (s[i], s[j]) = (s[j], s[i]);
            }

            var output = new byte[data.Length];
            for (int n = 0, i = 0, j = 0; n < data.Length; n++)
            {
                i = (i + 1) & 0xFF;
                j = (j + s[i]) & 0xFF;
                (s[i], s[j]) = (s[j], s[i]);
                output[n] = (byte)(data[n] ^ s[(s[i] + s[j]) & 0xFF]);
            }

            return output;
        }
    }

    // ── Word ────────────────────────────────────────────────────────────────

    public static byte[] Docx(ReportDocument document)
    {
        using var stream = new MemoryStream();
        using (var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = word.AddMainDocumentPart();
            var body = new W.Body();
            main.Document = new W.Document(body);

            body.Append(Paragraph(document.Title, 36, bold: true, color: "2B1C8C"));
            if (document.Subtitle is { Length: > 0 } subtitle) body.Append(Paragraph(subtitle, 20, color: "666666"));
            body.Append(Paragraph($"Generated {document.GeneratedAt:dd MMM yyyy HH:mm} UTC", 16, color: "888888"));

            if (document.Summary.Count > 0)
            {
                body.Append(Paragraph("Summary", 26, bold: true));
                body.Append(Table(["Item", "Value"], document.Summary.Select(s => new[] { s.Label, s.Value }).ToList()));
            }

            if (document.Chart.Count > 0)
            {
                body.Append(Paragraph(document.ChartTitle ?? "Chart", 26, bold: true));
                var max = Math.Max(document.Chart.Max(b => b.Value), 1e-9);
                body.Append(Table(["", "", ""], document.Chart.Take(20)
                    .Select(b => new[] { b.Label, new string('█', Math.Max(1, (int)Math.Round(30 * Math.Max(0, b.Value) / max))), Number(b.Value) }).ToList(), header: false));
            }

            if (document.Columns.Count > 0)
            {
                body.Append(Paragraph("Data", 26, bold: true));
                body.Append(Table(document.Columns, document.Rows));
            }

            if (document.Note is { Length: > 0 } note) body.Append(Paragraph(note, 16, color: "888888"));

            // Landscape A4 with narrow margins.
            body.Append(new W.SectionProperties(
                new W.PageSize { Width = 16838, Height = 11906, Orient = W.PageOrientationValues.Landscape },
                new W.PageMargin { Top = 720, Bottom = 720, Left = 720, Right = 720, Header = 360, Footer = 360, Gutter = 0 }));
            main.Document.Save();
        }

        return stream.ToArray();
    }

    private static W.Paragraph Paragraph(string text, int halfPoints, bool bold = false, string? color = null)
    {
        var properties = new W.RunProperties(new W.FontSize { Val = halfPoints.ToString(CultureInfo.InvariantCulture) });
        if (bold) properties.Append(new W.Bold());
        if (color is not null) properties.Append(new W.Color { Val = color });
        return new W.Paragraph(new W.Run(properties, new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static W.Table Table(IReadOnlyList<string> columns, IReadOnlyList<string[]> rows, bool header = true)
    {
        var border = new W.TableBorders(
            new W.TopBorder { Val = W.BorderValues.Single, Size = 4, Color = "D0D0E0" }, new W.BottomBorder { Val = W.BorderValues.Single, Size = 4, Color = "D0D0E0" },
            new W.LeftBorder { Val = W.BorderValues.Single, Size = 4, Color = "D0D0E0" }, new W.RightBorder { Val = W.BorderValues.Single, Size = 4, Color = "D0D0E0" },
            new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4, Color = "D0D0E0" },
            new W.InsideVerticalBorder { Val = W.BorderValues.Single, Size = 4, Color = "D0D0E0" });
        var table = new W.Table(new W.TableProperties(border, new W.TableWidth { Type = W.TableWidthUnitValues.Pct, Width = "5000" }));
        W.TableCell Cell(string text, bool head) => new(
            new W.TableCellProperties(head ? new W.Shading { Fill = "4318FF", Val = W.ShadingPatternValues.Clear, Color = "auto" } : new W.Shading { Val = W.ShadingPatternValues.Nil }),
            new W.Paragraph(new W.Run(
                new W.RunProperties(new W.FontSize { Val = "16" }, head ? new W.Bold() : new W.Bold { Val = false }, new W.Color { Val = head ? "FFFFFF" : "222222" }),
                new W.Text(text) { Space = SpaceProcessingModeValues.Preserve })));
        if (header) table.Append(new W.TableRow(columns.Select(c => Cell(c, true))));
        foreach (var row in rows) table.Append(new W.TableRow(columns.Select((_, i) => Cell(i < row.Length ? row[i] : "", false))));
        return table;
    }

    // ── PowerPoint ──────────────────────────────────────────────────────────

    private const long SlideWidth = 12192000, SlideHeight = 6858000, Emu = 12700; // 16:9, EMU per point
    private const int RowsPerSlide = 12, MaxSlides = 40;

    public static byte[] Pptx(ReportDocument document)
    {
        using var stream = new MemoryStream();
        using (var presentation = PresentationDocument.Create(stream, PresentationDocumentType.Presentation))
        {
            var part = presentation.AddPresentationPart();
            part.Presentation = new P.Presentation();
            var (master, layout) = Master(part);

            var slides = new List<SlidePart>();
            SlidePart Slide(params OpenXmlElement[] shapes)
            {
                var slide = part.AddNewPart<SlidePart>();
                var tree = new P.ShapeTree(
                    new P.NonVisualGroupShapeProperties(new P.NonVisualDrawingProperties { Id = 1, Name = "" }, new P.NonVisualGroupShapeDrawingProperties(),
                        new P.ApplicationNonVisualDrawingProperties()),
                    new P.GroupShapeProperties(new A.TransformGroup()));
                uint id = 2;
                foreach (var shape in shapes)
                {
                    foreach (var drawing in shape.Descendants<P.NonVisualDrawingProperties>()) drawing.Id = id++;
                    tree.Append(shape);
                }

                slide.Slide = new P.Slide(new P.CommonSlideData(tree), new P.ColorMapOverride(new A.MasterColorMapping()));
                slide.AddPart(layout);
                slides.Add(slide);
                return slide;
            }

            Slide(Box(document.Title, 60, 200, 840, 80, 36, true, "2B1C8C"),
                Box($"{document.Subtitle}\nGenerated {document.GeneratedAt:dd MMM yyyy HH:mm} UTC", 60, 290, 840, 80, 16, false, "666666"));

            if (document.Summary.Count > 0)
            {
                Slide(Box("Summary", 40, 24, 880, 50, 28, true, "2B1C8C"),
                    Box(string.Join("\n", document.Summary.Select(s => $"{s.Label}: {s.Value}")), 40, 90, 880, 420, 16, false, "222222"));
            }

            if (document.Chart.Count > 0)
            {
                var bars = document.Chart.Take(12).ToList();
                var max = Math.Max(bars.Max(b => b.Value), 1e-9);
                var shapes = new List<OpenXmlElement> { Box(document.ChartTitle ?? "Chart", 40, 24, 880, 50, 28, true, "2B1C8C") };
                for (var i = 0; i < bars.Count; i++)
                {
                    var y = 95 + i * 34;
                    var width = Math.Max(2, 560 * Math.Max(0, bars[i].Value) / max);
                    shapes.Add(Box(bars[i].Label, 40, y, 220, 30, 12, false, "333333"));
                    shapes.Add(Bar(270, y + 4, width, 22));
                    shapes.Add(Box(Number(bars[i].Value), 275 + width, y, 120, 30, 12, true, "333333"));
                }

                Slide([.. shapes]);
            }

            var chunks = document.Rows.Chunk(RowsPerSlide).Take(MaxSlides).ToList();
            for (var i = 0; i < chunks.Count; i++)
            {
                Slide(Box(chunks.Count > 1 ? $"Data ({i + 1} of {chunks.Count})" : "Data", 40, 18, 880, 44, 24, true, "2B1C8C"),
                    TableFrame(document.Columns, chunks[i]));
            }

            if (document.Note is { Length: > 0 } note || document.Rows.Chunk(RowsPerSlide).Count() > MaxSlides)
            {
                Slide(Box("Note", 40, 24, 880, 50, 28, true, "2B1C8C"),
                    Box(document.Note ?? $"Only the first {MaxSlides * RowsPerSlide} rows are shown; export to Excel for every row.", 40, 90, 880, 200, 16, false, "444444"));
            }

            var ids = new P.SlideIdList();
            uint slideId = 256;
            foreach (var slide in slides) ids.Append(new P.SlideId { Id = slideId++, RelationshipId = part.GetIdOfPart(slide) });
            part.Presentation.Append(
                new P.SlideMasterIdList(new P.SlideMasterId { Id = 2147483648U, RelationshipId = part.GetIdOfPart(master) }),
                ids,
                new P.SlideSize { Cx = (int)SlideWidth, Cy = (int)SlideHeight },
                new P.NotesSize { Cx = 6858000, Cy = 9144000 },
                new P.DefaultTextStyle());
            part.Presentation.Save();
        }

        return stream.ToArray();
    }

    private static P.Shape Box(string text, double x, double y, double width, double height, int points, bool bold, string color)
    {
        var body = new P.TextBody(new A.BodyProperties { Wrap = A.TextWrappingValues.Square }, new A.ListStyle());
        foreach (var line in text.Split('\n'))
        {
            body.Append(new A.Paragraph(new A.Run(
                new A.RunProperties(new A.SolidFill(new A.RgbColorModelHex { Val = color })) { Language = "en-US", FontSize = points * 100, Bold = bold },
                new A.Text(line))));
        }

        return new P.Shape(
            new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 0, Name = "Text" }, new P.NonVisualShapeDrawingProperties(new A.ShapeLocks { NoGrouping = true }),
                new P.ApplicationNonVisualDrawingProperties()),
            new P.ShapeProperties(Frame(x, y, width, height), new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }),
            body);
    }

    private static P.Shape Bar(double x, double y, double width, double height) => new(
        new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 0, Name = "Bar" }, new P.NonVisualShapeDrawingProperties(),
            new P.ApplicationNonVisualDrawingProperties()),
        new P.ShapeProperties(Frame(x, y, width, height), new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle },
            new A.SolidFill(new A.RgbColorModelHex { Val = "4318FF" }), new A.Outline(new A.NoFill())),
        new P.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph()));

    private static A.Transform2D Frame(double x, double y, double width, double height) => new(
        new A.Offset { X = (long)(x * Emu), Y = (long)(y * Emu) }, new A.Extents { Cx = (long)(width * Emu), Cy = (long)(height * Emu) });

    private static P.GraphicFrame TableFrame(IReadOnlyList<string> columns, IReadOnlyList<string[]> rows)
    {
        const double width = 880, rowHeight = 30;
        var columnWidth = (long)(width / Math.Max(1, columns.Count) * Emu);
        var grid = new A.TableGrid(columns.Select(_ => new A.GridColumn { Width = columnWidth }));
        var table = new A.Table(new A.TableProperties { FirstRow = true, BandRow = true }, grid);

        A.TableCell Cell(string text, bool head) => new(
            new A.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(
                new A.RunProperties(new A.SolidFill(new A.RgbColorModelHex { Val = head ? "FFFFFF" : "222222" })) { Language = "en-US", FontSize = 1000, Bold = head },
                new A.Text(text.Length > 60 ? text[..59] + "…" : text)))),
            new A.TableCellProperties(new A.SolidFill(new A.RgbColorModelHex { Val = head ? "4318FF" : "F4F4FA" })));

        table.Append(new A.TableRow(columns.Select(c => Cell(c, true))) { Height = (long)(rowHeight * Emu) });
        foreach (var row in rows) table.Append(new A.TableRow(columns.Select((_, i) => Cell(i < row.Length ? row[i] : "", false))) { Height = (long)(rowHeight * Emu) });

        return new P.GraphicFrame(
            new P.NonVisualGraphicFrameProperties(new P.NonVisualDrawingProperties { Id = 0, Name = "Table" }, new P.NonVisualGraphicFrameDrawingProperties(),
                new P.ApplicationNonVisualDrawingProperties()),
            new P.Transform(new A.Offset { X = (long)(40 * Emu), Y = (long)(70 * Emu) }, new A.Extents { Cx = (long)(width * Emu), Cy = (long)(rowHeight * (rows.Count + 1) * Emu) }),
            new A.Graphic(new A.GraphicData(table) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/table" }));
    }

    /// <summary>The smallest valid slide master, layout and theme.</summary>
    private static (SlideMasterPart Master, SlideLayoutPart Layout) Master(PresentationPart part)
    {
        P.CommonSlideData EmptyTree() => new(new P.ShapeTree(
            new P.NonVisualGroupShapeProperties(new P.NonVisualDrawingProperties { Id = 1, Name = "" }, new P.NonVisualGroupShapeDrawingProperties(),
                new P.ApplicationNonVisualDrawingProperties()),
            new P.GroupShapeProperties(new A.TransformGroup())));

        var master = part.AddNewPart<SlideMasterPart>();
        var layout = master.AddNewPart<SlideLayoutPart>();
        layout.SlideLayout = new P.SlideLayout(EmptyTree(), new P.ColorMapOverride(new A.MasterColorMapping())) { Type = P.SlideLayoutValues.Blank };
        layout.AddPart(master);

        master.SlideMaster = new P.SlideMaster(
            EmptyTree(),
            new P.ColorMap
            {
                Background1 = A.ColorSchemeIndexValues.Light1, Text1 = A.ColorSchemeIndexValues.Dark1, Background2 = A.ColorSchemeIndexValues.Light2,
                Text2 = A.ColorSchemeIndexValues.Dark2, Accent1 = A.ColorSchemeIndexValues.Accent1, Accent2 = A.ColorSchemeIndexValues.Accent2,
                Accent3 = A.ColorSchemeIndexValues.Accent3, Accent4 = A.ColorSchemeIndexValues.Accent4, Accent5 = A.ColorSchemeIndexValues.Accent5,
                Accent6 = A.ColorSchemeIndexValues.Accent6, Hyperlink = A.ColorSchemeIndexValues.Hyperlink, FollowedHyperlink = A.ColorSchemeIndexValues.FollowedHyperlink
            },
            new P.SlideLayoutIdList(new P.SlideLayoutId { Id = 2147483649U, RelationshipId = master.GetIdOfPart(layout) }),
            new P.TextStyles(new P.TitleStyle(), new P.BodyStyle(), new P.OtherStyle()));

        var theme = master.AddNewPart<ThemePart>();
        theme.Theme = new A.Theme(new A.ThemeElements(
            new A.ColorScheme(
                new A.Dark1Color(new A.SystemColor { Val = A.SystemColorValues.WindowText, LastColor = "000000" }),
                new A.Light1Color(new A.SystemColor { Val = A.SystemColorValues.Window, LastColor = "FFFFFF" }),
                new A.Dark2Color(new A.RgbColorModelHex { Val = "2B1C8C" }), new A.Light2Color(new A.RgbColorModelHex { Val = "F4F4FA" }),
                new A.Accent1Color(new A.RgbColorModelHex { Val = "4318FF" }), new A.Accent2Color(new A.RgbColorModelHex { Val = "6AD2FF" }),
                new A.Accent3Color(new A.RgbColorModelHex { Val = "05CD99" }), new A.Accent4Color(new A.RgbColorModelHex { Val = "FFB547" }),
                new A.Accent5Color(new A.RgbColorModelHex { Val = "EE5D50" }), new A.Accent6Color(new A.RgbColorModelHex { Val = "868CFF" }),
                new A.Hyperlink(new A.RgbColorModelHex { Val = "4318FF" }), new A.FollowedHyperlinkColor(new A.RgbColorModelHex { Val = "868CFF" })) { Name = "Asset360" },
            new A.FontScheme(
                new A.MajorFont(new A.LatinFont { Typeface = "Segoe UI" }, new A.EastAsianFont { Typeface = "" }, new A.ComplexScriptFont { Typeface = "" }),
                new A.MinorFont(new A.LatinFont { Typeface = "Segoe UI" }, new A.EastAsianFont { Typeface = "" }, new A.ComplexScriptFont { Typeface = "" })) { Name = "Asset360" },
            new A.FormatScheme(
                new A.FillStyleList(new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor }), new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor }),
                    new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor })),
                new A.LineStyleList(new A.Outline(new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor })) { Width = 9525 },
                    new A.Outline(new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor })) { Width = 25400 },
                    new A.Outline(new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor })) { Width = 38100 }),
                new A.EffectStyleList(new A.EffectStyle(new A.EffectList()), new A.EffectStyle(new A.EffectList()), new A.EffectStyle(new A.EffectList())),
                new A.BackgroundFillStyleList(new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor }),
                    new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor }), new A.SolidFill(new A.SchemeColor { Val = A.SchemeColorValues.PhColor })))
            { Name = "Asset360" })) { Name = "Asset360" };
        return (master, layout);
    }
}
