using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace YTranslate
{
    // A document opened for translation. Units are the translatable pieces in order:
    // contiguous slices for txt, paragraphs for docx, OCR lines for pdf. Rendering the
    // translated units reproduces the original format: txt byte-exact joins, docx keeps
    // every style and embedded object because only run text is rewritten, pdf becomes a
    // generated docx since the source layout cannot be reflowed without a PDF library.
    internal sealed class DocumentFile
    {
        public string Format;
        public string[] Units;
        public string Preview;
        public byte[] Package;
        public long Characters;
    }

    internal static class Documents
    {
        private static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);
        private static readonly XNamespace Word = XNamespace.Get("http://schemas.openxmlformats.org/wordprocessingml/2006/main");

        public static bool Supported(string path)
        {
            var extension = Path.GetExtension(path ?? "").ToLowerInvariant();
            return extension == ".txt" || extension == ".docx" || extension == ".pdf";
        }

        public static async Task<DocumentFile> Open(string path, string locale)
        {
            var extension = Path.GetExtension(path ?? "").ToLowerInvariant();
            if (extension == ".txt") return OpenText(path);
            if (extension == ".docx") return OpenDocx(path);
            if (extension == ".pdf") return await OpenPdf(path, locale).ConfigureAwait(false);
            throw new InvalidOperationException("只支持 txt、docx 和 pdf 文件。");
        }

        // Renders translated units back into the original format and returns file bytes.
        public static byte[] Render(DocumentFile file, string[] units)
        {
            if (file.Format == "txt") return new UTF8Encoding(true).GetBytes(string.Concat(units));
            if (file.Format == "docx") return RewriteDocx(file.Package, units);
            return BuildDocx(units);
        }

        private static DocumentFile OpenText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            string text;
            try { text = Utf8Strict.GetString(bytes); }
            catch (DecoderFallbackException)
            {
                try { text = Encoding.GetEncoding("GB18030").GetString(bytes); }
                catch { text = Encoding.Default.GetString(bytes); }
            }
            var units = Slice(text, 2500);
            return new DocumentFile { Format = "txt", Units = units, Preview = text,
                Characters = CountChars(units) };
        }

        // Splits text into contiguous slices ending at line boundaries where possible,
        // so concatenating the translated slices reconstructs the document byte-exactly.
        private static string[] Slice(string text, int limit)
        {
            if (text.Length == 0) return new string[0];
            if (text.Length <= limit) return new[] { text };
            var slices = new System.Collections.Generic.List<string>();
            var start = 0;
            while (start < text.Length)
            {
                var length = Math.Min(limit, text.Length - start);
                if (start + length < text.Length)
                {
                    var newline = text.LastIndexOf('\n', start + length - 1, length);
                    if (newline > start + length / 2) length = newline - start + 1;
                }
                slices.Add(text.Substring(start, length));
                start += length;
            }
            return slices.ToArray();
        }

        private static long CountChars(string[] units)
        {
            long total = 0;
            foreach (var unit in units) total += unit.Length;
            return total;
        }

        private static DocumentFile OpenDocx(string path)
        {
            var package = File.ReadAllBytes(path);
            var xml = DocumentXml(package);
            var paragraphs = xml.Descendants(Word + "p").ToArray();
            var units = paragraphs.Select(paragraph =>
                string.Concat(paragraph.Descendants(Word + "t").Select(node => node.Value))).ToArray();
            return new DocumentFile { Format = "docx", Units = units, Package = package,
                Preview = string.Join(Environment.NewLine, units).Trim(), Characters = CountChars(units) };
        }

        private static XDocument DocumentXml(byte[] package)
        {
            using (var zip = new ZipArchive(new MemoryStream(package, false), ZipArchiveMode.Read))
            {
                var entry = zip.GetEntry("word/document.xml");
                if (entry == null) throw new InvalidOperationException("docx 文档结构无效。");
                using (var stream = entry.Open())
                    return XDocument.Load(stream);
            }
        }

        // Replaces each paragraph's text in place: the first run keeps its formatting and
        // carries the whole translation, so headings, lists, tables, images and styles survive.
        private static byte[] RewriteDocx(byte[] package, string[] units)
        {
            var xml = DocumentXml(package);
            var paragraphs = xml.Descendants(Word + "p").ToArray();
            for (var index = 0; index < paragraphs.Length && index < units.Length; index++)
            {
                var nodes = paragraphs[index].Descendants(Word + "t").ToArray();
                if (nodes.Length == 0) continue;
                nodes[0].Value = units[index];
                nodes[0].SetAttributeValue(XNamespace.Xml + "space", "preserve");
                for (var rest = 1; rest < nodes.Length; rest++) nodes[rest].Value = "";
            }
            using (var output = new MemoryStream())
            {
                using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
                {
                    using (var input = new ZipArchive(new MemoryStream(package, false), ZipArchiveMode.Read))
                    {
                        foreach (var entry in input.Entries)
                        {
                            if (entry.FullName == "word/document.xml") continue;
                            var target = zip.CreateEntry(entry.FullName);
                            using (var source = entry.Open())
                            using (var destination = target.Open())
                                source.CopyTo(destination);
                        }
                    }
                    var documentEntry = zip.CreateEntry("word/document.xml");
                    using (var stream = documentEntry.Open())
                        xml.Save(stream);
                }
                return output.ToArray();
            }
        }

        private static async Task<DocumentFile> OpenPdf(string path, string locale)
        {
            StorageFile file;
            try { file = await WinRt.Await<StorageFile>(StorageFile.GetFileFromPathAsync(path)).ConfigureAwait(false); }
            catch { throw new InvalidOperationException("无法读取 PDF 文件，请确认路径和访问权限。"); }
            PdfDocument document;
            try { document = await WinRt.Await<PdfDocument>(PdfDocument.LoadFromFileAsync(file)).ConfigureAwait(false); }
            catch { throw new InvalidOperationException("PDF 无法打开或已加密，系统不支持读取。"); }
            var lines = new System.Collections.Generic.List<string>();
            for (var index = 0u; index < document.PageCount; index++)
            {
                using (var page = document.GetPage(index))
                using (var memory = new InMemoryRandomAccessStream())
                {
                    var options = new PdfPageRenderOptions();
                    options.DestinationWidth = (uint)Math.Min(2600, Math.Max(900, page.Size.Width * 2));
                    await WinRt.Await(page.RenderToStreamAsync(memory, options)).ConfigureAwait(false);
                    var decoder = await WinRt.Await<BitmapDecoder>(BitmapDecoder.CreateAsync(memory)).ConfigureAwait(false);
                    using (var bitmap = await WinRt.Await<SoftwareBitmap>(decoder.GetSoftwareBitmapAsync()).ConfigureAwait(false))
                    {
                        var text = await ScreenOcr.ReadCore(bitmap, locale).ConfigureAwait(false);
                        foreach (var line in text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
                            if (line.Trim().Length != 0) lines.Add(line.Trim());
                    }
                }
            }
            if (lines.Count == 0) throw new InvalidOperationException("PDF 中没有识别到文字；扫描件过于模糊或 PDF 为纯图片且不清晰。");
            return new DocumentFile { Format = "pdf", Units = lines.ToArray(),
                Preview = string.Join(Environment.NewLine, lines), Characters = CountChars(lines.ToArray()) };
        }

        // Generates a minimal valid docx carrying the translated lines as paragraphs.
        private static byte[] BuildDocx(string[] paragraphs)
        {
            const string contentTypes = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>";
            const string rels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>";
            var body = new StringBuilder();
            foreach (var paragraph in paragraphs)
            {
                body.Append("<w:p><w:r><w:t xml:space=\"preserve\">");
                body.Append(System.Security.SecurityElement.Escape(paragraph));
                body.Append("</w:t></w:r></w:p>");
            }
            var documentXml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
                body + "</w:body></w:document>";
            using (var output = new MemoryStream())
            {
                using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
                {
                    Write(zip, "[Content_Types].xml", contentTypes);
                    Write(zip, "_rels/.rels", rels);
                    Write(zip, "word/document.xml", documentXml);
                }
                return output.ToArray();
            }
        }

        private static void Write(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name);
            using (var stream = entry.Open())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(content);
        }
    }
}
