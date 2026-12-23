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

        internal static void ShowGuide(IWin32Window owner) {
            using (var guide = new ScriptGuide()) guide.ShowDialog(owner);
        }
    }

    internal sealed class ScriptGuide : Form {
        // Keep examples scoped to a reserved test host. No sample is loaded automatically.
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
        readonly TextBox code = new TextBox();
        readonly Button header, mock, copy;
        readonly Label effect;
        bool isMock;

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
            ClientSize = new Size(704, 498);
            DeskStyle.TextAt(this, "用 Python 控制请求与响应", 22, 12, 640, 36, 15, DeskStyle.Navy, true);
            DeskStyle.TextAt(this, "1   选一个示例，另存为 .py 文件。把示例域名和路径改为自己的测试接口。", 24, 55, 656, 23, 9.5F, DeskStyle.Muted, false);
            DeskStyle.TextAt(this, "2   在「脚本管理」中添加文件并勾选。启动前保存选择，运行中可选「保存并重启」。", 24, 80, 656, 23, 9.5F, DeskStyle.Muted, false);
            DeskStyle.TextAt(this, "3   发送一条新请求，在抓包页面查看请求头或响应。后续保存文件会自动重载。", 24, 105, 656, 23, 9.5F, DeskStyle.Muted, false);
            header = DeskStyle.ActionAt(this, "修改请求头", 24, 143, 132, 34, DeskStyle.Paper, DeskStyle.Teal, delegate { SelectExample(false); });
            mock = DeskStyle.ActionAt(this, "Mock 接口响应", 164, 143, 150, 34, DeskStyle.Paper, DeskStyle.Teal, delegate { SelectExample(true); });
            copy = DeskStyle.ActionAt(this, "复制代码", 436, 143, 106, 34, Color.White, DeskStyle.Teal, Copy);
            DeskStyle.ActionAt(this, "另存为 .py", 550, 143, 130, 34, Color.White, DeskStyle.Teal, Export);
            var pad = new Panel { BackColor = DeskStyle.Navy, Padding = new Padding(13, 9, 12, 8) };
            pad.SetBounds(24, 188, 656, 192);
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
            effect = DeskStyle.TextAt(this, "", 24, 385, 656, 34, 9.5F, DeskStyle.Teal, true);
            DeskStyle.TextAt(this, "只运行可信脚本。脚本报错时请查看 mitmweb 的事件日志。", 24, 438, 514, 36, 9F, DeskStyle.Muted, false);
            CancelButton = DeskStyle.ActionAt(this, "关闭指南", 568, 438, 112, 36, DeskStyle.Teal, Color.White, delegate { Close(); });
            SelectExample(false);
            ResumeLayout(true);
        }

        void SelectExample(bool useMock) {
            isMock = useMock;
            code.Text = (isMock ? MockExample : HeaderExample).Replace("\r\n", "\n").Replace("\n", "\r\n");
            header.BackColor = isMock ? DeskStyle.Paper : DeskStyle.Teal;
            header.ForeColor = isMock ? DeskStyle.Teal : Color.White;
            mock.BackColor = isMock ? DeskStyle.Teal : DeskStyle.Paper;
            mock.ForeColor = isMock ? Color.White : DeskStyle.Teal;
            copy.Text = "复制代码";
            effect.Text = isMock ? "命中指定域名与 /demo 路径时直接返回 200 和示例 JSON，请求不会发到服务器。"
                                 : "命中指定域名时写入 X-Demo-Route 请求头，覆盖已有的同名值。";
        }

        void Copy(object sender, EventArgs e) {
            try { Clipboard.SetText(code.Text); copy.Text = "已复制"; }
            catch (System.Runtime.InteropServices.ExternalException) {
                MessageBox.Show(this, "剪贴板暂不可用，请选中代码后手动复制。", "脚本使用指南");
            }
        }

        void Export(object sender, EventArgs e) {
            using (var save = new SaveFileDialog { FileName = isMock ? "mock_demo.py" : "request_header.py",
                Filter = "Python 脚本 (*.py)|*.py", DefaultExt = "py", RestoreDirectory = true,
                OverwritePrompt = true, Title = "保存示例脚本" }) {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                try {
                    File.WriteAllText(save.FileName, code.Text, new UTF8Encoding(false));
                    effect.Text = "已保存。请先修改测试域名，再到「脚本管理」中添加这个文件。";
                } catch (Exception ex) { MessageBox.Show(this, "保存失败。\n\n" + ex.Message, "脚本使用指南"); }
            }
        }
    }
}
