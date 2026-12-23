using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MitmDesk {
    internal interface IProxyDevice {
        string Identity();
        string Get(string key);
        void Put(string key, string value);
        void Delete(string key);
    }

    internal sealed class EmulatorOptions {
        internal readonly string Exe, Serial, Host, DeviceId;
        internal readonly bool Enabled;

        internal EmulatorOptions(bool enabled, string exe, string serial, string host, string deviceId) {
            if (!AdbClient.ValidSerial(serial) || !IsIPv4(host) ||
                !Regex.IsMatch(deviceId ?? "", @"\A[0-9a-fA-F]{1,16}\z") || deviceId.Trim('0').Length == 0 ||
                !Regex.IsMatch(exe ?? "", @"(?i)\A(?:[a-z]:[\\/]|/)(?:[^\r\n\0""]*[\\/])?adb\.exe\z"))
                throw new InvalidDataException("雷电设置无效，请重新选择实例并确认电脑 IPv4。");
            Enabled = enabled;
            Exe = exe;
            Serial = serial;
            Host = host;
            DeviceId = deviceId.ToLowerInvariant();
        }

        internal static bool IsIPv4(string text) {
            if (!AdbClient.ValidHost(text) || !Regex.IsMatch(text, @"\A[0-9.]+\z")) return false;
            int first = int.Parse(text.Split('.')[0], CultureInfo.InvariantCulture);
            return first > 0 && first < 224 && first != 127;
        }

        internal static EmulatorOptions Load(string file) {
            if (!File.Exists(file)) return null;
            string[] lines = File.ReadAllLines(file, Encoding.UTF8);
            if (lines.Length != 5 || (lines[0] != "on" && lines[0] != "off"))
                throw new InvalidDataException("雷电设置无法读取，请重新设置。");
            return new EmulatorOptions(lines[0] == "on", lines[1], lines[2], lines[3], lines[4]);
        }

        internal void Save(string file) {
            Store(file, new[] { Enabled ? "on" : "off", Exe, Serial, Host, DeviceId }, true);
        }

        internal static void Store(string file, string[] lines, bool replace) {
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllLines(temp, lines, new UTF8Encoding(false));
                if (replace && File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    // One lease spans the entire desktop session, including script restarts.
    // Android observes http_proxy and updates its global host/port asynchronously.
    // No Wi-Fi profile is edited. Only replace a simple, restorable global proxy.
    internal sealed class ProxyLease {
        const string Proxy = "http_proxy", Off = ":0";
        readonly object gate = new object();
        readonly EmulatorOptions options;
        readonly string journal;
        internal readonly string Target;
        IProxyDevice device;
        bool owns, active, finished;

        internal ProxyLease(EmulatorOptions options, int port, string journal, IProxyDevice device = null) {
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException("port");
            this.options = options;
            this.journal = journal;
            this.device = device;
            Target = options.Host + ":" + port.ToString(CultureInfo.InvariantCulture);
        }

        static bool Empty(string value) { return value == "null" || value == ""; }

        static void VerifyDevice(EmulatorOptions config, IProxyDevice client) {
            if (client.Identity() != config.DeviceId)
                throw new IOException("实例身份与上次选择不符。请确认雷电实例，未更改代理。");
        }

        static bool CustomProxy(IProxyDevice client) {
            return !Empty(client.Get("global_proxy_pac_url")) || !Empty(client.Get("global_http_proxy_exclusion_list"));
        }

        static string FrameworkProxy(IProxyDevice client) {
            string host = client.Get("global_http_proxy_host");
            string port = client.Get("global_http_proxy_port");
            if (Empty(host) && (Empty(port) || port == "0")) return Off;
            if (Empty(host) || !AdbClient.ValidHost(host) || port == "0" ||
                Empty(port) || !AdbClient.ValidValue("global_http_proxy_port", port)) return null;
            return host + ":" + port;
        }

        static bool Consistent(string value, string endpoint) {
            return endpoint != null && endpoint != "" && AdbClient.ValidValue(Proxy, endpoint) &&
                (Empty(value) || value == endpoint);
        }

        static void SetAndVerify(IProxyDevice client, string endpoint) {
            client.Put(Proxy, endpoint);
            for (int i = 0; i < 6; ++i) {
                if (i != 0) Thread.Sleep(150);
                if (client.Get(Proxy) != endpoint) break;
                if (FrameworkProxy(client) == endpoint) return;
            }
            throw new IOException("Android 未确认全局代理已生效。请检查雷电版本和 ADB 权限。");
        }

        internal void Apply() {
            lock (gate) {
                if (!options.Enabled || finished) return;
                if (active) {
                    VerifyDevice(options, device);
                    if (FrameworkProxy(device) != Target || CustomProxy(device))
                        throw new IOException("实例的代理配置已变更，已保留新配置。请重新打开程序并确认代理设置。");
                    return;
                }
                if (device == null) device = new AdbClient(options.Exe, options.Serial);
                if (owns) Restore();
                if (File.Exists(journal)) throw new IOException("请先恢复上次的雷电代理。");
                VerifyDevice(options, device);
                string original = device.Get(Proxy);
                string oldEndpoint = FrameworkProxy(device);
                if (CustomProxy(device) || !Consistent(original, oldEndpoint))
                    throw new IOException("全局代理包含 PAC、排除列表或不一致的设置。为保留原配置，请手动设置端口。");
                if (oldEndpoint == Target) { active = true; return; }
                // Commit the original values before changing anything on the device.
                EmulatorOptions.Store(journal, new[] { options.Serial, options.DeviceId, Target, original, oldEndpoint }, false);
                owns = true;
                try {
                    VerifyDevice(options, device);
                    if (device.Get(Proxy) != original)
                        throw new IOException("代理配置刚刚发生变化，请确认后重试。");
                    SetAndVerify(device, Target);
                    active = true;
                } catch (Exception error) {
                    try { Restore(); }
                    catch (Exception recovery) {
                        throw new IOException(error.Message + "\n未能确认恢复原代理。请连接原实例后重试。\n" + recovery.Message, error);
                    }
                    throw;
                }
            }
        }

        // false means a subsequent external change was left untouched. If ADB
        // fails, keep the journal so recovery can be retried on the next launch.
        internal static bool Recover(EmulatorOptions options, string journal, IProxyDevice device) {
            string[] state = File.ReadAllLines(journal, Encoding.UTF8);
            if (options == null || state.Length != 5 || options.Serial != state[0] || options.DeviceId != state[1] ||
                !state[2].StartsWith(options.Host + ":", StringComparison.Ordinal) ||
                !AdbClient.ValidValue(Proxy, state[2]) || !Consistent(state[3], state[4]))
                throw new InvalidDataException("恢复记录与雷电设置不匹配，未更改任何实例。");
            string target = state[2], original = state[3], oldEndpoint = state[4];
            VerifyDevice(options, device);
            string value = device.Get(Proxy);
            string current = FrameworkProxy(device);
            if (current == null) throw new IOException("无法确认现有全局代理，请稍后重试。");
            bool unchanged = !CustomProxy(device) &&
                (value == target || value == oldEndpoint || (value == original && current == oldEndpoint)) &&
                (current == target || current == oldEndpoint);
            if (unchanged && (value != original || current != oldEndpoint)) {
                VerifyDevice(options, device);
                if (device.Get(Proxy) != value) throw new IOException("代理刚刚发生变化，请重试。");
                // Merely deleting http_proxy does not clear Android's in-memory
                // proxy. Send :0 (or the old endpoint) before restoring the key.
                if (value != oldEndpoint || current != oldEndpoint) SetAndVerify(device, oldEndpoint);
                if (original != oldEndpoint) {
                    if (device.Get(Proxy) != oldEndpoint) throw new IOException("代理刚刚发生变化，请重试。");
                    if (original == "null") device.Delete(Proxy);
                    else device.Put(Proxy, "");
                }
                if (device.Get(Proxy) != original || FrameworkProxy(device) != oldEndpoint)
                    throw new IOException("未能确认原全局代理已恢复，请重新连接雷电后重试。");
            }
            File.Delete(journal);
            return unchanged;
        }

        void Restore() {
            bool restored = Recover(options, journal, device);
            owns = false;
            if (!restored) throw new IOException("检测到其他程序更改了全局代理，已保留新配置。");
        }

        internal void Finish() {
            lock (gate) {
                finished = true;
                if (owns) Restore();
            }
        }
    }
}
