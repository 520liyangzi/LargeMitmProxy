using System;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace MitmDesk {
    internal sealed class PortDialog : Form {
        readonly string settings = Path.Combine(Program.Data, "scripts-v1.txt");
        readonly Label scriptState;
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
            ClientSize = new Size(516, 386);
            ForeColor = Color.FromArgb(21, 45, 71);
            BackColor = Color.White;
            var title = new Label { Text = "模拟器代理端口", Font = new Font(Font.FontFamily, 14F, FontStyle.Bold) };
            title.SetBounds(24, 17, 466, 34);
            var hint = new Label { Text = "请将模拟器的代理端口设为相同的数字，代理地址保持不变。", ForeColor = muted };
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
            Note();
            var card = new Panel { BackColor = DeskStyle.Navy, TabIndex = 2 };
            card.SetBounds(26, 179, 464, 122);
            Controls.Add(card);
            DeskStyle.TextAt(card, "Python 脚本", 15, 10, 236, 29, 12, Color.White, true);
            DeskStyle.TextAt(card, "自动改请求头、改响应或 Mock 接口。", 16, 45, 294, 25, 9.5F, Color.FromArgb(201,224,237), false);
            scriptState = DeskStyle.TextAt(card, "", 16, 79, 284, 28, 9.5F, DeskStyle.Mint, true);
            RefreshScripts();
            DeskStyle.ActionAt(card, "脚本管理", 312, 18, 134, 40, DeskStyle.Mint, DeskStyle.Navy, EditScripts);
            DeskStyle.ActionAt(card, "使用指南与示例", 312, 68, 134, 36, Color.FromArgb(38, 67, 94), Color.White,
                delegate { DeskStyle.ShowGuide(this); });
            var start = MakeButton("启动抓包", 346, 326, 144, 3, true);
            start.Click += delegate {
                string error;
                Choice = LaunchPorts.Choose(number.Text, out error);
                if (Choice == null) { Reject(error); return; }
                DialogResult = DialogResult.OK;
            };
            var cancel = MakeButton("取消", 236, 326, 98, 4, false);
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
