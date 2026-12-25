using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MitmDesk {
    internal sealed class ScriptDialog : Form {
        readonly string settings;
        readonly bool running;
        readonly ListView list = new ListView();
        readonly Label count = new Label();
        readonly Label empty = new Label();
        readonly Button up, down, remove;
        readonly Color ink = Color.FromArgb(21, 45, 71);
        readonly Color accent = Color.FromArgb(0, 100, 108);
        const AnchorStyles LeftTop = AnchorStyles.Left | AnchorStyles.Top;
        const AnchorStyles Footer = AnchorStyles.Bottom | AnchorStyles.Right;

        internal ScriptDialog(string settings, List<ScriptEntry> entries, bool running, bool beforePort = false, string addedFile = null) {
            this.settings = settings;
            this.running = running;
            SuspendLayout();
            Text = "MitmDesk  ·  脚本管理";
            ShowIcon = false;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            ForeColor = ink;
            Font = new Font("Microsoft YaHei UI", 9F);
            ClientSize = new Size(782, 500);
            MinimumSize = new Size(716, 462);
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            var banner = new Panel { BackColor = DeskStyle.Navy };
            banner.SetBounds(0, 0, ClientSize.Width, 86);
            banner.Anchor = LeftTop | AnchorStyles.Right;
            Controls.Add(banner);
            DeskStyle.TextAt(banner, "脚本管理", 22, 10, 360, 36, 15, Color.White, true);
            DeskStyle.TextAt(banner, "最常用的是服务隔离。打开指南，填工号即可生成隔离脚本。", 24, 46, 495, 28, 9.5F, Color.FromArgb(201, 224, 237), false);
            var help = DeskStyle.ActionAt(banner, "使用指南与示例", 600, 24, 158, 38, DeskStyle.Mint, DeskStyle.Navy,
                delegate {
                    string file = DeskStyle.ShowGuide(this);
                    if (file != null) AddFiles(new[] { file });
                });
            help.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            ButtonAt("＋ 添加脚本", 24, 103, 134, LeftTop, true, Pick);
            up = ButtonAt("上移", 168, 103, 74, LeftTop, false, delegate { MoveSelected(-1); });
            down = ButtonAt("下移", 250, 103, 74, LeftTop, false, delegate { MoveSelected(1); });
            remove = ButtonAt("移除", 332, 103, 74, LeftTop, false, RemoveSelected);
            count.SetBounds(462, 103, 296, 34);
            count.Font = new Font(Font.FontFamily, 9.5F, FontStyle.Bold);
            count.TextAlign = ContentAlignment.MiddleRight;
            count.ForeColor = accent;
            count.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            Controls.Add(count);

            list.SetBounds(24, 151, 734, 180);
            list.Anchor = LeftTop | Footer;
            list.View = View.Details;
            list.Font = new Font(Font.FontFamily, 10F);
            list.BorderStyle = BorderStyle.FixedSingle;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.CheckBoxes = true;
            list.FullRowSelect = true;
            list.ShowItemToolTips = true;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.Columns.Add("启用 / 文件名", 195);
            list.Columns.Add("所在目录", 450);
            list.Resize += delegate { FitColumns(); };
            list.SelectedIndexChanged += delegate { UpdateButtons(); };
            list.ItemChecked += delegate { UpdateButtons(); };
            list.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Delete) { e.Handled = true; RemoveSelected(sender, e); }
            };
            Controls.Add(list);
            empty.SetBounds(26, 186, 730, 142);
            empty.Anchor = LeftTop | Footer;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.Font = new Font(Font.FontFamily, 10F, FontStyle.Bold);
            empty.Text = "点击这里选择 .py 文件，或将文件拖入列表\n\n服务隔离？点右上角「使用指南与示例」，填工号后点「保存并添加」。";
            empty.ForeColor = DeskStyle.Teal;
            empty.BackColor = DeskStyle.Paper;
            empty.Cursor = Cursors.Hand;
            empty.Click += Pick;
            Controls.Add(empty);
            empty.BringToFront();

            var bottom = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Caption("仅添加可信脚本。勾选后从上到下运行，编辑已加载的 .py 文件并保存即可自动重载。", 24, 343, 734, 23, bottom);
            Caption("勾选的列表会替代 config.yaml 中的 scripts。全部取消勾选并重启可恢复原配置。", 24, 368, 734, 23, bottom).ForeColor = DeskStyle.Muted;
            var info = Caption(running ? "重启会清空未保存的抓包记录。想保留记录，请选“下次启动生效”。"
                                       : "程序会记住你的选择。移除列表项不会删除原文件。", 24, 393, 734, 24, bottom);
            info.ForeColor = running ? Color.FromArgb(152,80,21) : accent;
            var cancel = ButtonAt("取消", running ? 332 : 514, 442, 94, Footer, false, delegate { DialogResult = DialogResult.Cancel; });
            CancelButton = cancel;
            if (running) ButtonAt("下次启动生效", 436, 442, 172, Footer, false, delegate { Save(false); });
            ButtonAt(running ? "保存并重启" : beforePort ? "保存选择" : "保存并启动", 618, 442, 140, Footer, true, delegate { Save(true); });

            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs e) {
                e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            DragDrop += delegate(object sender, DragEventArgs e) {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) AddFiles(files);
            };
            foreach (var entry in entries) AddRow(entry.FileName, entry.Enabled);
            Shown += delegate {
                FitColumns();
                if (addedFile != null) AddFiles(new[] { addedFile });
                UpdateButtons();
            };
            ResumeLayout(true);
            UpdateButtons();
        }

        Label Caption(string text, int x, int y, int w, int h, AnchorStyles anchor) {
            var label = new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft, Anchor = anchor };
            label.SetBounds(x,y,w,h);
            Controls.Add(label);
            return label;
        }

        Button ButtonAt(string text, int x, int y, int width, AnchorStyles anchor, bool primary, EventHandler handler) {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Anchor = anchor,
                BackColor = primary ? accent : Color.White, ForeColor = primary ? Color.White : ink,
                Cursor = Cursors.Hand };
            if (primary) b.Font = new Font(Font.FontFamily, 9.5F, FontStyle.Bold);
            b.FlatAppearance.BorderColor = primary ? accent : Color.FromArgb(198,209,218);
            b.SetBounds(x,y,width,34);
            b.Click += handler;
            Controls.Add(b);
            return b;
        }

        void FitColumns() {
            int width = Math.Max(360, list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
            list.Columns[0].Width = width / 3;
            list.Columns[1].Width = width - list.Columns[0].Width;
        }

        void UpdateButtons() {
            int idx = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : -1;
            remove.Enabled = idx >= 0;
            up.Enabled = idx > 0;
            down.Enabled = idx >= 0 && idx + 1 < list.Items.Count;
            int n = 0;
            foreach (ListViewItem item in list.Items) if (item.Checked) n++;
            count.Text = n == 0 ? "未勾选 · 沿用 mitmweb 配置" : "已勾选 " + n + " / " + list.Items.Count + " 个脚本";
            empty.Visible = list.Items.Count == 0;
        }

        void Pick(object sender, EventArgs e) {
            using (var picker = new OpenFileDialog {
                Filter = "Python 脚本 (*.py)|*.py", Multiselect = true, CheckFileExists = true,
                Title = "选择 mitmweb 启动脚本", RestoreDirectory = true
            }) {
                if (picker.ShowDialog(this) == DialogResult.OK) AddFiles(picker.FileNames);
            }
        }

        void AddRow(string file, bool enabled) {
            var item = new ListViewItem(Path.GetFileName(file)) { Tag = file, ToolTipText = file };
            item.SubItems.Add(Path.GetDirectoryName(file));
            if (!File.Exists(file)) {
                item.ForeColor = Color.Firebrick;
                item.Text = "找不到 · " + item.Text;
            }
            list.Items.Add(item);
            item.Checked = enabled;
        }

        void AddFiles(string[] files) {
            foreach (var file in files) {
                if (!ScriptSet.IsScript(file) || !File.Exists(file)) {
                    MessageBox.Show(this, "请选择存在的 .py 文件。", "脚本管理");
                    continue;
                }
                ListViewItem match = null;
                foreach (ListViewItem row in list.Items)
                    if (string.Equals(file, (string)row.Tag, StringComparison.OrdinalIgnoreCase)) match = row;
                if (match != null) match.Checked = true;
                else { AddRow(file, true); match = list.Items[list.Items.Count-1]; }
                match.Selected = true;
                match.EnsureVisible();
            }
            UpdateButtons();
        }

        void RemoveSelected(object sender, EventArgs e) {
            if (list.SelectedItems.Count == 0) return;
            list.Items.Remove(list.SelectedItems[0]);
            UpdateButtons();
        }

        void MoveSelected(int step) {
            if (list.SelectedItems.Count == 0) return;
            var item = list.SelectedItems[0];
            int target = item.Index + step;
            if (target < 0 || target >= list.Items.Count) return;
            bool check = item.Checked;
            list.Items.Remove(item);
            list.Items.Insert(target, item);
            item.Checked = check;
            item.Selected = true;
            item.EnsureVisible();
            UpdateButtons();
        }

        void Save(bool apply) {
            try {
                var entries = new List<ScriptEntry>();
                foreach (ListViewItem row in list.Items) entries.Add(new ScriptEntry((string)row.Tag, row.Checked));
                string missing = ScriptSet.Missing(entries);
                if (missing != null) {
                    MessageBox.Show(this, "找不到脚本，请取消勾选、移除或重新选择。\n\n" + missing,
                                    "脚本管理", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (running && apply && MessageBox.Show(this,
                    "重启会停止当前代理并清空未保存的抓包记录。现在重启吗？", "应用脚本",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                ScriptSet.Save(settings, entries);
                DialogResult = apply ? DialogResult.OK : DialogResult.Yes;
            } catch (Exception ex) {
                MessageBox.Show(this, "脚本列表保存失败。\n\n" + ex.Message, "脚本管理",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
