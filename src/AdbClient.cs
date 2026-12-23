using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MitmDesk {
    // Invoke only the selected local adb.exe, and address every operation to
    // a single already-connected emulator. No discovery by network probing.
    internal sealed class AdbClient : IProxyDevice {
        readonly string exe;
        readonly string target;

        internal AdbClient(string exe, string serial) {
            if (!ValidSerial(serial)) throw new ArgumentException("请选择在线的本机雷电实例。");
            this.exe = RequireExe(exe);
            target = "-s " + serial + " shell ";
        }

        static bool LocalPath(string path) {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (Path.DirectorySeparatorChar == '/') return path[0] == '/';
            return path.Length >= 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/') &&
                ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z')) &&
                new DriveInfo(path.Substring(0, 1)).DriveType != DriveType.Network;
        }

        static string RequireExe(string path) {
            if (!LocalPath(path) || !string.Equals(Path.GetFileName(path), "adb.exe",
                    StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new FileNotFoundException("请选择雷电安装目录或 Android SDK 中的 adb.exe。");
            return Path.GetFullPath(path);
        }

        static string InFolder(string folder) {
            try {
                if (LocalPath(folder)) {
                    string path = Path.Combine(folder, "adb.exe");
                    if (File.Exists(path)) return Path.GetFullPath(path);
                }
            } catch (ArgumentException) {} catch (IOException) {} catch (NotSupportedException) {}
            return "";
        }

        internal static string Find() {
            string found = "";
            // Prefer the client packaged with the running emulator.
            foreach (var p in Process.GetProcessesByName("dnplayer")) {
                using (p) {
                    try {
                        if (found.Length == 0) found = InFolder(Path.GetDirectoryName(p.MainModule.FileName));
                    } catch (InvalidOperationException) {} catch (Win32Exception) {} catch (NotSupportedException) {}
                }
            }
            if (found.Length != 0) return found;
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"C:\", @"D:\" }) {
                foreach (var sub in new[] { @"leidian\LDPlayer9", @"LDPlayer\LDPlayer9", @"leidian\LDPlayer4",
                        @"LDPlayer\LDPlayer4.0", @"Changzhi\LDPlayer", "LDPlayer9", "LDPlayer" }) {
                    found = InFolder(Path.Combine(root, sub));
                    if (found.Length != 0) return found;
                }
            }
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) {
                found = InFolder(Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"')));
                if (found.Length != 0) return found;
            }
            foreach (var sdk in new[] { Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
                    Environment.GetEnvironmentVariable("ANDROID_HOME"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Android\Sdk") }) {
                if (!string.IsNullOrWhiteSpace(sdk)) {
                    found = InFolder(Path.Combine(sdk, "platform-tools"));
                    if (found.Length != 0) return found;
                }
            }
            return "";
        }

        static bool Port(string value) {
            int n;
            return value.Length <= 5 && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out n)
                && n >= 1 && n <= 65535;
        }

        internal static bool ValidSerial(string serial) {
            var m = Regex.Match(serial ?? "", @"\A(?:emulator-|127\.0\.0\.1:|localhost:)([0-9]{1,5})\z");
            return m.Success && Port(m.Groups[1].Value);
        }

        internal static string[] Devices(string exe) {
            return ParseDevices(Run(RequireExe(exe), "devices", 9000));
        }

        internal static string[] ParseDevices(string output) {
            var serials = new List<string>();
            foreach (string line in output.Split('\n')) {
                var fields = line.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length >= 2 && fields[1] == "device" && ValidSerial(fields[0]) && !serials.Contains(fields[0]))
                    serials.Add(fields[0]);
            }
            return serials.ToArray();
        }

        static bool IPv4(string host) {
            string[] fields = host.Split('.');
            if (fields.Length != 4) return false;
            foreach (string item in fields) {
                byte n;
                if (!byte.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out n) ||
                    n.ToString(CultureInfo.InvariantCulture) != item) return false;
            }
            return true;
        }

        internal static bool ValidHost(string host) {
            if (string.IsNullOrEmpty(host) || host.Length > 253) return false;
            if (Regex.IsMatch(host, @"\A[0-9.]+\z")) return IPv4(host);
            foreach (string label in host.Split('.'))
                if (!Regex.IsMatch(label, @"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z")) return false;
            return true;
        }

        static bool KnownKey(string key) {
            return key == "http_proxy" || key == "global_http_proxy_host" ||
                key == "global_http_proxy_port" || key == "global_http_proxy_exclusion_list" ||
                key == "global_proxy_pac_url";
        }

        // adb shell still parses its remote arguments. Use a strict grammar even
        // for values read back from settings. Never evaluate a PAC URL or a list.
        internal static bool ValidValue(string key, string value) {
            if (!KnownKey(key) || value == null) return false;
            if (value.Length == 0) return true;
            if (key == "global_http_proxy_host") return ValidHost(value);
            if (key == "global_http_proxy_port") return value == "0" || Port(value);
            if (key != "http_proxy") return false;
            if (value == ":0") return true;
            int colon = value.IndexOf(':');
            return colon > 0 && ValidHost(value.Substring(0, colon)) && Port(value.Substring(colon + 1));
        }

        public string Get(string key) {
            if (!KnownKey(key)) throw new ArgumentException("不支持的代理设置。");
            string value = Run(exe, target + "settings get global " + key);
            if (value.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new IOException("读取代理配置失败，请检查雷电 ADB 权限。");
            return value;
        }

        public void Put(string key, string value) {
            if (!ValidValue(key, value)) throw new ArgumentException("不支持该代理配置，已取消写入。");
            string result = Run(exe, target + "settings put global " + key + " " + (value.Length == 0 ? "''" : value));
            if (result.Length != 0) throw new IOException("模拟器未确认代理设置，请检查 ADB 权限。");
        }

        public void Delete(string key) {
            if (!KnownKey(key)) throw new ArgumentException("不支持的代理设置。");
            string result = Run(exe, target + "settings delete global " + key);
            if (result.Length != 0 && !Regex.IsMatch(result, @"\ADeleted [0-9]+ rows?\.?\z", RegexOptions.IgnoreCase))
                throw new IOException("模拟器无法清除指定的代理设置。");
        }

        public string Identity() {
            var id = Run(exe, target + "settings get secure android_id");
            if (!Regex.IsMatch(id, @"\A[0-9a-fA-F]{1,16}\z") || id.Trim('0').Length == 0)
                throw new IOException("无法确认雷电实例身份，请等待系统启动完成后重试。");
            return id.ToLowerInvariant();
        }

        internal string SuggestHost() {
            try { return ParseWifiHost(Run(exe, target + "dumpsys connectivity")); }
            catch (IOException) { return ""; }
            catch (TimeoutException) { return ""; }
        }

        // Read only an unambiguous Wi-Fi link on the active default network.
        // System output varies across Android releases. Never assume a gateway.
        internal static string ParseWifiHost(string dump) {
            var active = Regex.Match(dump, @"(?im)^\s*Active default network:\s*([0-9]+)\b");
            if (!active.Success) return "";
            var id = active.Groups[1].Value;
            string result = "";
            foreach (string line in dump.Split('\n')) {
                if (!Regex.IsMatch(line, @"(?i)^\s*NetworkAgentInfo\b") ||
                    !Regex.IsMatch(line, @"(?i)\bWIFI\b") ||
                    !Regex.IsMatch(line, @"(?i)\bCONNECTED\b") ||
                    !Regex.IsMatch(line, @"(?i)(?:network\{|\bnetId=|-\s*)" + id + @"(?:\}|\]|\b)")) continue;
                var m = Regex.Match(line, @"(?i)\bHttpProxy:\s*\[?([0-9.]+)\]?(?:\s*:\s*|\s+)([0-9]{1,5})\b");
                if (!m.Success || !IPv4(m.Groups[1].Value) || !Port(m.Groups[2].Value)) return "";
                if (result != "" && result != m.Groups[1].Value) return "";
                result = m.Groups[1].Value;
            }
            return result;
        }

        static string Run(string path, string args, int timeout = 3500) {
            var start = new ProcessStartInfo(path, args) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(path),
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            // Do not inherit a remote ADB server or a different target from a developer shell.
            foreach (string key in new[] { "ADB_SERVER_SOCKET", "ANDROID_ADB_SERVER_ADDRESS",
                    "ANDROID_ADB_SERVER_PORT", "ADB_SERVER_PORT", "ANDROID_SERIAL", "ADB_TRACE" })
                start.EnvironmentVariables.Remove(key);
            using (var p = new Process { StartInfo = start }) {
                try {
                    p.Start();
                    var output = p.StandardOutput.ReadToEndAsync();
                    var error = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeout)) {
                        try { p.Kill(); } catch (InvalidOperationException) {} catch (Win32Exception) {}
                        throw new TimeoutException("ADB 响应超时，请检查所选雷电实例是否在线。");
                    }
                    if (!Task.WaitAll(new Task[] { output, error }, 1000))
                        throw new TimeoutException("读取 ADB 结果超时，请重试。");
                    string text = output.Result.TrimEnd('\r', '\n');
                    string errors = error.Result;
                    if (p.ExitCode != 0 || Regex.IsMatch(text, @"(?im)^\s*(?:error:|exception |java\.lang\.|permission denial|securityexception|adb:|unknown command|/system/bin/sh:)") ||
                        Regex.IsMatch(errors, @"(?i)error:|permission denial|exception|unauthorized|offline|not found"))
                        throw new IOException("ADB 执行失败。请确认雷电已开启本地 ADB 连接、实例在线且允许读取和修改代理设置。");
                    return text;
                } catch (Win32Exception) { throw new IOException("无法启动 adb.exe，请检查程序路径和运行权限。"); }
                catch (AggregateException) { throw new IOException("ADB 输出读取失败，请重新连接所选实例。"); }
            }
        }
    }
}
