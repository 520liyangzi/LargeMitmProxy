using System;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MitmDesk {
    internal sealed class PortDialog : Form {
        readonly string settings = Path.Combine(Program.Data, "scripts-v1.txt");
        readonly Label scriptState;
        readonly string ldSettings = Path.Combine(Program.Data, "ldplayer-settings.txt");
        readonly CheckBox sync = new CheckBox();
        readonly Label destination;
        readonly Button setup;
        EmulatorOptions emulator;
        bool pending, recovering;
        internal ProxyLease Lease { get; private set; }
        internal bool ScriptsEdited { get; private set; }
        readonly TextBox number = new TextBox();
        readonly Label feedback = new Label();
        readonly Color teal = Color.FromArgb(0, 100, 108);
        readonly Color muted = Color.FromArgb(71, 94, 117);
        internal LaunchPorts Choice { get; private set; }

        internal PortDialog(int previous, EventWaitHandle wake) {
            SuspendLayout();
            Text = "MitmDesk  ·  启动设置";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Microsoft YaHei UI", 9.5F);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            ClientSize = new Size(516, 492);
            ForeColor = Color.FromArgb(21, 45, 71);
            BackColor = Color.White;
            var title = new Label { Text = "模拟器代理端口", Font = new Font(Font.FontFamily, 14F, FontStyle.Bold) };
            title.SetBounds(24, 17, 466, 34);
            var hint = new Label { Text = "确认本次抓包端口。雷电可自动同步，其他设备需手动修改。", ForeColor = muted };
            hint.SetBounds(25, 57, 466, 28);
            number.Font = new Font("Segoe UI", 15F);
            number.SetBounds(26, 94, 290, 38);
            number.TabIndex = 0;
            number.Text = previous.ToString(CultureInfo.InvariantCulture);
            number.TextChanged += delegate { Note(); };
            var suggest = MakeButton("推荐可用端口", 330, 93, 160, 1, false);
            suggest.Click += delegate {
                int port = LaunchPorts.Suggest();
                if (port == 0) { Reject("没有找到可用端口，请手动输入。"); return; }
                number.Text = port.ToString(CultureInfo.InvariantCulture);
                number.Focus();
                number.SelectAll();
            };
            feedback.SetBounds(25, 138, 466, 32);
            var link = new Panel { BackColor = DeskStyle.Paper, TabIndex = 2 };
            link.SetBounds(26, 177, 464, 92);
            Controls.Add(link);
            sync.Text = "雷电模拟器 · 自动同步代理";
            sync.ForeColor = DeskStyle.Teal;
            sync.Font = new Font(Font.FontFamily, 11, FontStyle.Bold);
            sync.SetBounds(16, 8, 290, 32);
            link.Controls.Add(sync);
            setup = DeskStyle.ActionAt(link, "设置", 312, 11, 134, 34, Color.White, DeskStyle.Teal, Configure);
            destination = DeskStyle.TextAt(link, "", 16, 47, 435, 36, 9.5F, muted, false);
            try { emulator = EmulatorOptions.Load(ldSettings); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "无法读取雷电设置"); }
            pending = File.Exists(Program.Recovery);
            sync.Enabled = !pending;
            sync.Checked = !pending && emulator != null && emulator.Enabled;
            sync.CheckedChanged += delegate {
                if (sync.Checked && emulator == null) {
                    ChooseEmulator();
                    if (emulator == null) sync.Checked = false;
                }
                DescribeProxy();
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (recovering && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            };
            Note();
            var card = new Panel { BackColor = DeskStyle.Navy, TabIndex = 3 };
            card.SetBounds(26, 285, 464, 122);
            Controls.Add(card);
            DeskStyle.TextAt(card, "Python 脚本", 15, 10, 236, 29, 12, Color.White, true);
            DeskStyle.TextAt(card, "自动改请求头、改响应或 Mock 接口。", 16, 45, 294, 25, 9.5F, Color.FromArgb(201,224,237), false);
            scriptState = DeskStyle.TextAt(card, "", 16, 79, 284, 28, 9.5F, DeskStyle.Mint, true);
            RefreshScripts();
            DeskStyle.ActionAt(card, "脚本管理", 312, 18, 134, 40, DeskStyle.Mint, DeskStyle.Navy, EditScripts);
            DeskStyle.ActionAt(card, "使用指南与示例", 312, 68, 134, 36, Color.FromArgb(38, 67, 94), Color.White,
                delegate { DeskStyle.ShowGuide(this); });
            var start = MakeButton("启动抓包", 346, 432, 144, 4, true);
            start.Click += delegate {
                string error;
                Choice = LaunchPorts.Choose(number.Text, out error);
                if (Choice == null) { Reject(error); return; }
                if (!pending && emulator != null) {
                    try {
                        var chosen = new EmulatorOptions(sync.Checked, emulator.Exe, emulator.Serial, emulator.Host, emulator.DeviceId);
                        chosen.Save(ldSettings);
                        if (chosen.Enabled) Lease = new ProxyLease(chosen, Choice.Proxy, Program.Recovery);
                    } catch (Exception ex) {
                        MessageBox.Show(this, "无法保存雷电设置。\n" + ex.Message, "启动设置");
                        return;
                    }
                }
                DialogResult = DialogResult.OK;
            };
            var cancel = MakeButton("取消", 236, 432, 98, 5, false);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = start;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { title, hint, number, suggest, feedback, start, cancel });
            Shown += delegate { number.Focus(); number.SelectAll(); };
            var check = new System.Windows.Forms.Timer { Interval = 300 };
            check.Tick += delegate { if (Enabled && wake.WaitOne(0)) { Activate(); BringToFront(); } };
            check.Start();
            Disposed += delegate { check.Dispose(); };
            ResumeLayout(true);
        }

        Button MakeButton(string text, int x, int y, int w, int tab, bool primary) {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, TabIndex = tab,
                ForeColor = primary ? Color.White : teal, BackColor = primary ? teal : Color.White };
            b.FlatAppearance.BorderColor = primary ? teal : Color.FromArgb(188, 204, 214);
            b.SetBounds(x, y, w, 36);
            return b;
        }

        void DescribeProxy() {
            if (destination == null) return;
            setup.Text = pending ? "恢复上次代理" : "设置";
            if (pending) {
                destination.ForeColor = Color.Firebrick;
                destination.Text = "上次代理尚未恢复。请先连接原实例并恢复，或手动配置。";
            } else if (sync.Checked && emulator != null) {
                int port;
                destination.ForeColor = DeskStyle.Teal;
                destination.Text = emulator.Serial + "   →   " + emulator.Host + ":" +
                    (LaunchPorts.Parse(number.Text, out port) ? port.ToString(CultureInfo.InvariantCulture) : "待填写");
            } else {
                destination.ForeColor = muted;
                destination.Text = "启用后临时使用全局代理，保留 Wi-Fi 里的 IP 和端口。";
            }
        }

        void ChooseEmulator() {
            using (var dialog = new EmulatorDialog(emulator)) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                emulator = dialog.Choice;
                sync.Checked = true;
                DescribeProxy();
            }
        }

        async void Configure(object sender, EventArgs args) {
            if (!pending) { ChooseEmulator(); return; }
            if (emulator == null) {
                MessageBox.Show(this, "请先找回原雷电设置文件，再恢复代理。\n" + ldSettings, "雷电模拟器");
                return;
            }
            string exe = emulator.Exe;
            if (!File.Exists(exe)) {
                using (var pick = new OpenFileDialog { Title = "重新选择雷电目录中的 adb.exe", RestoreDirectory = true,
                        Filter = "Android 调试桥|adb.exe" }) {
                    if (pick.ShowDialog(this) != DialogResult.OK) return;
                    exe = pick.FileName;
                }
            }
            recovering = true;
            Enabled = false;
            destination.Text = "正在检查 " + emulator.Serial + " 的全局代理…";
            try {
                var config = new EmulatorOptions(emulator.Enabled, exe, emulator.Serial, emulator.Host, emulator.DeviceId);
                bool restored = await Task.Run(() =>
                    ProxyLease.Recover(config, Program.Recovery, new AdbClient(config.Exe, config.Serial)));
                if (IsDisposed) return;
                emulator = config;
                pending = false;
                sync.Enabled = true;
                sync.Checked = restored && config.Enabled;
                feedback.ForeColor = muted;
                feedback.Text = restored ? "已恢复原全局代理。" : "检测到代理已变更，已保留新配置。";
            } catch (Exception ex) {
                if (!IsDisposed) {
                    Enabled = true;
                    MessageBox.Show(this, ex.Message + "\n请连接原实例后再次点击恢复。", "未能恢复代理");
                }
            } finally {
                recovering = false;
                if (!IsDisposed) { Enabled = true; DescribeProxy(); }
            }
        }

        void RefreshScripts() {
            try {
                var paths = ScriptSet.Active(ScriptSet.Load(settings));
                scriptState.Text = paths.Length == 0 ? "沿用 mitmweb 配置" : "已勾选 " + paths.Length + " 个脚本";
            } catch (Exception) {
                scriptState.Text = "请检查脚本列表";
            }
        }

        void EditScripts(object sender, EventArgs e) {
            try {
                List<ScriptEntry> entries;
                try { entries = ScriptSet.Load(settings); }
                catch (InvalidDataException) {
                    if (MessageBox.Show(this, "脚本列表格式有误。是否重新设置？", "脚本管理",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                    entries = new List<ScriptEntry>();
                }
                using (var edit = new ScriptDialog(settings, entries, false, true)) {
                    if (edit.ShowDialog(this) == DialogResult.OK) ScriptsEdited = true;
                }
                RefreshScripts();
            } catch (Exception ex) { MessageBox.Show(this, ex.Message, "脚本管理"); }
        }

        void Note() {
            DescribeProxy();
            feedback.ForeColor = muted;
            feedback.Text = "启动后会记住端口。点 × 收起到托盘，抓包继续。";
        }

        void Reject(string text) {
            feedback.ForeColor = Color.Firebrick;
            feedback.Text = text;
            number.Focus();
            number.SelectAll();
        }
    }
}
