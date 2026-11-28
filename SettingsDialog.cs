using System;
using System.Drawing;
using System.IO;
using System.Security;
using System.Threading;
using System.Windows.Forms;

namespace YTranslate
{
    internal sealed class SettingsDialog : Form
    {
        private static readonly string[] Efforts = { "", "low", "high", "max" };
        private readonly TextBox url = new TextBox { AccessibleName = "API 地址" };
        private readonly TextBox apiKey = new TextBox { AccessibleName = "API Key", UseSystemPasswordChar = true };
        private readonly ComboBox model = new ComboBox { AccessibleName = "模型", DropDownStyle = ComboBoxStyle.DropDown };
        private readonly Button fetch = Theme.Button("获取模型", false);
        private readonly TextBox shortcut = new TextBox { AccessibleName = "截图快捷键", ReadOnly = true, BackColor = Color.White, ShortcutsEnabled = false };
        private readonly ComboBox thinking;
        private readonly ComboBox polish;
        private readonly ComboBox closeAction;
        private readonly CheckBox startup = new CheckBox { Text = "登录 Windows 时启动（最小化）", AutoSize = true, ForeColor = Theme.Ink };
        private readonly Label status = Theme.Label("", Theme.Muted);
        private readonly Button save = Theme.Button("保存", true);
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private Keys shortcutKeys;

        public SettingsDialog(Settings current, bool launches, Action<Settings, bool> apply)
        {
            SuspendLayout();
            Text = "YTranslate · 设置";
            Font = Theme.Body;
            BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(590, 491);
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            var heading = Theme.Label("设置", Theme.Ink);
            heading.Font = Theme.Heading;
            url.Text = current.BaseUrl;
            apiKey.Text = current.ApiKey;
            model.Text = current.Model;
            shortcutKeys = (Keys)current.Hotkey;
            shortcut.Text = DisplayKey(shortcutKeys);
            shortcut.KeyDown += ReadShortcut;
            startup.Checked = launches;
            thinking = Theme.Picker("思考级别", new[] { "关闭（更快）", "低", "高", "最高" }, Math.Max(0, Array.IndexOf(Efforts, current.Thinking)));
            polish = Theme.Picker("润色程度", new[] { "忠实直译", "自然（默认）", "深度润色" }, Math.Max(0, Math.Min(2, current.Polish)));
            closeAction = Theme.Picker("点 × 时", new[] { "最小化到任务栏", "退出程序" }, current.MinimizeOnClose ? 0 : 1);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3,
                Padding = new Padding(22, 16, 22, 14) };
            grid.SuspendLayout();
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 103));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(grid);
            grid.Controls.Add(heading, 0, 0);
            grid.SetColumnSpan(heading, 3);
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            Field(grid, 1, "API 地址", url, null);
            Field(grid, 2, "API Key", apiKey, null);
            Field(grid, 3, "模型", model, fetch);
            var clear = Theme.Button("清除", false);
            clear.Click += delegate { shortcutKeys = Keys.None; shortcut.Text = DisplayKey(shortcutKeys); };
            Field(grid, 4, "截图快捷键", shortcut, clear);
            Field(grid, 5, "思考级别", thinking, null);
            Field(grid, 6, "润色程度", polish, null);
            Field(grid, 7, "开机启动", startup, null);
            Field(grid, 8, "点 × 时", closeAction, null);

            var hint = Theme.Label("快捷键：点击输入框后按 Ctrl / Alt / Shift + 另一键。\r\n截图只发送识别出的文字；Key 由 Windows 加密保存。", Theme.Muted);
            hint.Margin = new Padding(0, 3, 0, 0);
            grid.Controls.Add(hint, 0, 9);
            grid.SetColumnSpan(hint, 3);
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
            status.AutoEllipsis = true;
            status.AutoSize = false;
            status.Dock = DockStyle.Fill;
            grid.Controls.Add(status, 0, 10);
            grid.SetColumnSpan(status, 3);
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var actions = Theme.Actions();
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.Dock = DockStyle.Fill;
            var cancel = Theme.Button("取消", false);
            cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(save);
            actions.Controls.Add(cancel);
            grid.Controls.Add(actions, 0, 11);
            grid.SetColumnSpan(actions, 3);
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            CancelButton = cancel;
            AcceptButton = save;
            fetch.Click += async delegate { await FetchModels(); };
            save.Click += delegate
            {
                try { apply(Current(), startup.Checked); DialogResult = DialogResult.OK; }
                catch (ArgumentException error) { status.Text = error.Message; }
                catch (IOException) { status.Text = "无法写入设置文件。"; }
                catch (UnauthorizedAccessException) { status.Text = "没有权限保存设置。"; }
                catch (SecurityException) { status.Text = "没有权限修改 Windows 启动设置。"; }
                catch (Exception) { status.Text = "无法保存设置，请重试。"; }
            };
            FormClosed += delegate { lifetime.Cancel(); };
            Disposed += delegate { lifetime.Dispose(); };
            grid.ResumeLayout(false);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ResumeLayout(true);
        }

        private Settings Current()
        {
            return new Settings { BaseUrl = url.Text.Trim(), ApiKey = apiKey.Text.Trim(), Model = model.Text.Trim(),
                Thinking = Efforts[thinking.SelectedIndex], Polish = polish.SelectedIndex, Hotkey = (int)shortcutKeys,
                MinimizeOnClose = closeAction.SelectedIndex == 0 };
        }

        private async System.Threading.Tasks.Task FetchModels()
        {
            var requested = Current();
            fetch.Enabled = save.Enabled = model.Enabled = url.Enabled = apiKey.Enabled = false;
            status.Text = "正在获取模型…";
            try
            {
                var names = await Translation.Models(requested, lifetime.Token);
                if (IsDisposed) return;
                model.Items.Clear();
                model.Items.AddRange(names);
                var index = Array.IndexOf(names, requested.Model);
                model.SelectedIndex = index >= 0 ? index : 0;
                status.Text = "已获取 " + names.Length + " 个模型。";
            }
            catch (Exception error) { if (!IsDisposed) status.Text = Translation.ErrorMessage(error); }
            finally
            {
                if (!IsDisposed) fetch.Enabled = save.Enabled = model.Enabled = url.Enabled = apiKey.Enabled = true;
            }
        }

        private static void Field(TableLayoutPanel grid, int row, string title, Control control, Button action)
        {
            var label = Theme.Label(title, Theme.Green);
            label.Anchor = AnchorStyles.Left;
            grid.Controls.Add(label, 0, row);
            control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            control.Margin = new Padding(0, 0, 8, 0);
            grid.Controls.Add(control, 1, row);
            if (action == null) grid.SetColumnSpan(control, 2);
            else
            {
                action.Anchor = AnchorStyles.Left;
                action.Height = 29;
                grid.Controls.Add(action, 2, row);
            }
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
        }

        private void ReadShortcut(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Tab || e.KeyCode == Keys.Escape) return;
            e.SuppressKeyPress = true;
            if (e.Modifiers == Keys.None || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.Menu) return;
            shortcutKeys = e.KeyData;
            shortcut.Text = DisplayKey(shortcutKeys);
        }

        private static string DisplayKey(Keys keys)
        {
            if (keys == Keys.None) return "未设置";
            return new KeysConverter().ConvertToInvariantString(keys);
        }
    }
}
