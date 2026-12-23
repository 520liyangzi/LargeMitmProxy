using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace MitmDesk {
    internal enum CloseAction { Stop, Hide, HideAndNotify }

    // One instance per application, including any in-process script restarts.
    internal sealed class TrayPolicy {
        bool notified;
        internal CloseAction OnClose(bool fromWindow, bool started, bool exit, bool restart, bool failed) {
            if (!fromWindow || !started || exit || restart || failed) return CloseAction.Stop;
            if (notified) return CloseAction.Hide;
            notified = true;
            return CloseAction.HideAndNotify;
        }
    }

    internal sealed class LaunchPorts {
        internal const int FirstPort = 8888;
        internal const int DefaultWeb = 8081;
        internal readonly int Proxy, Web;
        private LaunchPorts(int proxy, int web) { Proxy = proxy; Web = web; }

        internal static bool Parse(string text, out int port) {
            return int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port)
                && port >= 1 && port <= 65535;
        }

        internal static int Last(string file) {
            int port;
            try {
                if (File.Exists(file) && Parse(File.ReadAllText(file), out port)) return port;
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
            return FirstPort;
        }

        internal void Remember(string file) {
            try { File.WriteAllText(file, Proxy.ToString(CultureInfo.InvariantCulture)); }
            catch (IOException) {} catch (UnauthorizedAccessException) {}
        }

        // Use a bind, never a connection to an unknown service. Release the test
        // sockets before mitmweb starts. Its own bind is the final authority.
        static Socket Bind(IPAddress ip, int port) {
            var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try {
                if (ip.AddressFamily == AddressFamily.InterNetworkV6) socket.DualMode = false;
                socket.ExclusiveAddressUse = true;
                socket.Bind(new IPEndPoint(ip, port));
                return socket;
            } catch { socket.Dispose(); throw; }
        }

        static int ProbeProxy(int port) {
            using (var v4 = Bind(IPAddress.Any, port)) {
                int actual = ((IPEndPoint)v4.LocalEndPoint).Port;
                if (Socket.OSSupportsIPv6) {
                    using (var v6 = Bind(IPAddress.IPv6Any, actual)) { }
                }
                return actual;
            }
        }

        internal static int Suggest() {
            for (int i = 0; i < 8; i++) {
                try {
                    int candidate = ProbeProxy(0);
                    if (candidate != DefaultWeb && candidate != 8080) return candidate;
                } catch (SocketException) {}
            }
            return 0;
        }

        static int PickWeb(int proxy) {
            if (proxy != DefaultWeb) {
                try {
                    using (var web = Bind(IPAddress.Loopback, DefaultWeb)) { return DefaultWeb; }
                } catch (SocketException) {}
            }
            for (int i = 0; i < 8; i++) {
                using (var web = Bind(IPAddress.Loopback, 0)) {
                    int n = ((IPEndPoint)web.LocalEndPoint).Port;
                    if (n != proxy && n != 8080) return n;
                }
            }
            throw new SocketException((int)SocketError.AddressAlreadyInUse);
        }

        internal static LaunchPorts Choose(string text, out string error) {
            int port;
            if (!Parse(text, out port)) {
                error = "请输入 1 到 65535 之间的整数。";
                return null;
            }
            try { ProbeProxy(port); }
            catch (SocketException) {
                error = "端口 " + port + " 已被占用或不可用，请换一个。";
                return null;
            }
            try {
                error = null;
                return new LaunchPorts(port, PickWeb(port));
            } catch (SocketException) {
                error = "无法分配本机管理端口，请检查网络设置后重试。";
                return null;
            }
        }

        internal string Switches() {
            return " --listen-port " + Proxy.ToString(CultureInfo.InvariantCulture) +
                   " --web-port " + Web.ToString(CultureInfo.InvariantCulture);
        }
    }
}
