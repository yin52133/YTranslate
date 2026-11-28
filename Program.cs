using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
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
        private readonly IconButton swap = new IconButton("交换语言", IconKind.Swap);
        private readonly Label status = Theme.Label("", Theme.Muted);
        private readonly Button run = Theme.Button("翻译", true);
        private readonly Button copy = Theme.Button("复制", false);
        private readonly Button capture = Theme.Button("截图翻译", false);
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly NotifyIcon tray;
        private readonly RichTextBox docInput = Theme.Editor("文档原文", true);
        private readonly RichTextBox docOutput = Theme.Editor("文档译文", true);
        private readonly Button docOpen = Theme.Button("选择文档", false);
        private readonly Button docRun = Theme.Button("翻译文档", true);
        private readonly Button docSave = Theme.Button("保存译文", false);
        private readonly Label docLabel = Theme.Label("", Theme.Muted);
        private BrowserTab textTab, docTab;
        private TableLayoutPanel textPage, docPage;
        private DocumentFile document;
        private string[] documentTranslation;
        private string documentPath = "";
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
            catch (Exception) { settings = new Settings(); status.ForeColor = Theme.Error; status.Text = "设置无法读取，请重新填写。"; }

            const int inset = 24;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
                Margin = Padding.Empty };
            root.SuspendLayout();
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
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

            var tabStrip = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                Padding = new Padding(inset, 0, 0, 0), WrapContents = false, BackColor = Theme.Green };
            textTab = new BrowserTab("文本翻译", true);
            docTab = new BrowserTab("文档翻译", false);
            textTab.Click += delegate { SwitchTab(true); };
            docTab.Click += delegate { SwitchTab(false); };
            tabStrip.Controls.Add(textTab);
            tabStrip.Controls.Add(docTab);
            root.Controls.Add(tabStrip, 0, 1);

            textPage = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            textPage.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            textPage.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            docPage = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Visible = false };
            docPage.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            docPage.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(textPage, 0, 2);
            root.Controls.Add(docPage, 0, 2);


            swap.Anchor = AnchorStyles.None;
            swap.Size = new Size(30, 30);
            swap.FlatAppearance.BorderColor = Theme.Line;
            swap.FlatAppearance.BorderSize = 1;
            swap.BackColor = Color.White;
            swap.ForeColor = Theme.Green;
            swap.Click += delegate
            {
                var picked = source.SelectedIndex;
                source.SelectedIndex = target.SelectedIndex;
                target.SelectedIndex = picked;
            };

            var editors = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Margin = new Padding(inset, 12, inset, 0) };
            editors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            editors.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
            editors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            output.BackColor = Theme.Result;
            editors.Controls.Add(EditorPanel("原文", input, source, inputHint, new Padding(0, 0, 0, 0)), 0, 0);
            editors.Controls.Add(EditorPanel("译文", output, target, outputHint, new Padding(0, 0, 0, 0)), 2, 0);
            editors.Controls.Add(swap, 1, 0);

            textPage.Controls.Add(editors, 0, 0);

            var docToolbar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Margin = new Padding(inset, 10, inset, 0), BackColor = Theme.Canvas };
            docToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            docToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            docToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var docButtons = Theme.Actions();
            docOpen.Width = docRun.Width = docSave.Width = 96;
            docRun.Enabled = docSave.Enabled = false;
            docButtons.Controls.Add(docOpen);
            docButtons.Controls.Add(docRun);
            docButtons.Controls.Add(docSave);
            docLabel.AutoSize = false;
            docLabel.Dock = DockStyle.Fill;
            docLabel.TextAlign = ContentAlignment.MiddleLeft;
            docLabel.Margin = new Padding(4, 0, 0, 0);
            docLabel.Text = "拖入或选择 txt / docx / pdf 文档";
            docToolbar.Controls.Add(docButtons, 0, 0);
            docToolbar.Controls.Add(docLabel, 1, 0);
            docPage.Controls.Add(docToolbar, 0, 0);

            var docEditors = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = new Padding(inset, 12, inset, 0) };
            docEditors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            docEditors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            docInput.BackColor = Color.White;
            docOutput.BackColor = Theme.Result;
            docEditors.Controls.Add(EditorPanel("原文预览", docInput, null, null, new Padding(0, 0, 9, 0)), 0, 0);
            docEditors.Controls.Add(EditorPanel("译文预览", docOutput, null, null, new Padding(9, 0, 0, 0)), 1, 0);
            docPage.Controls.Add(docEditors, 0, 1);
            docPage.AllowDrop = true;
            docPage.DragEnter += delegate(object sender, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            docPage.DragDrop += async delegate(object sender, DragEventArgs e)
            {
                var dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (dropped != null && dropped.Length != 0) await LoadDocument(dropped[0]);
            };


            status.Dock = DockStyle.Fill;
            status.AutoSize = false;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Margin = new Padding(inset, 0, inset, 0);
            root.Controls.Add(status, 0, 3);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Margin = Padding.Empty, Padding = new Padding(inset, 8, inset, 0), BackColor = Theme.Canvas };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var buttons = Theme.Actions();
            buttons.Controls.Add(run);
            buttons.Controls.Add(copy);

            copy.Enabled = false;
            capture.Width = 112;
            capture.Margin = Padding.Empty;

            footer.Controls.Add(buttons, 0, 0);
            footer.Controls.Add(capture, 2, 0);
            textPage.Controls.Add(footer, 0, 1);

            gear.Click += delegate { OpenSettings(); };
            git.Click += delegate { OpenRepository(); };
            run.Click += async delegate { await Translate(); };
            copy.Click += delegate { var copied = Theme.Copy(output.Text); SetStatus(copied ? "已复制译文" : "剪贴板暂不可用", copied ? StatusTone.Success : StatusTone.Error); };
            capture.Click += async delegate { await Screenshot(); };
            docOpen.Click += async delegate { await PickDocument(); };
            docRun.Click += async delegate { await TranslateDocument(); };
            docSave.Click += delegate { SaveDocument(); };
            input.TextChanged += delegate { UpdateHints(); };
            input.GotFocus += delegate { UpdateHints(); };
            input.LostFocus += delegate { UpdateHints(); };
            output.TextChanged += delegate { UpdateHints(); };
            var tips = new ToolTip();
            tips.SetToolTip(gear, "设置");
            tips.SetToolTip(git, "打开 Git 仓库");
            tips.SetToolTip(copy, "复制译文");
            tips.SetToolTip(run, "翻译输入内容 (Ctrl+Enter)");
            tips.SetToolTip(swap, "交换输入和输出语言");

            inputHint.Font = outputHint.Font = Theme.EditorText;
            inputHint.Cursor = outputHint.Cursor = Cursors.IBeam;
            inputHint.Click += delegate { input.Focus(); };
            outputHint.Click += delegate { input.Focus(); };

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
            UpdateHints();

            root.ResumeLayout(false);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ResumeLayout(true);
        }

        private static Control EditorPanel(string title, RichTextBox editor, ComboBox language, Label hint, Padding margin)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = Padding.Empty, Padding = new Padding(16, 0, 12, 0),
                BackColor = editor.BackColor };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var label = Theme.Label(title, Theme.Ink);
            label.Font = Theme.Heading;
            label.Anchor = AnchorStyles.Left;
            label.Margin = Padding.Empty;
            header.Controls.Add(label, 0, 0);
            if (language != null)
            {
                language.Anchor = AnchorStyles.Right;
                language.Margin = Padding.Empty;
                language.Width = 124;
                header.Controls.Add(language, 1, 0);
            }
            panel.Controls.Add(header, 0, 0);
            panel.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Line, Margin = Padding.Empty }, 0, 1);
            var writingArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(14, 12, 14, 12),
                BackColor = editor.BackColor };
            writingArea.Controls.Add(editor);
            if (hint != null)
            {
                hint.AutoSize = true;
                hint.Location = new Point(17, 15);
                hint.BackColor = editor.BackColor;
                writingArea.Controls.Add(hint);
                writingArea.Controls.SetChildIndex(hint, 0);
            }
            panel.Controls.Add(writingArea, 0, 2);
            var card = new EditorBorder(panel) { Padding = new Padding(1), Margin = margin, BackColor = editor.BackColor };
            editor.GotFocus += delegate { card.FocusedInside = true; };
            editor.LostFocus += delegate { card.FocusedInside = false; };
            return card;
        }

        private readonly Label inputHint = Theme.Label("输入或粘贴文字，Ctrl+Enter 翻译", Theme.Muted);
        private readonly Label outputHint = Theme.Label("译文将显示在这里", Theme.Muted);

        private void UpdateHints()
        {
            if (IsDisposed) return;
            inputHint.Visible = input.TextLength == 0;
            outputHint.Visible = output.TextLength == 0;
        }

        private enum StatusTone { Neutral, Success, Error }

        private void SetStatus(string text, StatusTone tone = StatusTone.Neutral)
        {
            status.Text = text;
            status.ForeColor = tone == StatusTone.Success ? Theme.Green :
                tone == StatusTone.Error ? Theme.Error : Theme.Muted;
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            if (keys == (Keys.Control | Keys.Enter))
            {
                BeginInvoke((Action)(async () => { if (docPage.Visible) await TranslateDocument(); else await Translate(); }));
                return true;
            }
            if (keys == (Keys.Control | Keys.Tab))
            {
                SwitchTab(!textPage.Visible);
                return true;
            }
            return base.ProcessCmdKey(ref message, keys);
        }

        private void SwitchTab(bool text)
        {
            textPage.Visible = text;
            docPage.Visible = !text;
            textTab.Active = text;
            docTab.Active = !text;
            if (text) input.Focus(); else docOpen.Focus();
        }

        private async Task PickDocument()
        {
            using (var picker = new OpenFileDialog
            {
                Title = "选择要翻译的文档",
                Filter = "可翻译文档 (*.txt;*.docx;*.pdf)|*.txt;*.docx;*.pdf|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                await LoadDocument(picker.FileName);
            }
        }

        private async Task LoadDocument(string path)
        {
            docOpen.Enabled = docRun.Enabled = docSave.Enabled = false;
            docInput.Clear();
            docOutput.Clear();
            document = null;
            documentTranslation = null;
            documentPath = path;
            docLabel.Text = Path.GetFileName(path);
            SetStatus("正在读取文档…");
            try
            {
                var opened = await Documents.Open(path, Locales[source.SelectedIndex]).ConfigureAwait(true);
                if (IsDisposed) return;
                document = opened;
                docInput.Text = opened.Preview;
                SetStatus("文档已载入 " + Path.GetFileName(path) + "，共 " + opened.Characters.ToString("N0") +
                    " 字，点击「翻译文档」开始。", StatusTone.Success);
            }
            catch (Exception error)
            {
                if (!IsDisposed) SetStatus(Translation.ErrorMessage(error), StatusTone.Error);
            }
            finally
            {
                if (!IsDisposed) { docOpen.Enabled = true; docRun.Enabled = document != null; }
            }
        }

        private async Task TranslateDocument()
        {
            if (!docOpen.Enabled) return;
            if (document == null) { SetStatus("请先选择文档。"); return; }
            if (!HasKey()) return;
            var groups = GroupUnits(document.Units, 1200);
            var confirm = MessageBox.Show(this,
                "文档《" + Path.GetFileName(documentPath) + "》共 " + document.Characters.ToString("N0") +
                " 字，将分 " + groups.Length + " 组调用模型 API 翻译" +
                (document.Format == "docx" ? "，译文写回 docx 并保留原格式" :
                 document.Format == "pdf" ? "，输出为 docx 文档（保留段落，不含原排版）" : "，保存为 txt") +
                "。继续吗？", "YTranslate · 文档翻译", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (confirm != DialogResult.OK) { SetStatus("已取消文档翻译。"); return; }

            docOpen.Enabled = docRun.Enabled = docSave.Enabled = false;
            docOutput.Clear();
            var translation = new string[document.Units.Length];
            var failed = 0;
            var sourceName = Languages[source.SelectedIndex];
            var targetName = Languages[target.SelectedIndex];
            try
            {
                var done = 0;
                var total = groups.Length;
                using (var slots = new SemaphoreSlim(3))
                {
                    var jobs = groups.Select(async group =>
                    {
                        await slots.WaitAsync(lifetime.Token).ConfigureAwait(false);
                        try
                        {
                            var joined = string.Join("\n", group.Select(index => document.Units[index]));
                            string[] parts = null;
                            var misaligned = false;
                            try
                            {
                                var result = await Translation.Run(settings, joined, sourceName, targetName, lifetime.Token).ConfigureAwait(false);
                                parts = result.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
                                if (parts.Length != group.Count) misaligned = true;
                            }
                            catch (Exception) { if (!lifetime.IsCancellationRequested) misaligned = true; else throw; }
                            if (misaligned && group.Count > 1)
                            {
                                // Group lines came back misaligned; retry each unit on its own.
                                parts = new string[group.Count];
                                for (var i = 0; i < group.Count; i++)
                                    parts[i] = await Translation.Run(settings, document.Units[group[i]], sourceName, targetName, lifetime.Token).ConfigureAwait(false);
                            }
                            if (parts == null || parts.Length != group.Count) throw new InvalidOperationException("翻译结果与原文行数不一致。");
                            for (var i = 0; i < group.Count; i++) translation[group[i]] = parts[i];
                        }
                        catch (Exception)
                        {
                            Interlocked.Add(ref failed, group.Count);
                        }
                        finally { slots.Release(); }
                        var finished = Interlocked.Increment(ref done);
                        if (!IsDisposed) BeginInvoke((Action)delegate { SetStatus("正在翻译文档 " + finished + "/" + total + "…"); });
                    });
                    await Task.WhenAll(jobs).ConfigureAwait(true);
                }
                if (IsDisposed) return;
                documentTranslation = translation;
                docOutput.Text = string.Join(Environment.NewLine, translation.Select((t, i) => t ?? "〔未翻译〕" + document.Units[i]));
                if (failed == 0)
                {
                    docSave.Enabled = true;
                    SetStatus("文档翻译完成，点击「保存译文」。", StatusTone.Success);
                }
                else
                {
                    docSave.Enabled = true;
                    SetStatus("翻译完成，但有 " + failed + " 个片段失败（保留原文，可重试）。", StatusTone.Error);
                }
            }
            catch (Exception error) { if (!IsDisposed) SetStatus(Translation.ErrorMessage(error), StatusTone.Error); }
            finally { if (!IsDisposed) docOpen.Enabled = docRun.Enabled = document != null; }
        }

        private void SaveDocument()
        {
            if (document == null || documentTranslation == null) { SetStatus("没有可保存的译文。"); return; }
            var outputExt = document.Format == "txt" ? ".txt" : ".docx";
            var filter = document.Format == "txt" ? "文本文件 (*.txt)|*.txt" : "Word 文档 (*.docx)|*.docx";
            var defaultName = Path.Combine(Path.GetDirectoryName(documentPath) ?? "",
                Path.GetFileNameWithoutExtension(documentPath) + ".译文" + outputExt);
            using (var save = new SaveFileDialog
            {
                Title = "保存译文",
                Filter = filter,
                FileName = defaultName,
                OverwritePrompt = true
            })
            {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var merged = documentTranslation.Select((t, i) => t ?? document.Units[i]).ToArray();
                    File.WriteAllBytes(save.FileName, Documents.Render(document, merged));

                    SetStatus("已保存 " + Path.GetFileName(save.FileName), StatusTone.Success);
                }
                catch (Exception error) { SetStatus(Translation.ErrorMessage(error), StatusTone.Error); }
            }
        }

        // Greedily packs consecutive units into groups whose joined length stays
        // within the limit, so one request covers several small paragraphs.
        private static System.Collections.Generic.List<int>[] GroupUnits(string[] units, int limit)
        {
            var groups = new System.Collections.Generic.List<System.Collections.Generic.List<int>>();
            var current = new System.Collections.Generic.List<int>();
            var size = 0;
            for (var i = 0; i < units.Length; i++)
            {
                var length = units[i].Length;
                if (current.Count != 0 && size + length + 1 > limit)
                {
                    groups.Add(current);
                    current = new System.Collections.Generic.List<int>();
                    size = 0;
                }
                current.Add(i);
                size += length + 1;
            }
            if (current.Count != 0) groups.Add(current);
            return groups.ToArray();
        }



        private async Task Translate()
        {
            if (!run.Enabled) return;
            var text = input.Text.Trim();
            if (text.Length == 0) { SetStatus("请输入要翻译的内容。"); input.Focus(); return; }
            if (!HasKey()) return;
            run.Enabled = copy.Enabled = false;
            output.Clear();
            SetStatus("正在翻译…");
            try
            {
                var result = await Translation.Run(settings, text, Languages[source.SelectedIndex], Languages[target.SelectedIndex], partial =>
                {
                    BeginInvoke((Action)delegate { if (!IsDisposed) output.Text = partial; });
                }, lifetime.Token);
                if (IsDisposed) return;
                output.Text = result;
                SetStatus("翻译完成", StatusTone.Success);

            }
            catch (Exception error) { if (!IsDisposed) SetStatus(Translation.ErrorMessage(error), StatusTone.Error); }
            finally { if (!IsDisposed) { run.Enabled = true; copy.Enabled = output.TextLength != 0; } }
        }


        private bool HasKey()
        {
            if (!string.IsNullOrWhiteSpace(settings.ApiKey)) return true;
            SetStatus("未设置 API Key；请点击右上角齿轮。", StatusTone.Error);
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
            catch (Exception) { if (!IsDisposed) SetStatus("无法获取屏幕截图。", StatusTone.Error); }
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
            catch (Exception) { SetStatus("无法读取 Windows 启动设置。", StatusTone.Error); }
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
            SetStatus("已保存设置", StatusTone.Success);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!Hotkey.Register(Handle, hotkeyId, (Keys)settings.Hotkey))
                SetStatus("截图快捷键被占用，可在设置中更换。", StatusTone.Error);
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
            catch (Win32Exception) { SetStatus("无法打开 Git 仓库。", StatusTone.Error); }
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
        public static readonly Color Green = Color.FromArgb(31, 74, 62);
        public static readonly Color GreenHover = Color.FromArgb(42, 92, 77);
        public static readonly Color GreenPressed = Color.FromArgb(24, 58, 48);
        public static readonly Color Canvas = Color.FromArgb(243, 246, 244);
        public static readonly Color Result = Color.FromArgb(248, 250, 249);
        public static readonly Color Pale = Color.FromArgb(236, 242, 239);
        public static readonly Color Line = Color.FromArgb(213, 224, 218);
        public static readonly Color Ink = Color.FromArgb(28, 38, 34);
        public static readonly Color Muted = Color.FromArgb(110, 124, 117);
        public static readonly Color Error = Color.FromArgb(164, 58, 48);

        internal static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            var diameter = radius * 2;
            if (diameter <= 1 || bounds.Width < diameter || bounds.Height < diameter)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static int DpiScale(Control control, int value)
        {
            return Math.Max(1, (int)Math.Round(value * control.DeviceDpi / 96f));
        }
        public static readonly Font Body = new Font("Microsoft YaHei UI", 9);
        public static readonly Font Heading = new Font("Microsoft YaHei UI", 10, FontStyle.Bold);
        public static readonly Font EditorText = new Font("Microsoft YaHei UI", 11);
        public static readonly Font Title = new Font("Segoe UI Semibold", 16);

        public static Button Button(string text, bool primary)
        {
            return new SoftButton(text, primary);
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

    internal sealed class SoftButton : Button
    {
        private readonly bool primary;
        private bool hovered;
        private bool pressed;

        public SoftButton(string text, bool primary)
        {
            this.primary = primary;
            Text = text;
            Size = new Size(86, 36);
            Margin = new Padding(0, 0, 8, 0);
            Cursor = Cursors.Hand;
            ForeColor = primary ? Color.White : Theme.Ink;
            BackColor = primary ? Theme.Green : Color.White;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Parent == null ? Theme.Canvas : Parent.BackColor);
            var bounds = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            Color fill;
            if (!Enabled) fill = primary ? Theme.Pale : Color.FromArgb(247, 249, 248);
            else if (primary) fill = pressed ? Theme.GreenPressed : hovered ? Theme.GreenHover : Theme.Green;
            else fill = pressed ? Theme.Line : hovered ? Theme.Pale : Color.White;
            var ink = !Enabled ? Theme.Muted : primary ? Color.White : Theme.Ink;
            using (var path = Theme.RoundedRect(bounds, Theme.DpiScale(this, 8)))
            using (var brush = new SolidBrush(fill))
            {
                graphics.FillPath(brush, path);
                using (var pen = new Pen(primary ? fill : Theme.Line, 1f))
                    graphics.DrawPath(pen, path);
                TextRenderer.DrawText(graphics, Text, Font, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }
    }

    internal sealed class BrowserTab : Button
    {
        private bool active;
        private bool hovered;

        public BrowserTab(string text, bool active)
        {
            Text = text;
            this.active = active;
            Size = new Size(128, 34);
            Margin = new Padding(8, 4, 0, 0);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public bool Active
        {
            get { return active; }
            set { active = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Parent == null ? Theme.Green : Parent.BackColor);
            if (active)
            {
                var radius = Theme.DpiScale(this, 9);
                var bounds = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height + radius);
                using (var path = Theme.RoundedRect(bounds, radius))
                using (var brush = new SolidBrush(Theme.Canvas))
                    graphics.FillPath(brush, path);
                TextRenderer.DrawText(graphics, Text, Font, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), Theme.Ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
            else
            {
                var ink = Color.FromArgb(hovered ? 255 : 205, 255, 255, 255);
                TextRenderer.DrawText(graphics, Text, Font, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }
    }

    internal sealed class EditorBorder : Panel
    {
        private bool focusedInside;
        private Region region;

        public EditorBorder(Control editor)
        {
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            Padding = new Padding(1);
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = editor.BackColor;
            Controls.Add(editor);
        }

        public bool FocusedInside
        {
            get { return focusedInside; }
            set
            {
                if (focusedInside == value) return;
                focusedInside = value;
                Invalidate();
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var bounds = new Rectangle(Point.Empty, ClientSize);
            if (bounds.Width < 3 || bounds.Height < 3) return;
            using (var path = Theme.RoundedRect(bounds, Theme.DpiScale(this, 7)))
            {
                var next = new Region(path);
                if (region != null) region.Dispose();
                region = next;
                Region = next;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            using (var path = Theme.RoundedRect(bounds, Theme.DpiScale(this, 7)))
            using (var pen = new Pen(focusedInside ? Theme.Green : Theme.Line, focusedInside ? 1.4f : 1f))
                e.Graphics.DrawPath(pen, path);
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

    internal enum IconKind { Settings, Git, Copy, Close, Swap }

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


        private void PaintChrome(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(1, 1, ClientSize.Width - 3, ClientSize.Height - 3);
            using (var path = Theme.RoundedRect(bounds, Theme.DpiScale(this, 7)))
            using (var fill = new SolidBrush(hovered ? FlatAppearance.MouseOverBackColor : BackColor))
                e.Graphics.FillPath(fill, path);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            PaintChrome(e);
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
                    case IconKind.Swap:
                        e.Graphics.DrawLine(pen, -9, -3, 8, -3);
                        e.Graphics.DrawLines(pen, new[] { new Point(4, -7), new Point(8, -3), new Point(4, 1) });
                        e.Graphics.DrawLine(pen, 9, 3, -8, 3);
                        e.Graphics.DrawLines(pen, new[] { new Point(-4, -1), new Point(-8, 3), new Point(-4, 7) });
                        break;

                }
            }
        }
    }
}
