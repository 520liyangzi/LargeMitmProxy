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

        internal ScriptDialog(string settings, List<ScriptEntry> entries, bool running) {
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
            ClientSize = new Size(720, 434);
            MinimumSize = new Size(680, 410);
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            var heading = Caption("启动脚本", 20, 14, 220, 32, LeftTop);
            heading.Font = new Font(Font.FontFamily, 14F, FontStyle.Bold);
            Caption("只添加可信的 .py 文件。mitmweb 会按列表顺序执行勾选的脚本。", 22, 46, 640, 24, LeftTop);
            ButtonAt("添加脚本…", 22, 82, 114, LeftTop, false, Pick);
            remove = ButtonAt("移除", 144, 82, 72, LeftTop, false, RemoveSelected);
            up = ButtonAt("上移", 224, 82, 72, LeftTop, false, delegate { MoveSelected(-1); });
            down = ButtonAt("下移", 304, 82, 72, LeftTop, false, delegate { MoveSelected(1); });
            count.SetBounds(450, 82, 248, 32);
            count.TextAlign = ContentAlignment.MiddleRight;
            count.ForeColor = accent;
            count.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            Controls.Add(count);

            list.SetBounds(22, 124, 676, 166);
            list.Anchor = LeftTop | Footer;
            list.View = View.Details;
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
            empty.SetBounds(30, 164, 658, 96);
            empty.Anchor = LeftTop | Footer;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.Text = "点击“添加脚本…”选择文件，也可以把 .py 文件拖到这里。";
            empty.ForeColor = Color.SlateGray;
            Controls.Add(empty);
            empty.BringToFront();

            var bottom = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Caption("有勾选时，-s 列表替代 config.yaml 中的 scripts。全部取消勾选后恢复原配置。", 22, 296, 676, 26, bottom);
            var info = Caption(running ? "重启会清空当前抓包记录。想保留记录，可选“下次启动生效”。"
                                       : "保存后自动记住选择。下次双击可直接进入抓包页面。", 22, 324, 676, 28, bottom);
            info.ForeColor = running ? Color.FromArgb(152,80,21) : accent;
            var cancel = ButtonAt("取消", running ? 344 : 468, 376, 92, Footer, false, delegate { DialogResult = DialogResult.Cancel; });
            CancelButton = cancel;
            if (running) ButtonAt("下次启动生效", 446, 376, 122, Footer, false, delegate { Save(false); });
            ButtonAt(running ? "保存并重启" : "保存并启动", 578, 376, 120, Footer, true, delegate { Save(true); });

            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs e) {
                e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            DragDrop += delegate(object sender, DragEventArgs e) {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) AddFiles(files);
            };
            foreach (var entry in entries) AddRow(entry.FileName, entry.Enabled);
            Shown += delegate { FitColumns(); UpdateButtons(); };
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
            count.Text = n == 0 ? "沿用 mitmweb 原配置" : "已勾选 " + n + " / " + list.Items.Count;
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
