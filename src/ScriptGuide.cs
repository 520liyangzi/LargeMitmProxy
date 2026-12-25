using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace MitmDesk {
    internal static class DeskStyle {
        internal static readonly Color Navy = Color.FromArgb(19, 43, 68);
        internal static readonly Color Teal = Color.FromArgb(0, 109, 105);
        internal static readonly Color Mint = Color.FromArgb(102, 235, 208);
        internal static readonly Color Paper = Color.FromArgb(237, 249, 247);
        internal static readonly Color Muted = Color.FromArgb(71, 94, 117);
        internal static Label TextAt(Control owner, string text, int x, int y, int w, int h,
                                     float size, Color color, bool strong) {
            var label = new Label { Text = text, UseMnemonic = false, AutoEllipsis = true,
                ForeColor = color, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", size, strong ? FontStyle.Bold : FontStyle.Regular) };
            label.SetBounds(x, y, w, h);
            owner.Controls.Add(label);
            return label;
        }

        internal static Button ActionAt(Control owner, string text, int x, int y, int w, int h,
                                       Color back, Color fore, EventHandler click) {
            var button = new Button { Text = text, FlatStyle = FlatStyle.Flat,
                BackColor = back, ForeColor = fore, Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold) };
            button.FlatAppearance.BorderSize = back == Color.White ? 1 : 0;
            button.FlatAppearance.BorderColor = Color.FromArgb(185, 205, 217);
            button.SetBounds(x, y, w, h);
            button.Click += click;
            owner.Controls.Add(button);
            return button;
        }

        internal static string ShowGuide(IWin32Window owner) {
            using (var guide = new ScriptGuide())
                return guide.ShowDialog(owner) == DialogResult.OK ? guide.AddedFile : null;
        }
    }

    internal sealed class ScriptGuide : Form {
        // Generic examples use a reserved test host until the user edits them.
        const string HeaderExample = @"from mitmproxy import http

def request(flow: http.HTTPFlow) -> None:
    if flow.request.host == ""api.example.test"":
        flow.request.headers[""X-Demo-Route""] = ""test""
";
        const string MockExample = @"from mitmproxy import http

def request(flow: http.HTTPFlow) -> None:
    req = flow.request
    if req.host == ""api.example.test"" and req.path == ""/demo"":
        flow.response = http.Response.make(
            200, b'{""ok"":true}', {""Content-Type"": ""application/json""}
        )
";
        enum Example { Isolation, Header, Mock }
        readonly TextBox code = new TextBox();
        readonly TextBox employee = new TextBox { MaxLength = 64, AccessibleName = "自己的工号" };
        readonly TextBox domain = new TextBox { MaxLength = 253, AccessibleName = "测试域名（选填）" };
        readonly Button isolation, header, mock, copy, export, add;
        readonly Label description, effect, steps;
        readonly Panel inputs;
        Example selected;
        internal string AddedFile { get; private set; }

        internal ScriptGuide() {
            SuspendLayout();
            Text = "MitmDesk  ·  脚本使用指南";
            ShowInTaskbar = ShowIcon = MaximizeBox = MinimizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9.5F);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.White;
            ClientSize = new Size(744, 510);
            isolation = Tab("服务隔离 · 常用", 24, 148, Example.Isolation);
            header = Tab("修改请求头", 180, 119, Example.Header);
            mock = Tab("Mock 接口响应", 307, 145, Example.Mock);
            copy = DeskStyle.ActionAt(this, "复制代码", 494, 18, 102, 36, Color.White, DeskStyle.Teal, Copy);
            export = DeskStyle.ActionAt(this, "另存为 .py", 604, 18, 116, 36, Color.White, DeskStyle.Teal,
                delegate { Export(false); });
            description = DeskStyle.TextAt(this, "", 24, 64, 696, 54, 10.5F, DeskStyle.Navy, true);
            inputs = new Panel { BackColor = DeskStyle.Paper };
            inputs.SetBounds(24, 127, 696, 54);
            Controls.Add(inputs);
            DeskStyle.TextAt(inputs, "我的工号", 13, 9, 78, 36, 9.5F, DeskStyle.Teal, true);
            employee.SetBounds(95, 14, 170, 28);
            DeskStyle.TextAt(inputs, "测试域名（选填）", 288, 9, 136, 36, 9.5F, DeskStyle.Teal, true);
            domain.SetBounds(427, 14, 255, 28);
            inputs.Controls.AddRange(new Control[] { employee, domain });
            employee.TextChanged += delegate { PreviewIsolation(); };
            domain.TextChanged += delegate { PreviewIsolation(); };
            steps = DeskStyle.TextAt(this, "", 24, 124, 696, 59, 9.5F, DeskStyle.Muted, false);
            effect = DeskStyle.TextAt(this, "", 24, 184, 696, 32, 9.5F, DeskStyle.Teal, false);
            var pad = new Panel { BackColor = DeskStyle.Navy, Padding = new Padding(13, 9, 12, 8) };
            pad.SetBounds(24, 222, 696, 204);
            code.Multiline = true;
            code.ReadOnly = true;
            code.WordWrap = false;
            code.ScrollBars = ScrollBars.Both;
            code.BorderStyle = BorderStyle.None;
            code.BackColor = DeskStyle.Navy;
            code.ForeColor = Color.FromArgb(209, 246, 240);
            code.Font = new Font("Consolas", 10F);
            code.Dock = DockStyle.Fill;
            pad.Controls.Add(code);
            Controls.Add(pad);
            DeskStyle.TextAt(this, "请只运行可信脚本。保存选择后，发一条新请求检查结果。", 24, 445, 422, 42, 9F, DeskStyle.Muted, false);
            CancelButton = DeskStyle.ActionAt(this, "关闭指南", 455, 446, 109, 38, Color.White, DeskStyle.Teal,
                delegate { DialogResult = DialogResult.Cancel; });
            add = DeskStyle.ActionAt(this, "保存并添加", 574, 446, 146, 38, DeskStyle.Teal, Color.White,
                delegate { Export(true); });
            SelectExample(Example.Isolation);
            Shown += delegate { employee.Focus(); };
            ResumeLayout(true);
        }

        Button Tab(string text, int x, int width, Example target) {
            return DeskStyle.ActionAt(this, text, x, 18, width, 36, DeskStyle.Paper, DeskStyle.Teal,
                delegate { SelectExample(target); });
        }

        static void Highlight(Button button, bool on) {
            button.BackColor = on ? DeskStyle.Teal : DeskStyle.Paper;
            button.ForeColor = on ? Color.White : DeskStyle.Teal;
        }

        void SelectExample(Example example) {
            selected = example;
            bool isolate = selected == Example.Isolation;
            bool isMock = selected == Example.Mock;
            Highlight(isolation, isolate);
            Highlight(header, selected == Example.Header);
            Highlight(mock, isMock);
            inputs.Visible = isolate;
            steps.Visible = !isolate;
            if (isolate) {
                description.Text = "最常用的场景是服务隔离。给请求加上 x-router-isolate 请求头，值填自己的工号。\n支持该规则的网关会把请求转到你的服务实例，实现接口隔离。";
                PreviewIsolation();
                if (Visible) employee.Focus();
            } else {
                description.Text = isMock
                    ? "Mock 接口响应\n命中指定域名和 /demo 路径时直接返回 200 和示例 JSON，不请求服务器。"
                    : "修改请求头\n命中指定域名时写入 X-Demo-Route 请求头，覆盖已有的同名值。";
                steps.Text = "把示例保存为 .py 文件，用编辑器将 api.example.test 和路径改为自己的测试接口。\n在「脚本管理」勾选并保存。运行中可选「保存并重启」，之后编辑文件会自动重载。";
                Preview(isMock ? MockExample : HeaderExample, true, "可复制代码、单独导出，或点「保存并添加」将文件加入脚本列表。", false);
            }
        }

        void PreviewIsolation() {
            if (selected != Example.Isolation) return;
            bool all = string.IsNullOrWhiteSpace(domain.Text);
            string scope = all ? "未填测试域名，所有经过代理的请求都会携带工号，请仅在受控测试环境使用。"
                : "仅对填写的主机生效。保存并添加后，在脚本管理里确认勾选并保存。";
            if (string.IsNullOrWhiteSpace(employee.Text)) {
                Preview(IsolationScript.Preview, false, "请先填写工号。测试域名留空时，所有经过代理的请求都会携带工号。", true);
                return;
            }
            try { Preview(IsolationScript.Create(employee.Text, domain.Text), true, scope, all); }
            catch (ArgumentException ex) { Preview(IsolationScript.Preview, false, ex.Message, true); }
        }

        void Preview(string script, bool valid, string note, bool warn) {
            copy.Enabled = export.Enabled = add.Enabled = valid;
            copy.Text = "复制代码";
            code.Text = script.Replace("\r\n", "\n").Replace("\n", "\r\n");
            effect.Text = note;
            effect.ForeColor = warn ? Color.FromArgb(151, 75, 12) : DeskStyle.Teal;
        }

        void Copy(object sender, EventArgs e) {
            try { Clipboard.SetText(code.Text); copy.Text = "已复制"; }
            catch (System.Runtime.InteropServices.ExternalException) {
                MessageBox.Show(this, "剪贴板暂不可用，请选中代码后手动复制。", "脚本使用指南");
            }
        }

        void Export(bool addToList) {
            if (!export.Enabled) return;
            string name = selected == Example.Isolation ? "service_isolation.py" :
                selected == Example.Mock ? "mock_demo.py" : "request_header.py";
            using (var save = new SaveFileDialog { FileName = name,
                Filter = "Python 脚本 (*.py)|*.py", DefaultExt = "py", RestoreDirectory = true,
                OverwritePrompt = true, Title = addToList ? "保存并添加到脚本管理" : "保存示例脚本" }) {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                if (!ScriptSet.IsScript(save.FileName)) {
                    MessageBox.Show(this, "请使用 .py 文件名。", "脚本使用指南");
                    return;
                }
                try {
                    File.WriteAllText(save.FileName, code.Text, new UTF8Encoding(false));
                    if (addToList) {
                        AddedFile = save.FileName;
                        DialogResult = DialogResult.OK;
                    } else {
                        MessageBox.Show(this, "文件已保存。如需启用，请在「脚本管理」中添加并勾选。", "脚本使用指南");
                    }
                } catch (Exception ex) { MessageBox.Show(this, "保存失败。\n\n" + ex.Message, "脚本使用指南"); }
            }
        }
    }
}
