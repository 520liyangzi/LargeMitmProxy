using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Configuration;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("MitmDesk")]
[assembly: AssemblyProduct("MitmDesk")]
[assembly: AssemblyDescription("Independent Windows desktop window for an installed mitmweb")]
[assembly: AssemblyVersion("1.6.0.0")]

namespace MitmDesk {
    internal static class Program {
        internal static readonly string Data = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MitmDesk");

        [STAThread]
        static void Main() {
            try {
                bool first;
                using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset,
                            @"Local\MitmDesk_2088E7B8_1", out first)) {
                    if (!first) { wake.Set(); return; }
                    PortableBundle.Register();
                    Directory.CreateDirectory(Data);
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Run(wake, PortableBundle.PrepareNative(Data));
                }
            } catch (Exception ex) {
                MessageBox.Show("启动失败，请检查用户目录的写入权限及 EXE 是否完整。\n\n" +
                    ex.Message + "\n" + ex.GetType().Name + "  (0x" + ex.HResult.ToString("X8") + ")",
                    "MitmDesk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Do not JIT code referencing WebView2 until its resolver is registered.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Run(EventWaitHandle wake, string loaderDirectory) {
            // Capture launch modifiers before users release them in the port picker.
            Keys modifiers = Control.ModifierKeys;
            CoreWebView2Environment.SetLoaderDllFolderPath(loaderDirectory);
            // A fresh launch always asks for a port. Only an in-process script
            // restart reuses the selection without reopening the port picker.
            do {
                var policy = new TrayPolicy();
                LaunchPorts ports;
                using (var dialog = new PortDialog(wake)) {
                    if (dialog.ShowDialog() != DialogResult.OK) return;
                    ports = dialog.Choice;
                    if (dialog.ScriptsEdited) modifiers &= ~Keys.Control;
                }
                bool restart, reopen;
                do {
                    using (var session = new NativeSession())
                    using (var form = new DeskForm(session, wake, ports, policy, modifiers)) {
                        modifiers = Keys.None;
                        Application.Run(form);
                        restart = form.RestartRequested;
                        reopen = !restart && form.CanReopen && wake.WaitOne(0);
                    }
                } while (restart);
                if (!reopen) return;
            } while (true);
        }

        static bool ValidExe(string path) {
            return !string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path) &&
                string.Equals(Path.GetFileName(path), "mitmweb.exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(path);
        }

        internal static string FindMitmweb(Form parent, bool choose) {
            var saved = Path.Combine(Data, "mitmweb-path.txt");
            if (!choose) {
                if (File.Exists(saved)) {
                    var old = File.ReadAllText(saved).Trim();
                    if (ValidExe(old)) return old;
                }
                foreach (string part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) {
                    try {
                        var dir = Environment.ExpandEnvironmentVariables(part.Trim().Trim('"'));
                        if (dir.Length < 3 || dir[1] != ':' || dir[2] != '\\') continue;
                        var path = Path.Combine(dir, "mitmweb.exe");
                        if (ValidExe(path)) return path;
                    } catch (ArgumentException) {}
                }
                foreach (var root in new [] { Environment.SpecialFolder.ProgramFiles,
                          Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData }) {
                    var dir = Environment.GetFolderPath(root);
                    if (dir.Length == 0) continue;
                    foreach (var sub in new [] { @"mitmproxy\bin", "mitmproxy", @"Programs\mitmproxy\bin" }) {
                        var path = Path.Combine(dir, sub, "mitmweb.exe");
                        if (ValidExe(path)) return path;
                    }
                }
            }
            using (var pick = new OpenFileDialog()) {
                pick.Title = "选择你原来使用的 mitmweb.exe（仅需选择一次）";
                pick.Filter = "mitmweb.exe|mitmweb.exe";
                pick.CheckFileExists = true;
                pick.RestoreDirectory = true;
                while (pick.ShowDialog(parent) == DialogResult.OK) {
                    if (ValidExe(pick.FileName)) {
                        File.WriteAllText(saved, pick.FileName);
                        return pick.FileName;
                    }
                    MessageBox.Show(parent, "请选择 mitmweb.exe。", "MitmDesk");
                }
            }
            return null;
        }
    }

    internal sealed class DeskForm : Form {
        readonly NativeSession session;
        readonly EventWaitHandle wake;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly WebView2 web = new WebView2();
        readonly Label status = new Label();
        readonly Button scriptsButton;
        readonly Label scriptSummary;
        readonly bool pick, chooseScripts;
        readonly LaunchPorts ports;
        readonly TrayPolicy trayPolicy;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
        bool exitRequested;
        const int ExitCommand = 0x2150;
        string Caption { get { return "MitmDesk  ·  代理端口 " + ports.Proxy; } }
        readonly string scriptSettings = Path.Combine(Program.Data, "scripts-v1.txt");
        bool editing, menuRequested, resetList;
        const int ScriptCommand = 0x2140;
        public bool RestartRequested { get; private set; }
        readonly Stopwatch clock = new Stopwatch();
        bool started, closing, done, failed, loaded, wasMaximized;
        public bool CanReopen { get { return loaded && !failed; } }
        Uri home;
        string lastScreen = "";
        readonly string layoutFile = Path.Combine(Program.Data, "window.txt");

        internal DeskForm(NativeSession session, EventWaitHandle wake, LaunchPorts ports, TrayPolicy policy, Keys modifiers) {
            this.ports = ports;
            trayPolicy = policy;
            pick = (modifiers & Keys.Shift) != 0;
            chooseScripts = (modifiers & Keys.Control) != 0;
            this.session = session;
            this.wake = wake;
            Text = Caption;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96,96);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(1400, (int)(area.Width * 0.90)), Math.Min(900, (int)(area.Height * 0.90)));
            MinimumSize = new Size(600, 400);
            RestorePosition();

            web.Dock = DockStyle.Fill;
            web.CreationProperties = new CoreWebView2CreationProperties {
                UserDataFolder = Path.Combine(Program.Data, "WebView2"),
                IsInPrivateModeEnabled = true
            };
            web.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyData == (Keys.Control | Keys.Shift | Keys.S)) {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    QueueScriptMenu();
                }
            };
            Controls.Add(web);
            status.Dock = DockStyle.Fill;
            status.Text = "正在启动 mitmweb…";
            status.Font = new Font("Microsoft YaHei UI", 12f);
            status.ForeColor = Color.FromArgb(31, 66, 92);
            status.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(status);
            status.BringToFront();
            // Keep a single slim toolbar outside the native mitmweb page.
            var toolbar = new Panel { BackColor = DeskStyle.Navy, Size = new Size(ClientSize.Width, 48), Dock = DockStyle.Top };
            scriptsButton = DeskStyle.ActionAt(toolbar, "脚本管理", 13, 7, 114, 34, DeskStyle.Mint, DeskStyle.Navy,
                delegate { QueueScriptMenu(); });
            scriptsButton.Enabled = false;
            scriptSummary = DeskStyle.TextAt(toolbar, "正在启动…", 142, 6, toolbar.Width - 294, 36, 9.5F, Color.White, false);
            scriptSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var guide = DeskStyle.ActionAt(toolbar, "使用指南与示例", toolbar.Width - 144, 7, 131, 34,
                Color.FromArgb(38,67,94), Color.White, delegate {
                    if (!loaded || editing || closing || failed) return;
                    editing = true;
                    string file;
                    try { file = DeskStyle.ShowGuide(this); } finally { editing = false; }
                    if (file != null) QueueScriptMenu(file);
                });
            guide.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Controls.Add(toolbar);
            timer.Interval = 100;
            timer.Tick += OnTimer;
            Shown += StartDesk;
            FormClosing += CloseDesk;
            Resize += delegate {
                if (WindowState != FormWindowState.Minimized) wasMaximized = WindowState == FormWindowState.Maximized;
            };
            tray.Icon = Icon ?? SystemIcons.Application;
            tray.Text = "MitmDesk · 正在启动 · 端口 " + ports.Proxy;
            trayMenu.Items.Add("显示主窗口", null, delegate { RestoreDesk(); });
            trayMenu.Items.Add("脚本管理…", null, delegate {
                if (!closing && !failed && !editing) { RestoreDesk(); QueueScriptMenu(); }
            });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出 MitmDesk", null, delegate { BeginInvoke(new Action(ExitDesk)); });
            trayMenu.Opening += delegate(object s, CancelEventArgs e) {
                e.Cancel = editing || closing || failed;
            };
            tray.ContextMenuStrip = trayMenu;
            tray.MouseDoubleClick += delegate(object s, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) RestoreDesk();
            };
            tray.BalloonTipClicked += delegate { RestoreDesk(); };
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                timer.Dispose();
                tray.Dispose();
                trayMenu.Dispose();
            }
            base.Dispose(disposing);
        }

        void RestoreDesk() {
            if (closing || editing || failed || IsDisposed) return;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = wasMaximized ? FormWindowState.Maximized : FormWindowState.Normal;
            Activate();
            BringToFront();
            if (loaded && !web.IsDisposed && !failed) web.Focus();
            RefreshTray();
        }

        void RefreshTray() {
            tray.Text = "MitmDesk · 端口 " + ports.Proxy + (Visible ? " · 双击显示主窗口" : " · 后台运行，双击恢复");
        }

        void ExitDesk() {
            if (closing || editing || failed || IsDisposed) return;
            exitRequested = true;
            Close();
        }

        void ToTray(bool notify) {
            SavePosition();
            Hide();
            RefreshTray();
            if (!notify) return;
            try {
                tray.ShowBalloonTip(5000, "MitmDesk 已收起到系统托盘",
                    "端口 " + ports.Proxy + " 的代理将在后台继续运行。双击图标恢复窗口，右键选择“退出 MitmDesk”停止代理。",
                    ToolTipIcon.Info);
            } catch (Win32Exception) { /* Notifications may be unavailable. */ }
        }

        [DllImport("user32.dll")] static extern IntPtr GetSystemMenu(IntPtr window, bool revert);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string caption);

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            var menu = GetSystemMenu(Handle, false);
            if (menu == IntPtr.Zero) return;
            AppendMenu(menu, 0x800, UIntPtr.Zero, null);
            AppendMenu(menu, 0, new UIntPtr(ScriptCommand), "脚本管理(&S)…\tCtrl+Shift+S");
            AppendMenu(menu, 0, new UIntPtr(ExitCommand), "退出 MitmDesk(&X)");
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x0112 && (m.WParam.ToInt64() & 0xfff0) == ScriptCommand) {
                QueueScriptMenu();
                return;
            }
            if (m.Msg == 0x0112 && (m.WParam.ToInt64() & 0xfff0) == ExitCommand) {
                BeginInvoke(new Action(ExitDesk));
                return;
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
            if (keyData == (Keys.Control | Keys.Shift | Keys.S)) {
                QueueScriptMenu();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void QueueScriptMenu(string addedFile = null) {
            if (menuRequested || editing || !started || closing || failed || !loaded) return;
            menuRequested = true;
            // WebView2 blocks the browser process in the accelerator handler.
            // Defer the modal dialog until the current key event has returned.
            BeginInvoke(new Action(delegate {
                menuRequested = false;
                if (editing || closing || failed || !loaded) return;
                editing = true;
                try {
                    var items = ReadScripts();
                    using (var dialog = new ScriptDialog(scriptSettings, items, true, addedFile: addedFile)) {
                        var result = dialog.ShowDialog(this);
                        if (result == DialogResult.OK) {
                            RestartRequested = true;
                            Close();
                        } else if (result == DialogResult.Yes) {
                            Text = Caption + "  ·  脚本更改将在下次启动时生效";
                            scriptSummary.Text = "当前脚本保持不变  ·  新列表下次启动生效";
                        }
                    }
                } catch (OperationCanceledException) {
                    return;
                } catch (Exception ex) {
                    MessageBox.Show(this, "无法打开脚本设置。\n\n" + ex.Message, "MitmDesk");
                } finally { editing = false; }
            }));
        }

        List<ScriptEntry> ReadScripts() {
            try {
                return ScriptSet.Load(scriptSettings);
            } catch (InvalidDataException) {
                if (MessageBox.Show(this, "脚本列表格式有误。是否从空列表重新设置？\n\n" + scriptSettings,
                    "脚本管理", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    throw new OperationCanceledException();
                resetList = true;
                return new List<ScriptEntry>();
            }
        }

        string[] StartupScripts() {
            var entries = ReadScripts();
            if (chooseScripts || resetList || ScriptSet.Missing(entries) != null) {
                using (var dialog = new ScriptDialog(scriptSettings, entries, false)) {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return null;
                }
                entries = ScriptSet.Load(scriptSettings);
            }
            string[] paths = ScriptSet.Active(entries);
            string description = paths.Length == 0 ? "" : (paths.Length == 1 ?
                "  ·  -s " + Path.GetFileName(paths[0]) : "  ·  -s × " + paths.Length);
            Text = Caption + description;
            scriptSummary.Text = paths.Length == 0 ? "服务隔离、Mock 接口  ·  Ctrl+Shift+S"
                : "启动脚本 " + paths.Length + " 个  ·  " + Path.GetFileName(paths[0]) + (paths.Length > 1 ? " 等" : "");
            return paths;
        }

        void RestorePosition() {
            try {
                if (!File.Exists(layoutFile)) return;
                int[] v = Array.ConvertAll(File.ReadAllText(layoutFile).Trim().Split(','), int.Parse);
                if (v.Length != 5 || v[2] < 600 || v[3] < 400) return;
                var rect = new Rectangle(v[0], v[1], v[2], v[3]);
                var screen = Screen.FromRectangle(rect).WorkingArea;
                if (!screen.Contains(new Point(rect.X+40, rect.Y+15))) return;
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(rect.Location, new Size(Math.Min(rect.Width, screen.Width), Math.Min(rect.Height, screen.Height)));
                if (v[4] != 0) WindowState = FormWindowState.Maximized;
            } catch (Exception) { /* Layout is optional. */ }
        }

        void SavePosition() {
            try {
                var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                File.WriteAllText(layoutFile, string.Join(",", new [] { r.X, r.Y, r.Width, r.Height, wasMaximized ? 1 : 0 }));
            } catch (Exception) { /* An unwritable layout must not delay shutdown. */ }
        }

        async void StartDesk(object sender, EventArgs args) {
            try {
                string exe = Program.FindMitmweb(this, pick);
                if (exe == null) { Close(); return; }
                var wd = Environment.ExpandEnvironmentVariables(ConfigurationManager.AppSettings["workingDirectory"] ??
                    PortableBundle.DefaultSetting("workingDirectory"));
                if (!Path.IsPathRooted(wd) || !Directory.Exists(wd)) {
                    Fail("找不到工作目录，请检查用户目录或自定义配置中的 workingDirectory。"); return;
                }
                bool insecure;
                if (!bool.TryParse(ConfigurationManager.AppSettings["sslInsecure"] ?? PortableBundle.DefaultSetting("sslInsecure"), out insecure)) {
                    Fail("请将 MitmDesk.exe.config 中的 sslInsecure 设置为 true 或 false。"); return;
                }
                CoreWebView2Environment.GetAvailableBrowserVersionString();
                string[] scripts = StartupScripts();
                if (scripts == null) { Close(); return; }
                session.Start(exe, wd, insecure, ports, scripts);
                started = true;
                tray.Visible = true;
                clock.Start();
                timer.Start();
                await web.EnsureCoreWebView2Async();
                if (closing || failed) return;
                var core = web.CoreWebView2;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) {
                    e.Handled = true;
                    if (!e.IsUserInitiated || closing) return;
                    var target = e.Uri;
                    if (SessionInfo.SameOrigin(home, target)) {
                        // Content downloads issued through window.open share this session's cookie.
                        BeginInvoke(new Action(() => { if (!closing && !failed) core.Navigate(target); }));
                    } else OpenExternal(target);
                };
                core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) {
                    if (e.Uri == "about:blank" || SessionInfo.SameOrigin(home, e.Uri)) return;
                    e.Cancel = true;
                    if (e.IsUserInitiated && !closing) OpenExternal(e.Uri);
                };
                core.NavigationCompleted += delegate(object s, CoreWebView2NavigationCompletedEventArgs e) {
                    if (closing || failed || home == null || loaded) return;
                    // A configured web_password presents its login form with HTTP 403.
                    if ((e.IsSuccess || e.HttpStatusCode == 403) && SessionInfo.SameOrigin(home, core.Source)) {
                        loaded = true;
                        scriptsButton.Enabled = true;
                        RefreshTray();
                        status.Visible = false;
                        if (Visible) web.Focus();
                    } else if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) {
                        var error = e.WebErrorStatus;
                        BeginInvoke(new Action(() => Fail("本地页面加载失败。请检查 mitmweb 是否正常运行。\n\n" + error)));
                    }
                };
                core.ProcessFailed += delegate(object s, CoreWebView2ProcessFailedEventArgs e) {
                    if (closing || failed) return;
                    if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                        BeginInvoke(new Action(() => { if (!closing && !failed) core.Reload(); }));
                    if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                        BeginInvoke(new Action(() => Fail("WebView2 已退出，请重新打开 MitmDesk。")));
                };
                ready = true;
                NavigateWhenReady();
            } catch (OperationCanceledException) {
                if (!closing) ExitDesk();
            } catch (InvalidDataException ex) {
                Fail(ex.Message);
            } catch (IOException ex) {
                Fail("无法读取本地设置。\n\n" + ex.Message);
            } catch (WebView2RuntimeNotFoundException) {
                Fail("缺少 Microsoft Edge WebView2 Runtime。请从微软官网安装 Evergreen 运行时，再重新打开。\n\nhttps://developer.microsoft.com/microsoft-edge/webview2/");
            } catch (Win32Exception ex) {
                Fail("mitmweb 启动失败。\n\nWindows " + ex.NativeErrorCode + "  " + ex.Message);
            } catch (Exception ex) {
                Fail("初始化失败。请确认已安装 WebView2 运行时。\n\n" + ex.GetType().Name + "  (0x" + ex.HResult.ToString("X8") + ")");
            }
        }

        bool ready, navigating;
        void NavigateWhenReady() {
            if (!ready || home == null || navigating || closing || failed || !session.Running) return;
            navigating = true;
            // Login in an isolated InPrivate view. Do not print, persist or forward the session URL.
            var address = home.AbsoluteUri;
            home = new Uri(home.GetLeftPart(UriPartial.Authority));
            clock.Restart();
            web.CoreWebView2.Navigate(address);
        }

        void OpenExternal(string address) {
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https")
                || uri.UserInfo.Length != 0 || uri.IsLoopback) return;
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Win32Exception) { /* No browser registered. */ }
        }

        void OnTimer(object sender, EventArgs args) {
            if (closing || failed || editing) return;
            if (wake.WaitOne(0)) RestoreDesk();
            if (!started) return;
            try {
                if (home == null) {
                    string screen = session.Screen();
                    if (screen.Length > 0) lastScreen = screen;
                    home = SessionInfo.FromConsole(screen);
                    if (home != null && home.Port != ports.Web) home = null;
                    if (home != null) lastScreen = "";
                }
                if (!session.Running) {
                    Fail(loaded ? "本次 mitmweb 已退出。请重新打开 MitmDesk。" : SessionInfo.Failure(lastScreen, false, ports));
                    return;
                }
                if (!loaded && clock.Elapsed.TotalSeconds > 50) {
                    Fail(home == null ? SessionInfo.Failure(lastScreen, true, ports) : "本地页面启动超时。请检查 WebView2 运行时并重试。");
                    return;
                }
                NavigateWhenReady();
                if (loaded) timer.Interval = 300;
            } catch (Exception ex) {
                Fail("本地会话异常。\n\n" + ex.GetType().Name + "  (0x" + ex.HResult.ToString("X8") + ")");
            }
        }

        void Fail(string message) {
            if (closing || failed || IsDisposed) return;
            if (!Visible || WindowState == FormWindowState.Minimized) RestoreDesk();
            failed = true;
            tray.Visible = false;
            timer.Stop();
            if (started) {
                session.Stop();
                // Always end an orphaned startup, even if the message is left on screen.
                timer.Tick -= OnTimer;
                timer.Tick += delegate { timer.Stop(); session.Dispose(); };
                timer.Interval = 5000;
                timer.Start();
            }
            MessageBox.Show(this, message, "MitmDesk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
        }

        async void CloseDesk(object sender, FormClosingEventArgs args) {
            if (done) return;
            if (closing) {
                if (args.CloseReason == CloseReason.WindowsShutDown) { session.Dispose(); done = true; }
                else args.Cancel = true;
                return;
            }
            // A normal window close keeps the form, WebView2, timer and proxy alive.
            // A restart, explicit quit or OS shutdown must still tear down the job.
            var action = trayPolicy.OnClose(args.CloseReason == CloseReason.UserClosing,
                started, exitRequested, RestartRequested, failed);
            if (action != CloseAction.Stop) {
                args.Cancel = true;
                ToTray(action == CloseAction.HideAndNotify);
                return;
            }
            closing = true;
            tray.Visible = false;
            timer.Stop();
            SavePosition();
            if (!started || session.IsEmpty || args.CloseReason == CloseReason.WindowsShutDown) {
                if (started && !failed) session.Stop();
                session.Dispose();
                done = true;
                return;
            }
            args.Cancel = true;
            Hide();
            if (!failed) session.Stop();
            // Finish Ctrl+C shutdown asynchronously, then release only this private job.
            await Task.Yield();
            var until = Stopwatch.StartNew();
            while (!session.IsEmpty && until.ElapsedMilliseconds < 5000) await Task.Delay(75);
            session.Dispose();
            done = true;
            Close();
        }
    }
}
