using System;
using System.Text.RegularExpressions;

namespace MitmDesk {
    internal static class IsolationScript {
        // The guide may display this preview, but saving and copying require a real ID.
        internal static readonly string Preview = Build("YOUR_ID", "");

        internal static string Create(string employee, string domain) {
            string id = (employee ?? "").Trim();
            string host = (domain ?? "").Trim().ToLowerInvariant();
            if (!Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z") ||
                id.Equals("YOUR_ID", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请输入自己的工号，以字母或数字开头，可包含点、下划线和短横线。");
            // Validate both literals before putting them into Python source.
            if (host.Length > 0 && (host.Length > 253 || !Regex.IsMatch(host, @"\A[a-z0-9.-]+\z") ||
                Uri.CheckHostName(host) == UriHostNameType.Unknown))
                throw new ArgumentException("测试域名只填主机名或 IPv4，例如 api.example.test，不带协议、端口或路径。");
            return Build(id, host);
        }

        static string Build(string id, string host) {
            string condition = host.Length == 0 ? "" :
                "    if flow.request.host.lower() != \"" + host + "\":\n        return\n";
            return "from mitmproxy import http\nimport os\n\n" +
                   "def request(flow: http.HTTPFlow) -> None:\n" + condition +
                   "    flow.request.headers.add(\"x-router-isolate\", \"" + id + "\")\n\n" +
                   "    os.getenv(\"x-router-isolate\")\n";
        }
    }
}
