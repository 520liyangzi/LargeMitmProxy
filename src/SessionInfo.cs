using System;
using System.Text.RegularExpressions;

namespace MitmDesk {
    internal static class SessionInfo {
        // Only trust the startup announcement, never a random request URL in a flow log.
        // ReadConsoleOutputCharacter returns physical lines joined with no inserted newline.
        private static readonly Regex Announce = new Regex(
            @"Web server listening at http://127[.]0[.]0[.]1:([0-9]{1,5})/?(?:[?]token=([a-zA-Z0-9_-]{16,128}))?(?=\s|$)",
            RegexOptions.CultureInvariant);
        private static readonly Regex Ansi = new Regex(@"\x1b\[[0-9;]*[A-Za-z]");

        internal static Uri FromConsole(string screen) {
            Match m = Announce.Match(Ansi.Replace(screen, ""));
            if (!m.Success) return null;
            int port = int.Parse(m.Groups[1].Value);
            if (port < 1 || port > 65535) return null;
            string query = m.Groups[2].Success ? "?token=" + m.Groups[2].Value : "";
            return new Uri("http://127.0.0.1:" + port + "/" + query);
        }

        internal static bool SameOrigin(Uri home, string target) {
            Uri u;
            return home != null && Uri.TryCreate(target, UriKind.Absolute, out u) &&
                u.Scheme == "http" && u.Host == "127.0.0.1" && u.Port == home.Port &&
                u.UserInfo.Length == 0;
        }

        internal static string Failure(string screen, bool timeout, LaunchPorts ports) {
            string s = Ansi.Replace(screen, "").ToLowerInvariant();
            if (s.Contains("10048") || s.Contains("address already in use") ||
                s.Contains("only one usage") || s.Contains("通常每个套接字地址"))
                return "监听端口被占用。请重新打开程序并更换端口。\n\n本次选择的代理端口为 " +
                    ports.Proxy + "，管理页面端口为 " + ports.Web + "。请同时检查配置中是否指定了其他模式端口。";
            if (s.Contains("unrecognized arguments") || s.Contains("no such option"))
                return "当前 mitmweb 不支持启动参数。请检查选择的程序及版本。";
            if (s.Contains("failed to listen") || s.Contains("permission denied") || s.Contains("10013"))
                return "mitmweb 无法监听端口。请检查端口占用、监听地址及本机权限。";
            if (s.Contains("config.yaml") || s.Contains("config.yml") || s.Contains("no such script") || s.Contains("error in script"))
                return "请检查 .mitmproxy 下的配置文件和 Mock 脚本路径。\n\n按住 Ctrl 启动 MitmDesk 可更换或取消勾选脚本。";
            if (timeout)
                return "未能读取 mitmweb 启动地址。请检查配置中的 termlog_verbosity 是否为 info 或 debug，并确认原命令能正常启动。";
            return "mitmweb 提前退出。请确认原命令可以正常运行，并检查端口、配置文件和 Mock 脚本路径。\n\n按住 Shift 启动可重新选择 mitmweb.exe。";
        }

        internal static string Arguments(bool insecure, LaunchPorts ports, params string[] scripts) {
            return (insecure ? "--ssl-insecure" : "--no-ssl-insecure") +
                   " --no-web-open-browser --web-host 127.0.0.1" + ports.Switches() + ScriptSet.Switches(scripts);
        }
    }
}
