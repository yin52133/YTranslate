using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace YTranslate
{
    internal static class Program
    {
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);

        [STAThread]
        private static void Main(string[] args)
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // Per-monitor V2; screen and selection use physical pixels.
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow(args.Length == 1 && args[0] == "--minimized"));
        }
    }

    internal sealed class MainWindow : Form
    {
        private static readonly string[] Names = { "自动", "简体中文", "繁體中文", "English", "日本語", "한국어", "Français", "Deutsch", "Español", "Русский", "Português", "Italiano", "العربية" };
        private static readonly string[] Languages = { "", "Simplified Chinese", "Traditional Chinese", "English", "Japanese", "Korean", "French", "German", "Spanish", "Russian", "Portuguese", "Italian", "Arabic" };
        private static readonly string[] Locales = { "", "zh-Hans", "zh-Hant", "en", "ja", "ko", "fr", "de", "es", "ru", "pt", "it", "ar" };
        private readonly RichTextBox input = Theme.Editor("输入原文", false);
        private readonly RichTextBox output = Theme.Editor("翻译结果", true);
        private readonly ComboBox source = Theme.Picker("输入语言", Names, 0);
        private readonly ComboBox target = Theme.Picker("输出语言", Names, 0);
        private readonly Label status = Theme.Label("", Theme.Muted);
        private readonly Button run = Theme.Button("翻译", true);
        private readonly Button copy = Theme.Button("复制", false);
        private readonly Button capture = Theme.Button("截图翻译", false);
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly NotifyIcon tray;
        private Settings settings;
        private int hotkeyId = 1;
        private bool selecting;
        private bool configuring;

        public MainWindow(bool minimized)
        {
            SuspendLayout();
            Text = "YTranslate";
            var appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Icon = appIcon;
            Font = Theme.Body;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(860, 510);
            MinimumSize = new Size(650, 390);
            BackColor = Theme.Canvas;
            if (minimized) WindowState = FormWindowState.Minimized;
            try { settings = Settings.Load(); }
            catch (Exception) { settings = new Settings(); status.Text = "设置无法读取，请重新填写。"; }

            const int inset = 24;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
                Margin = Padding.Empty };
            root.SuspendLayout();
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 59));
            Controls.Add(root);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Margin = Padding.Empty, Padding = new Padding(inset, 0, inset, 0), BackColor = Theme.Green };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var name = Theme.Label("YTranslate", Color.White);
            name.Font = Theme.Title;
            name.Anchor = AnchorStyles.Left;
            name.Margin = Padding.Empty;
            var git = new IconButton("Git 仓库", IconKind.Git);
            var gear = new IconButton("设置", IconKind.Settings);
            gear.ForeColor = git.ForeColor = Color.White;
            gear.BackColor = git.BackColor = Theme.Green;
            gear.FlatAppearance.MouseOverBackColor = git.FlatAppearance.MouseOverBackColor = Theme.GreenHover;
            gear.Anchor = git.Anchor = AnchorStyles.Right;
            gear.Margin = new Padding(0, 0, 7, 0);
            git.Margin = Padding.Empty;
            header.Controls.Add(name, 0, 0);
            header.Controls.Add(gear, 1, 0);
            header.Controls.Add(git, 2, 0);
            root.Controls.Add(header, 0, 0);

            var editors = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = new Padding(inset, 16, inset, 0) };
            editors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            editors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            output.BackColor = Theme.Result;
            editors.Controls.Add(EditorPanel("原文", input, source, new Padding(0, 0, 9, 0)), 0, 0);
            editors.Controls.Add(EditorPanel("译文", output, target, new Padding(9, 0, 0, 0)), 1, 0);
            root.Controls.Add(editors, 0, 1);

            status.Dock = DockStyle.Fill;
            status.AutoSize = false;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Margin = new Padding(inset, 2, inset, 0);
            root.Controls.Add(status, 0, 2);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Margin = Padding.Empty, Padding = new Padding(inset, 11, inset, 0), BackColor = Color.White };
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (var pen = new Pen(Theme.Line))
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var buttons = Theme.Actions();
            buttons.Controls.Add(run);
            buttons.Controls.Add(copy);
            copy.Enabled = false;
            capture.Width = 112;
            capture.BackColor = Theme.Pale;
            capture.Margin = Padding.Empty;
            footer.Controls.Add(buttons, 0, 0);
            footer.Controls.Add(capture, 2, 0);
            root.Controls.Add(footer, 0, 3);

            gear.Click += delegate { OpenSettings(); };
            git.Click += delegate { OpenRepository(); };
            run.Click += async delegate { await Translate(); };
            copy.Click += delegate { status.Text = Theme.Copy(output.Text) ? "已复制译文" : "剪贴板暂不可用"; };
            capture.Click += async delegate { await Screenshot(); };
            var tips = new ToolTip();
            tips.SetToolTip(gear, "设置");
            tips.SetToolTip(git, "打开 Git 仓库");
            tips.SetToolTip(copy, "复制译文");
            tips.SetToolTip(capture, "拖动框选；截图在本机识字，仅将选区文字发送给模型");
            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("截图翻译", null, async delegate { await Screenshot(); });
            trayMenu.Items.Add("退出程序", null, delegate { Application.Exit(); });
            tray = new NotifyIcon { Icon = appIcon ?? SystemIcons.Application, Text = "YTranslate",
                ContextMenuStrip = trayMenu, Visible = true };
            tray.MouseDoubleClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || selecting || configuring) return;
                Show();
                WindowState = FormWindowState.Normal;
                Activate();
            };
            Disposed += delegate
            {
                tray.Dispose();
                trayMenu.Dispose();
                tips.Dispose();
                if (appIcon != null) appIcon.Dispose();
                lifetime.Dispose();
            };
            ActiveControl = input;
            root.ResumeLayout(false);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ResumeLayout(true);
        }

        private static Control EditorPanel(string title, RichTextBox editor, ComboBox language, Padding margin)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = Padding.Empty, Padding = new Padding(14, 0, 12, 0),
                BackColor = editor.ReadOnly ? Theme.Pale : Theme.Canvas };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var label = Theme.Label(title, Theme.Ink);
            label.Font = Theme.Heading;
            label.Anchor = AnchorStyles.Left;
            label.Margin = Padding.Empty;
            language.Anchor = AnchorStyles.Right;
            language.Margin = Padding.Empty;
            language.Width = 124;
            header.Controls.Add(label, 0, 0);
            header.Controls.Add(language, 1, 0);
            panel.Controls.Add(header, 0, 0);
            panel.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Line, Margin = Padding.Empty }, 0, 1);
            var writingArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(14, 12, 14, 12),
                BackColor = editor.BackColor };
            writingArea.Controls.Add(editor);
            panel.Controls.Add(writingArea, 0, 2);
            return new EditorBorder(panel) { Padding = new Padding(1), Margin = margin, BackColor = editor.BackColor };
        }

        private async Task Translate()
        {
            if (!run.Enabled) return;
            var text = input.Text.Trim();
            if (text.Length == 0) { status.Text = "请输入要翻译的内容。"; input.Focus(); return; }
            if (!HasKey()) return;
            run.Enabled = copy.Enabled = false;
            output.Clear();
            status.Text = "正在翻译…";
            try
            {
                var result = await Translation.Run(settings, text, Languages[source.SelectedIndex], Languages[target.SelectedIndex], lifetime.Token);
                if (IsDisposed) return;
                output.Text = result;
                status.Text = "翻译完成";
            }
            catch (Exception error) { if (!IsDisposed) status.Text = Translation.ErrorMessage(error); }
            finally { if (!IsDisposed) { run.Enabled = true; copy.Enabled = output.TextLength != 0; } }
        }

        private bool HasKey()
        {
            if (!string.IsNullOrWhiteSpace(settings.ApiKey)) return true;
            status.Text = "未设置 API Key；请点击右上角齿轮。";
            if (!Visible || WindowState == FormWindowState.Minimized)
                tray.ShowBalloonTip(3000, "YTranslate", status.Text, ToolTipIcon.Warning);
            return false;
        }

        private async Task Screenshot()
        {
            if (selecting || configuring || !HasKey()) return;
            selecting = true;
            var restoreMainWindow = Visible;
            if (restoreMainWindow) Hide();
            try
            {
                var desktop = SystemInformation.VirtualScreen;
                using (var bitmap = await Task.Run(() => ScreenCapture.Take(desktop)))
                using (var overlay = new CaptureWindow(desktop, bitmap, settings, Locales[source.SelectedIndex],
                    Languages[source.SelectedIndex], Languages[target.SelectedIndex]))
                {
                    overlay.ShowDialog();
                }
            }
            catch (Exception) { if (!IsDisposed) status.Text = "无法获取屏幕截图。"; }
            finally
            {
                selecting = false;
                if (restoreMainWindow && !IsDisposed) Show();
            }
        }

        private void OpenSettings()
        {
            if (configuring) return;
            configuring = true;
            try
            {
                using (var dialog = new SettingsDialog(settings, Startup.Read() != null, ApplySettings))
                    dialog.ShowDialog(this);
            }
            catch (Exception) { status.Text = "无法读取 Windows 启动设置。"; }
            finally { configuring = false; }
        }

        private void ApplySettings(Settings next, bool atLogin)
        {
            var changed = next.Hotkey != settings.Hotkey;
            var nextId = hotkeyId == 1 ? 2 : 1;
            if (changed && !Hotkey.Register(Handle, nextId, (Keys)next.Hotkey))
                throw new ArgumentException("快捷键已被占用，请换一组按键。");
            try
            {
                Startup.Save(atLogin, next.Save);
            }
            catch
            {
                if (changed && next.Hotkey != 0) Hotkey.Unregister(Handle, nextId);
                throw;
            }
            if (changed)
            {
                Hotkey.Unregister(Handle, hotkeyId);
                hotkeyId = nextId;
            }
            settings = next;
            status.Text = "已保存设置";
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!Hotkey.Register(Handle, hotkeyId, (Keys)settings.Hotkey))
                status.Text = "截图快捷键被占用，可在设置中更换。";
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (IsHandleCreated) Hotkey.Unregister(Handle, hotkeyId);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0312 && message.WParam.ToInt32() == hotkeyId)
            {
                BeginInvoke((Action)(async () => await Screenshot()));
                return;
            }
            base.WndProc(ref message);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!e.Cancel && e.CloseReason == CloseReason.UserClosing && settings.MinimizeOnClose)
            {
                e.Cancel = true;
                Hide();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            lifetime.Cancel();
            base.OnFormClosed(e);
        }

        private void OpenRepository()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo("https://github.com/yin52133/YTranslate") { UseShellExecute = true })) { }
            }
            catch (Win32Exception) { status.Text = "无法打开 Git 仓库。"; }
        }
    }

    internal static class Startup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "YTranslate";

        public static string Read()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key == null ? null : key.GetValue(Name) as string;
        }

        public static void Save(bool enabled, Action saveSettings)
        {
            var previous = Read();
            var next = enabled ? "\"" + Application.ExecutablePath + "\" --minimized" : null;
            if (previous == next) { saveSettings(); return; }
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                Set(key, next);
                try { saveSettings(); }
                catch { Set(key, previous); throw; }
            }
        }

        private static void Set(RegistryKey key, string command)
        {
            if (command == null) key.DeleteValue(Name, false);
            else key.SetValue(Name, command, RegistryValueKind.String);
        }
    }

    internal static class Hotkey
    {
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);

        public static bool Register(IntPtr window, int id, Keys key)
        {
            if (key == Keys.None) return true;
            uint modifiers = 0x4000; // MOD_NOREPEAT
            if ((key & Keys.Alt) != 0) modifiers |= 1;
            if ((key & Keys.Control) != 0) modifiers |= 2;
            if ((key & Keys.Shift) != 0) modifiers |= 4;
            return RegisterHotKey(window, id, modifiers, (uint)(key & Keys.KeyCode));
        }

        public static void Unregister(IntPtr window, int id) { UnregisterHotKey(window, id); }
    }

    internal static class Theme
    {
        public static readonly Color Green = Color.FromArgb(35, 75, 64);
        public static readonly Color GreenHover = Color.FromArgb(46, 92, 78);
        public static readonly Color Canvas = Color.FromArgb(245, 247, 246);
        public static readonly Color Result = Color.FromArgb(247, 251, 248);
        public static readonly Color Pale = Color.FromArgb(239, 244, 241);
        public static readonly Color Line = Color.FromArgb(193, 208, 200);
        public static readonly Color EditorLine = Color.FromArgb(120, 142, 130);
        public static readonly Color Ink = Color.FromArgb(26, 36, 32);
        public static readonly Color Muted = Color.FromArgb(90, 105, 99);
        public static readonly Font Body = new Font("Microsoft YaHei UI", 9);
        public static readonly Font Heading = new Font("Microsoft YaHei UI", 10, FontStyle.Bold);
        public static readonly Font EditorText = new Font("Microsoft YaHei UI", 11);
        public static readonly Font Title = new Font("Segoe UI Semibold", 16);

        public static Button Button(string text, bool primary)
        {
            var button = new Button { Text = text, Size = new Size(84, 36), Margin = new Padding(0, 0, 8, 0),
                BackColor = primary ? Green : Color.White, ForeColor = primary ? Color.White : Ink,
                UseVisualStyleBackColor = false, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            button.FlatAppearance.BorderColor = primary ? Green : Line;
            button.FlatAppearance.MouseOverBackColor = primary ? GreenHover : Pale;
            return button;
        }

        public static FlowLayoutPanel Actions()
        {
            return new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty };
        }

        public static Label Label(string text, Color color)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = color, UseMnemonic = false };
        }

        public static RichTextBox Editor(string name, bool readOnly)
        {
            return new PlainEditor { AccessibleName = name, ReadOnly = readOnly, DetectUrls = false,
                Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.White, ForeColor = Ink, Font = EditorText,
                BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical, MaxLength = 30000 };
        }

        public static ComboBox Picker(string name, string[] choices, int selected)
        {
            var box = new ComboBox { AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList, ForeColor = Ink,
                BackColor = Color.White, IntegralHeight = false, MaxDropDownItems = 12 };
            box.Items.AddRange(choices);
            box.SelectedIndex = selected;
            return box;
        }

        public static bool Copy(string text)
        {
            try { Clipboard.SetText(text); return true; }
            catch (ExternalException) { return false; }
        }
    }

    internal sealed class EditorBorder : Panel
    {
        public EditorBorder(Control editor)
        {
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            Padding = new Padding(12);
            SetStyle(ControlStyles.ResizeRedraw, true);
            BackColor = editor.BackColor;
            Controls.Add(editor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Theme.EditorLine, ButtonBorderStyle.Solid);
        }
    }

    internal sealed class PlainEditor : RichTextBox
    {
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0302 && !ReadOnly) // WM_PASTE
            {
                var format = DataFormats.GetFormat(DataFormats.UnicodeText);
                if (CanPaste(format)) Paste(format);
                return;
            }
            base.WndProc(ref message);
        }
    }

    internal enum IconKind { Settings, Git, Copy, Close }

    internal sealed class IconButton : Button
    {
        private readonly IconKind kind;
        private bool hovered;

        public IconButton(string name, IconKind icon)
        {
            kind = icon;
            AccessibleName = name;
            Size = new Size(38, 36);
            Margin = new Padding(0, 0, 5, 0);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            FlatAppearance.MouseOverBackColor = Theme.Pale;
            ForeColor = Theme.Green;
            BackColor = Color.White;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(hovered ? FlatAppearance.MouseOverBackColor : BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, ForeColor, BackColor);
            var scale = Math.Min(Width, Height) / 36f;
            e.Graphics.TranslateTransform(Width / 2f, Height / 2f);
            e.Graphics.ScaleTransform(scale, scale);
            using (var pen = new Pen(Enabled ? ForeColor : SystemColors.GrayText, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (kind)
                {
                    case IconKind.Settings:
                        var gear = new PointF[32];
                        for (var i = 0; i < gear.Length; i++)
                        {
                            var angle = (i + .5) * Math.PI / 16;
                            var radius = i % 4 == 1 || i % 4 == 2 ? 9 : 7;
                            gear[i] = new PointF((float)Math.Cos(angle) * radius, (float)Math.Sin(angle) * radius);
                        }
                        e.Graphics.DrawPolygon(pen, gear);
                        e.Graphics.DrawEllipse(pen, -3, -3, 6, 6);
                        break;
                    case IconKind.Git:
                        e.Graphics.DrawPolygon(pen, new[] { new Point(0, -10), new Point(10, 0), new Point(0, 10), new Point(-10, 0) });
                        e.Graphics.DrawLines(pen, new[] { new Point(-5, -5), new Point(4, 3), new Point(0, 0), new Point(0, 5) });
                        using (var fill = new SolidBrush(pen.Color))
                        {
                            e.Graphics.FillEllipse(fill, -2, -2, 4, 4);
                            e.Graphics.FillEllipse(fill, 2, 1, 4, 4);
                            e.Graphics.FillEllipse(fill, -2, 3, 4, 4);
                        }
                        break;
                    case IconKind.Copy:
                        e.Graphics.DrawRectangle(pen, -3, -3, 10, 12);
                        e.Graphics.DrawLines(pen, new[] { new Point(3, -6), new Point(3, -8), new Point(-8, -8), new Point(-8, 4), new Point(-6, 4) });
                        break;
                    case IconKind.Close:
                        e.Graphics.DrawLine(pen, -6, -6, 6, 6);
                        e.Graphics.DrawLine(pen, -6, 6, 6, -6);
                        break;
                }
            }
        }
    }
}
