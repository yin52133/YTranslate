using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace YTranslate
{
    internal static class ScreenCapture
    {
        [DllImport("dwmapi.dll")] private static extern int DwmFlush();

        public static Bitmap Take(Rectangle desktop)
        {
            DwmFlush(); // Present the desktop after hiding the translator before taking its one snapshot.
            var image = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (var graphics = Graphics.FromImage(image))
                    graphics.CopyFromScreen(desktop.Location, Point.Empty, desktop.Size);
                return image;
            }
            catch { image.Dispose(); throw; }
        }
    }

    internal static class ScreenOcr
    {
        // The Windows-supplied WinMDs are split by namespace. Resolve the Framework WinRT
        // adapter at runtime, where the projected IAsyncOperation identity is unified.
        private static readonly System.Reflection.MethodInfo AsTask = typeof(WindowsRuntimeSystemExtensions).GetMethods()
            .Single(method => method.Name == "AsTask" && method.IsGenericMethodDefinition &&
                method.GetGenericArguments().Length == 1 && method.GetParameters().Length == 1 &&
                method.GetParameters()[0].ParameterType.GetGenericTypeDefinition().FullName == "Windows.Foundation.IAsyncOperation`1")
            .MakeGenericMethod(typeof(OcrResult));

        public static async Task<string> Read(Bitmap image, string locale)
        {
            var engine = locale.Length == 0 ? OcrEngine.TryCreateFromUserProfileLanguages() :
                OcrEngine.TryCreateFromLanguage(new Language(locale));
            if (engine == null) throw new InvalidOperationException("未安装对应的 Windows OCR 语言包，请在系统语言设置中安装或将输入语言设为自动。");
            using (var pixels = Pixels(image))
            {
                var operation = engine.RecognizeAsync(pixels);
                var task = (Task<OcrResult>) AsTask.Invoke(null, new object[] { operation });
                var result = await task.ConfigureAwait(false);
                return string.Join(Environment.NewLine, result.Lines.Select(line => line.Text)).Trim();
            }
        }

        private static SoftwareBitmap Pixels(Bitmap image)
        {
            var maximum = (int)OcrEngine.MaxImageDimension;
            if (image.Width <= maximum && image.Height <= maximum) return CopyPixels(image);
            var scale = (double)maximum / Math.Max(image.Width, image.Height);
            using (var smaller = new Bitmap(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)), PixelFormat.Format32bppRgb))
            {
                using (var graphics = Graphics.FromImage(smaller))
                {
                    graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    graphics.DrawImage(image, 0, 0, smaller.Width, smaller.Height);
                }
                return CopyPixels(smaller);
            }
        }

        [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMemoryBufferByteAccess
        {
            void GetBuffer(out IntPtr buffer, out uint capacity);
        }

        private static unsafe SoftwareBitmap CopyPixels(Bitmap image)
        {
            var result = new SoftwareBitmap(BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Ignore);
            try
            {
                using (var buffer = result.LockBuffer(BitmapBufferAccessMode.Write))
                using (var reference = buffer.CreateReference())
                {
                    var plane = buffer.GetPlaneDescription(0);
                    IntPtr address;
                    uint capacity;
                    ((IMemoryBufferByteAccess)(object)reference).GetBuffer(out address, out capacity);
                    var width = image.Width * 4;
                    if (address == IntPtr.Zero || plane.Stride < width || plane.StartIndex < 0 ||
                        (long)plane.StartIndex + (long)(image.Height - 1) * plane.Stride + width > capacity)
                        throw new InvalidOperationException("无法读取 OCR 图像缓冲区。");
                    var source = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try
                    {
                        var destination = (byte*)address + plane.StartIndex;
                        var start = (byte*)source.Scan0;
                        if (source.Stride == width && plane.Stride == width)
                            Buffer.MemoryCopy(start, destination, capacity - plane.StartIndex, (long)width * image.Height);
                        else
                            for (var y = 0; y < image.Height; y++)
                                Buffer.MemoryCopy(start + y * source.Stride, destination + y * plane.Stride, width, width);
                    }
                    finally { image.UnlockBits(source); }
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }
    }

    internal sealed class CaptureWindow : Form
    {
        private readonly Bitmap desktop;
        private readonly Settings settings;
        private readonly string locale, source, target;
        private readonly Rectangle hint;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly SolidBrush shade = new SolidBrush(Color.FromArgb(132, 9, 22, 18));
        private readonly SolidBrush badge = new SolidBrush(Theme.Green);
        private readonly Pen border = new Pen(Color.FromArgb(103, 206, 163), 2);
        private readonly ToolTip tips = new ToolTip();
        private Point origin;
        private Rectangle selection;
        private bool dragging, submitted;

        public CaptureWindow(Rectangle bounds, Bitmap image, Settings config, string ocrLocale, string sourceLanguage, string targetLanguage)
        {
            desktop = image;
            settings = config;
            locale = ocrLocale;
            source = sourceLanguage;
            target = targetLanguage;
            Text = "YTranslate · 截图翻译";
            Font = Theme.Body;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Bounds = bounds;
            var monitor = Screen.FromPoint(Cursor.Position).Bounds;
            hint = new Rectangle(monitor.X - bounds.X + (monitor.Width - 310) / 2, monitor.Y - bounds.Y + 28, 310, 36);
            ShowInTaskbar = false;
            TopMost = true;
            Cursor = Cursors.Cross;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FormClosed += delegate { lifetime.Cancel(); };
            Disposed += delegate { lifetime.Dispose(); shade.Dispose(); badge.Dispose(); border.Dispose(); tips.Dispose(); };
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var clip = Rectangle.Intersect(e.ClipRectangle, new Rectangle(Point.Empty, desktop.Size));
            if (clip.IsEmpty) return;
            e.Graphics.DrawImage(desktop, clip, clip, GraphicsUnit.Pixel);
            e.Graphics.FillRectangle(shade, clip);
            var exposed = Rectangle.Intersect(clip, selection);
            if (!exposed.IsEmpty) e.Graphics.DrawImage(desktop, exposed, exposed, GraphicsUnit.Pixel);
            if (!selection.IsEmpty) e.Graphics.DrawRectangle(border, selection);
            if (!submitted && clip.IntersectsWith(hint))
            {
                e.Graphics.FillRectangle(badge, hint);
                TextRenderer.DrawText(e.Graphics, "拖动框选翻译区域  ·  Esc 取消", Font, hint, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right) { Close(); return; }
            if (e.Button != MouseButtons.Left || submitted) return;
            dragging = true;
            origin = e.Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) UpdateSelection(e.Location);
        }

        protected override async void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging || e.Button != MouseButtons.Left) return;
            UpdateSelection(e.Location);
            dragging = false;
            Capture = false;
            if (selection.Width < 8 || selection.Height < 8)
            {
                Invalidate(Rectangle.Inflate(selection, 2, 2));
                selection = Rectangle.Empty;
                return;
            }
            submitted = true;
            Cursor = Cursors.Default;
            Invalidate(hint);
            await ShowResult();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void UpdateSelection(Point point)
        {
            var next = Rectangle.Intersect(ClientRectangle, Rectangle.FromLTRB(Math.Min(origin.X, point.X),
                Math.Min(origin.Y, point.Y), Math.Max(origin.X, point.X), Math.Max(origin.Y, point.Y)));
            if (selection == next) return;
            // Only the symmetric difference changes; the interior stays untouched during a drag.
            var previous = selection;
            selection = next;
            var overlap = Rectangle.Intersect(previous, next);
            InvalidateDifference(previous, overlap);
            InvalidateDifference(next, overlap);
            InvalidateEdge(previous);
            InvalidateEdge(next);
        }

        private void InvalidateEdge(Rectangle rect)
        {
            if (rect.IsEmpty) return;
            const int padding = 2;
            Invalidate(new Rectangle(rect.Left - padding, rect.Top - padding, rect.Width + 2 * padding, 2 * padding));
            Invalidate(new Rectangle(rect.Left - padding, rect.Bottom - padding, rect.Width + 2 * padding, 2 * padding));
            Invalidate(new Rectangle(rect.Left - padding, rect.Top, 2 * padding, rect.Height));
            Invalidate(new Rectangle(rect.Right - padding, rect.Top, 2 * padding, rect.Height));
        }

        private void InvalidateDifference(Rectangle rect, Rectangle overlap)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            if (overlap.Width <= 0 || overlap.Height <= 0) { Invalidate(rect); return; }
            Invalidate(Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, overlap.Top));
            Invalidate(Rectangle.FromLTRB(rect.Left, overlap.Bottom, rect.Right, rect.Bottom));
            Invalidate(Rectangle.FromLTRB(rect.Left, overlap.Top, overlap.Left, overlap.Bottom));
            Invalidate(Rectangle.FromLTRB(overlap.Right, overlap.Top, rect.Right, overlap.Bottom));
        }

        private async Task ShowResult()
        {
            var frame = new TableLayoutPanel { ColumnCount = 3, RowCount = 2, Padding = new Padding(10, 6, 7, 9),
                BackColor = Color.White, Bounds = ResultBounds() };
            frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            frame.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            frame.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var title = Theme.Label("截图译文", Theme.Ink);
            title.Font = Theme.Heading;
            title.Anchor = AnchorStyles.Left;
            var result = Theme.Editor("截图翻译结果", true);
            result.Text = "正在识别选区…";
            var copy = new IconButton("复制截图译文", IconKind.Copy) { Enabled = false };
            var close = new IconButton("关闭截图翻译", IconKind.Close);
            tips.SetToolTip(copy, "复制译文");
            tips.SetToolTip(close, "关闭（Esc）");
            copy.Click += delegate { title.Text = Theme.Copy(result.Text) ? "已复制" : "剪贴板暂不可用"; };
            close.Click += delegate { Close(); };
            frame.Controls.Add(title, 0, 0);
            frame.Controls.Add(copy, 1, 0);
            frame.Controls.Add(close, 2, 0);
            var body = new EditorBorder(result);
            frame.Controls.Add(body, 0, 1);
            frame.SetColumnSpan(body, 3);
            Controls.Add(frame);

            var token = lifetime.Token;
            try
            {
                string text;
                using (var region = desktop.Clone(selection, PixelFormat.Format32bppRgb))
                    text = await Task.Run(() => ScreenOcr.Read(region, locale), token);
                if (token.IsCancellationRequested) return;
                if (text.Length == 0) { result.Text = "未识别到文字，请缩小范围或选择清晰文字。"; return; }
                result.Text = "正在翻译…";
                var translated = await Translation.Run(settings, text, source, target, token);
                if (token.IsCancellationRequested) return;
                result.Text = translated;
                copy.Enabled = true;
            }
            catch (Exception error) { if (!token.IsCancellationRequested) result.Text = Translation.ErrorMessage(error); }
        }

        private Rectangle ResultBounds()
        {
            var work = Screen.FromPoint(PointToScreen(new Point(selection.Left + selection.Width / 2,
                selection.Top + selection.Height / 2))).WorkingArea;
            work.Location = PointToClient(work.Location);
            const int gap = 10;
            var width = Math.Min(work.Width - gap * 2, Math.Max(380, Math.Min(630, selection.Width)));
            var height = Math.Min(work.Height - gap * 2, 184);
            var below = selection.Bottom + gap;
            var above = selection.Top - gap - height;
            var top = below + height <= work.Bottom - gap ? below : above >= work.Top + gap ? above : work.Bottom - height - gap;
            return new Rectangle(Math.Max(work.Left + gap, Math.Min(selection.Left, work.Right - width - gap)), top, width, height);
        }
    }
}
