using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MitmDesk {
    internal sealed class EmulatorDialog : Form {
        readonly EmulatorOptions previous;
        readonly TextBox path = new TextBox { ReadOnly = true, BackColor = Color.White };
        readonly ComboBox instances = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly TextBox host = new TextBox();
        readonly Button browse, refresh, read, save;
        readonly Label status;
        bool busy, leaving;
        string selectedId;

        internal EmulatorOptions Choice { get; private set; }

        internal EmulatorDialog(EmulatorOptions previous) {
            this.previous = previous;
            SuspendLayout();
            Text = "MitmDesk  ·  雷电模拟器";
            ShowInTaskbar = ShowIcon = MaximizeBox = MinimizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9.5F);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.White;
            ClientSize = new Size(620, 482);

            var banner = new Panel { BackColor = DeskStyle.Navy };
            banner.SetBounds(0, 0, 620, 88);
            Controls.Add(banner);
            DeskStyle.TextAt(banner, "雷电模拟器  ·  同步抓包端口", 22, 8, 576, 38, 15, Color.White, true);
            DeskStyle.TextAt(banner, "抓包启动后临时使用 Android 全局代理。Wi-Fi 设置不变，退出程序时恢复原全局代理。",
                24, 46, 574, 28, 9.5F, DeskStyle.Mint, false);

            AddField("ADB 程序", path, 111);
            browse = DeskStyle.ActionAt(this, "选择 adb.exe", 464, 107, 132, 34, Color.White, DeskStyle.Teal, Browse);
            AddField("模拟器实例", instances, 165);
            refresh = DeskStyle.ActionAt(this, "刷新实例", 464, 161, 132, 34, DeskStyle.Paper, DeskStyle.Teal,
                delegate { RefreshDevices(path.Text); });
            AddField("电脑 IPv4", host, 219);
            read = DeskStyle.ActionAt(this, "读取 Wi-Fi 代理", 464, 215, 132, 34, DeskStyle.Paper, DeskStyle.Teal,
                delegate { ReadDevice(true); });
            DeskStyle.TextAt(this, "填写雷电 Wi-Fi 手动代理里原来能用的电脑 IP，不带端口。", 144, 249, 454, 26,
                9.5F, DeskStyle.Muted, false);

            var info = new Panel { BackColor = DeskStyle.Paper };
            info.SetBounds(24, 288, 572, 89);
            Controls.Add(info);
            status = DeskStyle.TextAt(info, "", 14, 5, 544, 46, 9.5F, DeskStyle.Teal, true);
            DeskStyle.TextAt(info, "在雷电设置中选择「ADB 调试 → 开启本地连接」，重启模拟器后刷新实例。",
                14, 51, 544, 28, 9.5F, DeskStyle.Muted, false);

            DeskStyle.TextAt(this, "若原来只设置了 Wi-Fi 代理，退出后会再次使用它。旧端口停用时可能断网。",
                24, 382, 570, 30, 9.5F, DeskStyle.Muted, false);
            CancelButton = DeskStyle.ActionAt(this, "取消", 342, 424, 102, 37, Color.White, DeskStyle.Muted,
                delegate { DialogResult = DialogResult.Cancel; });
            save = DeskStyle.ActionAt(this, "保存并启用", 456, 424, 140, 37, DeskStyle.Teal, Color.White, SaveChoice);
            AcceptButton = save;
            instances.SelectedIndexChanged += delegate { if (!busy) ReadDevice(false); };
            FormClosing += delegate { leaving = true; };
            Shown += delegate { RefreshDevices(previous == null ? "" : previous.Exe); };
            SetBusy(false);
            ResumeLayout(true);
        }

        void AddField(string title, Control control, int y) {
            DeskStyle.TextAt(this, title, 24, y - 4, 115, 34, 10, DeskStyle.Navy, true);
            control.AccessibleName = title;
            control.SetBounds(145, y, 307, 26);
            Controls.Add(control);
        }

        void SetBusy(bool value) {
            busy = value;
            browse.Enabled = refresh.Enabled = !busy;
            instances.Enabled = !busy && instances.Items.Count != 0;
            read.Enabled = !busy && instances.SelectedIndex >= 0;
            host.Enabled = save.Enabled = !busy && !string.IsNullOrEmpty(selectedId);
        }

        void Report(string message, bool error = false) {
            status.ForeColor = error ? Color.FromArgb(155, 61, 22) : DeskStyle.Teal;
            status.Text = message;
        }

        void Browse(object sender, EventArgs e) {
            using (var dialog = new OpenFileDialog { Title = "选择雷电安装目录或 Android SDK 中的 adb.exe",
                    Filter = "Android 调试桥 (adb.exe)|adb.exe", RestoreDirectory = true }) {
                if (dialog.ShowDialog(this) == DialogResult.OK) RefreshDevices(dialog.FileName);
            }
        }

        async void RefreshDevices(string exe) {
            if (busy || leaving) return;
            string wanted = instances.SelectedItem as string ?? (previous == null ? "" : previous.Serial);
            SetBusy(true);
            selectedId = null;
            host.Clear();
            instances.Items.Clear();
            path.Text = exe;
            Report("正在查找已连接的本机模拟器…");
            try {
                if (string.IsNullOrEmpty(exe)) exe = await Task.Run(() => AdbClient.Find());
                if (leaving || IsDisposed) return;
                path.Text = exe;
                if (string.IsNullOrEmpty(exe)) {
                    Report("未找到 adb.exe，请从雷电安装目录或 Android SDK 中选择。", true);
                    return;
                }
                var devices = await Task.Run(() => AdbClient.Devices(exe));
                if (leaving || IsDisposed) return;
                instances.Items.AddRange(devices);
                int index = Array.IndexOf(devices, wanted);
                if (string.IsNullOrEmpty(wanted) && devices.Length == 1) index = 0;
                if (devices.Length == 0) Report("未发现在线实例。请启动雷电，允许 USB 调试授权后刷新。", true);
                else if (index < 0) Report("请选择要同步端口的实例。只会修改所选实例的全局代理。");
                else instances.SelectedIndex = index;
            } catch (FileNotFoundException) {
                if (!leaving && !IsDisposed) Report("路径无效，请重新选择本机的 adb.exe。", true);
            } catch (Exception) {
                if (!leaving && !IsDisposed) Report("无法列出实例。请检查 adb.exe 路径和运行权限后刷新。", true);
            } finally {
                if (!leaving && !IsDisposed) SetBusy(false);
            }
            if (!leaving && !IsDisposed && instances.SelectedIndex >= 0) ReadDevice(false);
        }

        // Clear the previous suggestion before a selection changes. A serial can
        // be reused after a restart, so reuse an address only for the same ID.
        async void ReadDevice(bool reread) {
            if (busy || leaving || instances.SelectedIndex < 0) return;
            string exe = path.Text, serial = (string)instances.SelectedItem;
            string oldId = selectedId, oldHost = host.Text;
            selectedId = null;
            host.Clear();
            SetBusy(true);
            Report("正在确认实例并读取代理地址…");
            try {
                var client = await Task.Run(() => new AdbClient(exe, serial));
                if (leaving || IsDisposed) return;
                string id = await Task.Run(() => client.Identity());
                if (leaving || IsDisposed) return;
                selectedId = id;
                if (!reread && previous != null && previous.Serial == serial && previous.DeviceId == id &&
                        EmulatorOptions.IsIPv4(previous.Host)) {
                    host.Text = previous.Host;
                    Report("已填入此实例上次保存的 IP。电脑地址变更后可重新读取或手动修改。");
                    return;
                }
                if (reread && oldId == id) host.Text = oldHost;
                string suggestion = await Task.Run(() => client.SuggestHost());
                if (leaving || IsDisposed) return;
                if (EmulatorOptions.IsIPv4(suggestion)) {
                    host.Text = suggestion;
                    Report("已从所选实例的 Wi-Fi 代理读取电脑 IP。请确认地址后保存。");
                } else Report("实例已连接，未读到 Wi-Fi 代理。请手动填写或确认电脑 IP。");
            } catch (Exception) {
                if (!leaving && !IsDisposed) Report(selectedId == null
                    ? "无法确认实例身份，请确认雷电已启动并授权 ADB 后刷新。"
                    : "读取 Wi-Fi 代理失败，请手动填写电脑 IP。", true);
            } finally {
                if (!leaving && !IsDisposed) SetBusy(false);
            }
        }

        async void SaveChoice(object sender, EventArgs e) {
            if (busy || leaving || string.IsNullOrEmpty(selectedId)) return;
            string exe = path.Text, serial = (string)instances.SelectedItem, ip = host.Text.Trim();
            if (!EmulatorOptions.IsIPv4(ip)) {
                Report("请填写模拟器可访问的电脑 IPv4 地址，不含协议和端口。", true);
                host.Focus();
                host.SelectAll();
                return;
            }
            SetBusy(true);
            Report("正在核对实例和 ADB 授权…");
            try {
                var devices = await Task.Run(() => AdbClient.Devices(exe));
                if (leaving || IsDisposed) return;
                if (Array.IndexOf(devices, serial) < 0) throw new IOException();
                string id = await Task.Run(() => new AdbClient(exe, serial).Identity());
                if (leaving || IsDisposed) return;
                if (id != selectedId) {
                    selectedId = null;
                    host.Clear();
                    Report("实例身份已变更。请刷新实例并重新确认电脑 IP。", true);
                    return;
                }
                Choice = new EmulatorOptions(true, exe, serial, ip, id);
                DialogResult = DialogResult.OK;
            } catch (Exception) {
                if (!leaving && !IsDisposed) {
                    selectedId = null;
                    host.Clear();
                    Report("未能确认实例在线且已授权。请检查雷电连接并刷新实例。", true);
                }
            } finally {
                if (!leaving && !IsDisposed) SetBusy(false);
            }
        }
    }
}
