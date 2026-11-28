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

    internal static class WinRt
    {
        private static readonly System.Reflection.MethodInfo AsyncOperationTask = typeof(WindowsRuntimeSystemExtensions).GetMethods()
            .Single(method => method.Name == "AsTask" && method.IsGenericMethodDefinition &&
                method.GetGenericArguments().Length == 1 && method.GetParameters().Length == 1 &&
                method.GetParameters()[0].ParameterType.GetGenericTypeDefinition().FullName == "Windows.Foundation.IAsyncOperation`1");
        private static readonly System.Reflection.MethodInfo AsyncActionTask = typeof(WindowsRuntimeSystemExtensions).GetMethods()
            .Single(method => method.Name == "AsTask" && !method.IsGenericMethodDefinition && method.GetParameters().Length == 1 &&
                method.GetParameters()[0].ParameterType.FullName == "Windows.Foundation.IAsyncAction");

        public static Task<T> Await<T>(object operation)
        {
            return (Task<T>)AsyncOperationTask.MakeGenericMethod(typeof(T)).Invoke(null, new object[] { operation });
        }

        public static Task Await(object action)
        {
            return (Task)AsyncActionTask.Invoke(null, new object[] { action });
        }
    }

    internal static class ScreenOcr
    {
        public static async Task<string> Read(Bitmap image, string locale)
        {
            using (var pixels = Pixels(image))
                return await ReadCore(pixels, locale).ConfigureAwait(false);
        }

        public static async Task<string> ReadCore(SoftwareBitmap pixels, string locale)
        {
            var engine = locale.Length == 0 ? OcrEngine.TryCreateFromUserProfileLanguages() :
                OcrEngine.TryCreateFromLanguage(new Language(locale));
            if (engine == null) throw new InvalidOperationException("未安装对应的 Windows OCR 语言包，请在系统语言设置中安装或将输入语言设为自动。");
            var result = await WinRt.Await<OcrResult>(engine.RecognizeAsync(pixels)).ConfigureAwait(false);
            return string.Join(Environment.NewLine, result.Lines.Select(line => line.Text)).Trim();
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
        private readonly SolidBrush veilBrush = new SolidBrush(Color.FromArgb(208, 23, 55, 46));
        private readonly SolidBrush badge = new SolidBrush(Theme.Green);
        private readonly Pen border = new Pen(Color.FromArgb(103, 206, 163), 2);
        private readonly ToolTip tips = new ToolTip();
        private string veilText;
        private Rectangle veil = Rectangle.Empty;
        private Rectangle copyHit, closeHit;
        private int hoveredChip; // 0 none, 1 copy, 2 close
        private bool copyFlash, translationReady;
        private Point origin;
        private Rectangle selection;
        private bool dragging, submitted;
        private Font veilFont;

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
            if (!selection.IsEmpty && !submitted) e.Graphics.DrawRectangle(border, selection);
            if (!submitted && clip.IntersectsWith(hint))
            {
                e.Graphics.FillRectangle(badge, hint);
                TextRenderer.DrawText(e.Graphics, "拖动框选翻译区域  ·  Esc 取消", Font, hint, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            PaintVeil(e.Graphics, clip);

        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right) { Close(); return; }
            if (e.Button != MouseButtons.Left || submitted)
            {
                if (!submitted || e.Button != MouseButtons.Left) return;
                if (copyHit.Contains(e.Location) && translationReady)
                {
                    copyFlash = Theme.Copy(veilText ?? "");
                    Invalidate(copyHit);
                    Invalidate(TextArea());
                    using (var timer = new System.Windows.Forms.Timer { Interval = 1500 })
                    {
                        timer.Tick += delegate { copyFlash = false; timer.Stop(); timer.Dispose(); Invalidate(TextArea()); };
                        timer.Start();
                    }
                    return;
                }
                if (closeHit.Contains(e.Location) || !veil.Contains(e.Location)) { Close(); return; }
                return;
            }
            dragging = true;
            origin = e.Location;
            Capture = true;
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

        private Rectangle TextArea()
        {
            if (veil.IsEmpty) return Rectangle.Empty;
            return new Rectangle(veil.Left + 16, veil.Top + 42, veil.Width - 116, veil.Height - 56);
        }

        private void LayoutVeil()
        {
            var text = veilText ?? "";
            var width = Math.Max(selection.Width, 260);
            var area = TextRenderer.MeasureText(text.Length == 0 ? "…" : text, VeilFont(),
                new Size(Math.Max(80, width - 116), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            var desired = Math.Max(selection.Height, area.Height + 56);
            var work = Screen.FromPoint(PointToScreen(new Point(selection.Left + selection.Width / 2,
                selection.Top + selection.Height / 2))).WorkingArea;
            work.Location = PointToClient(work.Location);
            desired = Math.Min(desired, Math.Max(120, work.Height - 20));
            var top = selection.Top + desired <= work.Bottom - 4 ? selection.Top :
                Math.Max(work.Top + 4, selection.Bottom - desired);
            var left = Math.Max(work.Left + 4, Math.Min(selection.Left, work.Right - width - 4));
            var next = new Rectangle(left, top, width, desired);
            var repaint = Rectangle.Union(veil.IsEmpty ? Rectangle.Empty : Rectangle.Inflate(veil, 1, 1),
                Rectangle.Inflate(next, 1, 1));
            veil = next;
            copyHit = new Rectangle(veil.Right - 66, veil.Top + 8, 26, 26);
            closeHit = new Rectangle(veil.Right - 34, veil.Top + 8, 26, 26);
            Invalidate(repaint);
        }

        private Font VeilFont()
        {
            if (veilFont == null) veilFont = new Font("Microsoft YaHei UI", 10.5f);
            return veilFont;
        }

        private void PaintVeil(Graphics graphics, Rectangle clip)
        {
            if (!submitted || veil.IsEmpty || !clip.IntersectsWith(veil)) return;
            var painted = Rectangle.Intersect(clip, veil);
            using (var path = Theme.RoundedRect(veil, 8))
            {
                graphics.FillPath(veilBrush, path);
                using (var pen = new Pen(Color.FromArgb(120, 103, 206, 163), 1.2f))
                    graphics.DrawPath(pen, path);
            }
            PaintChip(graphics, copyHit, hoveredChip == 1, translationReady ? copyFlash ? Color.FromArgb(120, 220, 190) : Color.White : Color.FromArgb(130, 255, 255, 255), 1);
            PaintChip(graphics, closeHit, hoveredChip == 2, Color.White, 2);
            var area = TextArea();
            if (!area.IntersectsWith(clip)) return;
            var text = veilText ?? "";
            TextRenderer.DrawText(graphics, copyFlash ? "已复制 ✓  " + text : text, VeilFont(), area,
                Color.White, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        private void PaintChip(Graphics graphics, Rectangle chip, bool hover, Color ink, int kind)
        {
            if (!veil.IntersectsWith(chip)) return;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(Color.FromArgb(hover ? 66 : 34, 255, 255, 255)))
                graphics.FillEllipse(fill, chip);
            var cx = chip.Left + chip.Width / 2f;
            var cy = chip.Top + chip.Height / 2f;
            graphics.TranslateTransform(cx, cy);
            using (var pen = new Pen(ink, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (kind == 1)
                {
                    graphics.DrawRectangle(pen, -3.5f, -2.5f, 8, 9.5f);
                    graphics.DrawLines(pen, new[] { new PointF(1.5f, -4.5f), new PointF(1.5f, -6.5f), new PointF(-5.5f, -6.5f), new PointF(-5.5f, 4.5f), new PointF(-4f, 4.5f) });
                }
                else
                {
                    graphics.DrawLine(pen, -4, -4, 4, 4);
                    graphics.DrawLine(pen, -4, 4, 4, -4);
                }
            }
            graphics.ResetTransform();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) { UpdateSelection(e.Location); return; }
            if (!submitted) return;
            var hover = copyHit.Contains(e.Location) ? 1 : closeHit.Contains(e.Location) ? 2 : 0;
            if (hover == hoveredChip) return;
            var previous = hoveredChip;
            hoveredChip = hover;
            if (previous == 1 || hover == 1) Invalidate(copyHit);
            if (previous == 2 || hover == 2) Invalidate(closeHit);
        }

        private async Task ShowResult()
        {
            veilText = "正在识别选区…";
            LayoutVeil();
            var token = lifetime.Token;
            try
            {
                string text;
                using (var region = desktop.Clone(selection, PixelFormat.Format32bppRgb))
                    text = await Task.Run(() => ScreenOcr.Read(region, locale), token);
                if (token.IsCancellationRequested) return;
                if (text.Length == 0) { veilText = "未识别到文字，请缩小范围或选择清晰文字。"; LayoutVeil(); return; }
                veilText = "";
                long lastPaint = System.Diagnostics.Stopwatch.GetTimestamp();
                var frequency = System.Diagnostics.Stopwatch.Frequency;
                await Translation.Run(settings, text, source, target, partial =>
                {
                    if (token.IsCancellationRequested) return;
                    veilText = partial;
                    var now = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (now - lastPaint < frequency / 20) return;
                    lastPaint = now;
                    BeginInvoke((Action)LayoutVeil);
                }, token);
                if (token.IsCancellationRequested) return;
                translationReady = true;
                LayoutVeil();
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested)
                    BeginInvoke((Action)delegate { veilText = Translation.ErrorMessage(error); LayoutVeil(); });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                veilBrush.Dispose();
                if (veilFont != null) veilFont.Dispose();
            }
            base.Dispose(disposing);
        }

    }
}
