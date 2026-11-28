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
    internal static class Documents
    {
        private static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);

        // Extracts translatable plain text. txt is read directly, docx paragraphs come
        // from the document XML, and pdf pages are rendered by Windows and read with the
        // system OCR because the runtime ships no PDF text layer.
        public static async Task<string> Extract(string path, string locale)
        {
            var extension = Path.GetExtension(path ?? "").ToLowerInvariant();
            if (extension == ".txt") return ReadTextFile(path);
            if (extension == ".docx") return ReadDocx(path);
            if (extension == ".pdf") return await ReadPdf(path, locale).ConfigureAwait(false);
            throw new InvalidOperationException("只支持 txt、docx 和 pdf 文件。");
        }

        private static string ReadTextFile(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) return "";
            try { return Utf8Strict.GetString(bytes).Trim(); }
            catch (DecoderFallbackException)
            {
                try { return Encoding.GetEncoding("GB18030").GetString(bytes).Trim(); }
                catch { return Encoding.Default.GetString(bytes).Trim(); }
            }
        }

        private static string ReadDocx(string path)
        {
            using (var zip = ZipFile.OpenRead(path))
            {
                var entry = zip.GetEntry("word/document.xml");
                if (entry == null) throw new InvalidOperationException("docx 文档结构无效。");
                using (var stream = entry.Open())
                {
                    var xml = XDocument.Load(stream);
                    var word = XNamespace.Get("http://schemas.openxmlformats.org/wordprocessingml/2006/main");
                    var paragraphs = xml.Descendants(word + "p").Select(paragraph =>
                        string.Concat(paragraph.Descendants(word + "t").Select(node => node.Value)));
                    return string.Join(Environment.NewLine, paragraphs).Trim();
                }
            }
        }

        private static async Task<string> ReadPdf(string path, string locale)
        {
            StorageFile file;
            try { file = await WinRt.Await<StorageFile>(StorageFile.GetFileFromPathAsync(path)).ConfigureAwait(false); }
            catch { throw new InvalidOperationException("无法读取 PDF 文件，请确认路径和访问权限。"); }
            PdfDocument document;
            try { document = await WinRt.Await<PdfDocument>(PdfDocument.LoadFromFileAsync(file)).ConfigureAwait(false); }
            catch { throw new InvalidOperationException("PDF 无法打开或已加密，系统不支持读取。"); }
            var collected = new StringBuilder();
            for (var index = 0u; index < document.PageCount; index++)
            {
                using (var page = document.GetPage(index))
                using (var memory = new InMemoryRandomAccessStream())
                {
                    var options = new PdfPageRenderOptions();
                    var width = page.Size.Width;
                    options.DestinationWidth = (uint)Math.Min(2600, Math.Max(900, width * 2));
                    await WinRt.Await(page.RenderToStreamAsync(memory, options)).ConfigureAwait(false);
                    var decoder = await WinRt.Await<BitmapDecoder>(BitmapDecoder.CreateAsync(memory)).ConfigureAwait(false);
                    using (var bitmap = await WinRt.Await<SoftwareBitmap>(decoder.GetSoftwareBitmapAsync()).ConfigureAwait(false))
                    {
                        var text = await ScreenOcr.ReadCore(bitmap, locale).ConfigureAwait(false);
                        if (text.Length != 0)
                        {
                            if (collected.Length != 0) collected.Append(Environment.NewLine).Append(Environment.NewLine);
                            collected.Append(text);
                        }
                    }
                }
            }
            var result = collected.ToString().Trim();
            if (result.Length == 0) throw new InvalidOperationException("PDF 中没有识别到文字；扫描件过于模糊或 PDF 为纯图片且不清晰。");
            return result;
        }
    }
}
