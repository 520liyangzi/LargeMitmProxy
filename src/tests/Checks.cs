using System;
using System.Runtime.InteropServices;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace MitmDesk {
    static class Checks {
        static int passed;
        static void Expect(bool success, string what) {
            if (!success) throw new Exception(what);
            passed++;
        }
        static void CheckTray() {
            var policy = new TrayPolicy();
            Expect(policy.OnClose(true, false, false, false, false) == CloseAction.Stop, "cancel during startup");
            Expect(policy.OnClose(true, true, false, false, false) == CloseAction.HideAndNotify, "first close notifies");
            Expect(policy.OnClose(true, true, false, false, false) == CloseAction.Hide, "second close hides silently");
            Expect(policy.OnClose(true, true, false, true, false) == CloseAction.Stop, "restart closes old session");
            Expect(policy.OnClose(true, true, false, false, false) == CloseAction.Hide, "notice not repeated after restart");
            Expect(policy.OnClose(true, true, false, false, true) == CloseAction.Stop, "failed session exits");
            Expect(policy.OnClose(false, true, false, false, false) == CloseAction.Stop, "system shutdown");
            Expect(policy.OnClose(true, true, true, false, false) == CloseAction.Stop, "explicit exit");
        }

        static LaunchPorts CheckPorts() {
            int port;
            string error;
            Expect(LaunchPorts.Parse("1", out port) && port == 1, "minimum port");
            Expect(LaunchPorts.Parse("65535", out port) && port == 65535, "maximum port");
            Expect(LaunchPorts.Parse("  8080 ", out port) && port == 8080, "explicit 8080");
            foreach (string bad in new[] { null, "", " ", "0", "-1", "+1", "1.0", "65536", "2147483648", "80 -s" })
                Expect(!LaunchPorts.Parse(bad, out port), "invalid port " + bad);
            Expect(LaunchPorts.Choose("0", out error) == null && !string.IsNullOrEmpty(error), "invalid port message");
            Expect(LaunchPorts.DefaultProxy == 8080, "always default to 8080");
            var initial = LaunchPorts.Choose(LaunchPorts.DefaultProxy.ToString(), out error);
            if (initial != null) {
                Expect(initial.Proxy == 8080 && initial.Web != 8080 && initial.Switches().StartsWith(" --listen-port 8080 "),
                    "default CLI proxy must be 8080");
            } else {
                Expect(error.Contains("8080"), "busy default must not silently switch");
            }
            int proxy;
            using (var busy = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) {
                busy.ExclusiveAddressUse = true;
                busy.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                proxy = ((IPEndPoint)busy.LocalEndPoint).Port;
                busy.Listen(1);
                Expect(LaunchPorts.Choose(proxy.ToString(), out error) == null &&
                       error.Contains(proxy.ToString()), "occupied proxy rejected by number");
            }
            var ports = LaunchPorts.Choose(proxy.ToString(), out error);
            Expect(ports != null && error == null && ports.Proxy == proxy && ports.Web != proxy, "released proxy reusable");

            // On machines already using 8081, keep the existing listener and test fallback against it.
            using (var busy = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) {
                busy.ExclusiveAddressUse = true;
                try { busy.Bind(new IPEndPoint(IPAddress.Loopback, 8081)); }
                catch (SocketException e) {
                    if (e.SocketErrorCode != SocketError.AddressAlreadyInUse &&
                        e.SocketErrorCode != SocketError.AccessDenied) throw;
                }
                if (busy.IsBound) {
                    busy.Listen(1);
                    Expect(ports.Web == 8081, "default management port when free");
                } else {
                    Expect(ports.Web != 8081, "existing management listener respected");
                }
                var alternate = LaunchPorts.Choose(proxy.ToString(), out error);
                Expect(alternate != null && error == null && alternate.Proxy == proxy &&
                       alternate.Web > 0 && alternate.Web != 8081 && alternate.Web != 8080 &&
                       alternate.Web != proxy, "management port fallback without changing proxy");
            }
            var shared = LaunchPorts.Choose("8081", out error);
            if (shared != null)
                Expect(shared.Proxy == 8081 && shared.Web != 8081 && shared.Web != 8080, "8081 chosen as proxy");
            else
                Expect(error.Contains("8081"), "unavailable 8081 rejected as proxy");

            return ports;
        }

        static void CheckIsolation() {
            string code = IsolationScript.Create("  demo007 ", "");
            Expect(code.Contains("flow.request.headers.add(\"x-router-isolate\", \"demo007\")") &&
                   !code.Contains("YOUR_ID") && !code.Contains("flow.request.host"), "employee ID only");
            Expect(IsolationScript.Preview.Contains("\"YOUR_ID\""), "no employee in the preview");
            Expect(IsolationScript.Create("A1", " API.EXAMPLE.TEST ").Contains("host.lower() != \"api.example.test\""),
                   "optional host normalized for exact match");
            Expect(IsolationScript.Create("A1", "127.0.0.1").Contains("\"127.0.0.1\""), "IPv4 accepted");
            foreach (string id in new[] { null, " ", "YOUR_ID", "a b", "a\nb", "a\"b", "a\\b", new string('x',65) }) {
                bool refused = false;
                try { IsolationScript.Create(id, ""); } catch (ArgumentException) { refused = true; }
                Expect(refused, "invalid employee ID refused");
            }
            foreach (string host in new[] { "https://example.test", "example.test:80", "a/b", "a\"b", "a\nb", "a..b", "*.example.test" }) {
                bool refused = false;
                try { IsolationScript.Create("demo007", host); } catch (ArgumentException) { refused = true; }
                Expect(refused, "invalid domain refused");
            }
        }

        // Export only test fixtures into a fresh directory for smoke_scripts.py.
        static void ExportIsolation(string directory) {
            if (Directory.Exists(directory)) throw new IOException("Choose a new fixture directory.");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "service_isolation.py"), IsolationScript.Create("demo007", ""));
            File.WriteAllText(Path.Combine(directory, "local.py"), IsolationScript.Create("demo007", "127.0.0.1"));
            File.WriteAllText(Path.Combine(directory, "other.py"), IsolationScript.Create("demo007", "api.example.test"));
        }

        public static int Main(string[] args) {
            if (args.Length > 0 && args[0] == "screen") {
                // Compare in memory, without printing the session URL or persisting credentials.
                string expected = Console.ReadLine();
                Uri actual = SessionInfo.FromConsole(Console.In.ReadToEnd());
                Expect(actual != null && actual.AbsoluteUri == expected, "captured screen");
                Console.WriteLine("PASS real console announcement");
                return 0;
            }
            const string announcement = "Web server listening at ";
            const string origin = "http://127.0.0.1:9081/";
            const string token = "?token=11112222333344445555666677778888";
            Uri home = SessionInfo.FromConsole("[10:11:12.123] " + announcement + origin + token + "   ");
            Expect(home != null && home.AbsoluteUri == origin + token, "current URL");
            Expect(SessionInfo.FromConsole(announcement + origin).AbsoluteUri == origin, "password");
            Expect(SessionInfo.FromConsole(announcement + origin.TrimEnd('/')).Port == 9081, "no slash");
            Expect(SessionInfo.FromConsole("\x1b[32m" + announcement + origin + token + "\x1b[0m").Query == token, "ANSI");
            Expect(SessionInfo.FromConsole("GET " + origin + token) == null, "unrelated log");
            Expect(SessionInfo.FromConsole(announcement + "http://127.0.0.1:0/") == null, "zero port");
            Expect(SessionInfo.FromConsole(announcement + "http://127.0.0.1:65536/") == null, "invalid port");
            Expect(SessionInfo.FromConsole(announcement + "http://example.invalid:9081/") == null, "external URL");
            Expect(SessionInfo.FromConsole(announcement + origin + "?token=12") == null, "incomplete token");
            Expect(SessionInfo.FromConsole(announcement + origin + "?other=chaff") == null, "unrelated parameter");
            Expect(SessionInfo.SameOrigin(home, origin + "#/flows"), "normal navigation");
            Expect(!SessionInfo.SameOrigin(home, "https://127.0.0.1:9081/"), "wrong protocol");
            Expect(!SessionInfo.SameOrigin(home, "http://127.0.0.1:8081/"), "wrong port");
            Expect(!SessionInfo.SameOrigin(home, "http://user@127.0.0.1:9081/"), "userinfo");
            Expect(!SessionInfo.SameOrigin(home, "http://127.0.0.1.example.invalid:9081/"), "wrong host");
            Expect(!SessionInfo.SameOrigin(home, "file:///test.txt"), "file navigation");
            CheckIsolation();
            if (args.Length == 2 && args[0] == "--export-isolation") ExportIsolation(args[1]);
            CheckTray();
            LaunchPorts ports = CheckPorts();
            string failure = SessionInfo.Failure("[WinError 10048]", false, ports);
            Expect(failure.Contains("端口被占用") && failure.Contains(ports.Proxy.ToString()) &&
                   failure.Contains(ports.Web.ToString()), "bind error shows actual ports");
            Expect(!SessionInfo.Failure(announcement + origin + token, false, ports).Contains(token), "no secret in dialog");
            Expect(SessionInfo.Arguments(true, ports) == "--ssl-insecure --no-web-open-browser --web-host 127.0.0.1" +
                   " --listen-port " + ports.Proxy + " --web-port " + ports.Web, "arguments");
            Expect(SessionInfo.Arguments(false, ports).StartsWith("--no-ssl-insecure "), "secure mode");
            Expect(Marshal.SizeOf(typeof(NativeSession.ProcInfo)) == 24, "PROCESS_INFORMATION");
            Expect(Marshal.SizeOf(typeof(NativeSession.Startup)) == 104, "STARTUPINFO");
            Expect(Marshal.SizeOf(typeof(NativeSession.JobLimits)) == 144, "JOBOBJECT_EXTENDED_LIMIT_INFORMATION");
            Expect(Marshal.SizeOf(typeof(NativeSession.Accounting)) == 48, "JOBOBJECT_BASIC_ACCOUNTING_INFORMATION");
            Expect(Marshal.SizeOf(typeof(NativeSession.BufferInfo)) == 22, "CONSOLE_SCREEN_BUFFER_INFO");
            Expect(Marshal.OffsetOf(typeof(NativeSession.BasicLimits), "Flags").ToInt32() == 16, "job flags");
            Expect(Marshal.OffsetOf(typeof(NativeSession.Startup), "Show").ToInt32() == 64, "SW_HIDE");
            const string first = @"C:\Users\tester\PyCharmMiscProject\a.py";
            const string second = @"D:\测试 文档\Mock & QA\b.py";
            string standard = SessionInfo.Arguments(true, ports);
            string argsA = standard + " -s \"" + first + "\"";
            string argsAB = argsA + " -s \"" + second + "\"";
            Expect(SessionInfo.Arguments(true, ports, first) == argsA, "single script");
            Expect(SessionInfo.Arguments(true, ports, first, second) == argsAB, "ordered scripts, Unicode, spaces");
            Expect(SessionInfo.Arguments(true, ports, first, second, first.ToUpperInvariant()) == argsAB, "path deduplication");
            Expect(SessionInfo.Arguments(false, ports, first).Contains("--no-ssl-insecure "), "secure script mode");
            Expect(!ScriptSet.IsScript("relative.py"), "relative path");
            Expect(!ScriptSet.IsScript("C:\\a.py\" -s \"bad.py"), "bad quotes");
            Expect(!ScriptSet.IsScript("C:\\a.py\nbad.py"), "multiline filename");
            Expect(!ScriptSet.IsScript(@"C:\a.cmd"), "invalid extension");
            Expect(ScriptSet.IsScript(@"\\share\scripts\one.py"), "UNC path");
            Expect(ScriptSet.IsScript(@"C:\demo\demo.PY"), "uppercase extension");
            var state = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");
            try {
                Expect(ScriptSet.Load(state).Count == 0, "first launch");
                var enabled = new ScriptEntry(first,true);
                var disabled = new ScriptEntry(second,false);
                ScriptSet.Save(state, new[] { enabled, disabled, enabled });
                var reloaded = ScriptSet.Load(state);
                Expect(reloaded.Count == 2 && reloaded[0].Enabled && !reloaded[1].Enabled, "state persisted");
                Expect(SessionInfo.Arguments(true, ports, ScriptSet.Active(reloaded)) == argsA, "disabled script excluded");
                Expect(ScriptSet.Missing(reloaded) == first, "missing enabled script");
                ScriptSet.Save(state, new [] { new ScriptEntry(second,true), enabled });
                Expect(ScriptSet.Active(ScriptSet.Load(state))[0] == second, "changed order");
                ScriptSet.Save(state, new [] { disabled });
                Expect(SessionInfo.Arguments(true, ports, ScriptSet.Active(ScriptSet.Load(state))) == standard, "return to YAML");
                Expect(ScriptSet.Missing(ScriptSet.Load(state)) == null, "ignore missing disabled script");
                ScriptSet.Save(state, new ScriptEntry[0]);
                Expect(ScriptSet.Load(state).Count == 0, "clear list");
                File.WriteAllText(state, "+\tbogus.py\n");
                bool rejected = false;
                try { ScriptSet.Load(state); } catch (InvalidDataException) { rejected = true; }
                Expect(rejected, "malformed data rejected");
            } finally { if (File.Exists(state)) File.Delete(state); }
            Console.WriteLine("PASS " + passed + " checks");
            return 0;
        }
    }
}
