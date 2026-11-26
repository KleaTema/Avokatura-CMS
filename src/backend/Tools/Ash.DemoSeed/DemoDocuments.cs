using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Ash.DemoSeed;

/// <summary>
/// Small, valid documents with real-looking Albanian text: one-page PDFs and one .docx. The PDFs are written by hand with
/// the standard Helvetica font (WinAnsi: ë, ç, Ë, Ç included) — no PDFsharp: its font resolver is process-global and may
/// be set only once, and the report export of the in-process API (and the integration tests beside the seed) sets its own.
/// </summary>
internal static class DemoDocuments
{
    private static readonly Encoding WinAnsi = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    public static byte[] Pdf(string title, IReadOnlyList<string> lines)
    {
        // the page's text: (x, y, size, bold, text), PDF coordinates from the bottom (A4 = 595 x 842)
        var text = new List<(double Y, double Size, bool Bold, string Line)> { (782, 10.5, false, "REPUBLIKA E SHQIPËRISË"), (752, 14, true, title) };
        var y = 724.0;
        foreach (var line in lines.SelectMany(Wrap))
        {
            text.Add((y, 10.5, false, line));
            y -= 16;
        }

        var content = new StringBuilder();
        foreach (var (lineY, size, bold, line) in text)
        {
            content.Append(CultureInfo.InvariantCulture, $"BT /{(bold ? "F2" : "F1")} {size} Tf 60 {lineY} Td ({Escape(line)}) Tj ET\n");
        }

        var stream = WinAnsi.GetBytes(content.ToString());
        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 6 0 R >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            Join(Ascii($"<< /Length {stream.Length} >>\nstream\n"), stream, Ascii("\nendstream")),
            Join(Ascii("<< /Title ("), WinAnsi.GetBytes(Escape(title)), Ascii(") /Producer (Ash.DemoSeed) >>")),
        };

        using var output = new MemoryStream();
        output.Write(Ascii("%PDF-1.4\n%âãÏÓ\n"));
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            output.Write(Ascii($"{i + 1} 0 obj\n"));
            output.Write(objects[i]);
            output.Write(Ascii("\nendobj\n"));
        }

        var xref = output.Position;
        var table = new StringBuilder($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            table.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        table.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info {objects.Count} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        output.Write(Ascii(table.ToString()));
        return output.ToArray();
    }

    private static byte[] Ascii(string s) => Encoding.Latin1.GetBytes(s);

    private static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    public static byte[] Docx(string title, IReadOnlyList<string> paragraphs)
    {
        using var output = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(output, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var body = new Body();
            body.Append(new Paragraph(new Run(new RunProperties(new Bold()), new Text(title))));
            foreach (var p in paragraphs)
            {
                body.Append(new Paragraph(new Run(new Text(p) { Space = SpaceProcessingModeValues.Preserve })));
            }

            main.Document = new Document(body);
            main.Document.Save();
        }

        return output.ToArray();
    }

    private static IEnumerable<string> Wrap(string text)
    {
        const int width = 95;
        var line = string.Empty;
        foreach (var word in text.Split(' '))
        {
            if (line.Length + word.Length + 1 > width)
            {
                yield return line;
                line = word;
            }
            else
            {
                line = line.Length == 0 ? word : $"{line} {word}";
            }
        }

        yield return line;
    }
}
