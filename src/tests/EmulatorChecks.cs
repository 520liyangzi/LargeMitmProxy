using System;
using System.Collections.Generic;
using System.IO;

namespace MitmDesk {
    // No emulator, real ADB executable or user preferences are accessed.
    internal static class EmulatorChecks {
        const string Proxy = "http_proxy";
        const string Host = "global_http_proxy_host";
        const string Port = "global_http_proxy_port";
        const string Bypass = "global_http_proxy_exclusion_list";
        const string Pac = "global_proxy_pac_url";
        const string Instance = "1234567890abcdef";
        const string Other = "fedcba0987654321";
        const string Address = "192.0.2.17";
        const int CapturePort = 18888;
        const string Target = Address + ":18888";

        sealed class Device : IProxyDevice {
            readonly Dictionary<string, string> data = new Dictionary<string, string>();
            internal string Id = Instance;
            internal bool Offline, FailAfterPut;
            internal int Writes;

            void CheckOnline() {
                if (Offline) throw new IOException("Simulated disconnected emulator.");
            }

            public string Identity() { CheckOnline(); return Id; }

            public string Get(string key) {
                CheckOnline();
                string value;
                return data.TryGetValue(key, out value) ? value : "null";
            }

            public void Put(string key, string value) {
                CheckOnline();
                Writes++;
                data[key] = value;
                // AOSP also updates the current host/port when a non-empty proxy
                // is set. Deleting the legacy key alone does not undo this.
                if (key == Proxy && value.Length != 0) {
                    string[] fields = value.Split(':');
                    data[Host] = fields[0];
                    data[Port] = fields[1];
                    data[Bypass] = "";
                    data[Pac] = "";
                }
                if (FailAfterPut) {
                    FailAfterPut = false;
                    throw new IOException("Simulated loss of acknowledgement.");
                }
            }

            public void Delete(string key) {
                CheckOnline();
                Writes++;
                data.Remove(key);
            }

            // Android represents an unset framework proxy with missing keys
            // or empty values and port zero. The legacy key must match exactly.
            string Normalized(string key) {
                string value = Get(key);
                return (value == "null" || (key == Port && value == "0")) ? "" : value;
            }

            internal string Snapshot() {
                return string.Join("|", new[] { Get(Proxy), Normalized(Host), Normalized(Port),
                    Normalized(Bypass), Normalized(Pac) });
            }
        }

        static bool Throws(Action action) {
            try { action(); return false; }
            catch (Exception) { return true; }
        }

        static void Parse(Action<bool, string> expect) {
            string devices = "List of devices attached\r\nemulator-5554\tdevice\r\nemulator-5554 device\n" +
                "emulator-5556 offline\nlocalhost:1234 unauthorized\n127.0.0.1:5555 device\n" +
                "localhost:5557 device\n192.0.2.7:5555 device\nserial123 device\n";
            expect(string.Join(",", AdbClient.ParseDevices(devices)) ==
                "emulator-5554,127.0.0.1:5555,localhost:5557", "online local emulators only, no duplicates");
            foreach (string serial in new[] { null, "", "emulator-x", "emulator-0", "emulator-1 -d",
                       "localhost:65536", "emulator-5554\n", "192.0.2.1:5555", "127.0.0.1:5555 shell" })
                expect(!AdbClient.ValidSerial(serial), "reject malformed and remote ADB targets");
            expect(AdbClient.ValidHost("proxy.example.test") && AdbClient.ValidHost(Address), "simple host values");
            expect(AdbClient.ValidValue(Proxy, ":0") && AdbClient.ValidValue(Proxy, Target), "proxy values");
            foreach (string input in new[] { "a:0", "a:65536", "a:123\n", "localhost:123;id", "a:1 b", "a:x" })
                expect(!AdbClient.ValidValue(Proxy, input), "reject malformed proxy arguments");
            expect(!AdbClient.ValidValue("unknown_key", ""), "ADB keys restricted");
            expect(!AdbClient.ValidValue(Pac, "http://example.test/pac"), "no PAC URL interpolation");
            const string wifi = "Active default network: 100\n  NetworkAgentInfo [WIFI () - 100] " +
                "CONNECTED/CONNECTED HttpProxy: [192.0.2.17] 8888 xl=[]\n";
            expect(AdbClient.ParseWifiHost(wifi) == Address, "active Wi-Fi proxy address");
            expect(AdbClient.ParseWifiHost(wifi.Replace("network: 100", "network: 101")) == "", "inactive Wi-Fi ignored");
            expect(AdbClient.ParseWifiHost(wifi.Replace("WIFI", "MOBILE")) == "", "non Wi-Fi ignored");
            expect(AdbClient.ParseWifiHost(wifi + wifi.Replace(Address, "192.0.2.21")) == "", "ambiguous Wi-Fi ignored");
            expect(EmulatorOptions.IsIPv4(Address), "proxy IPv4 accepted");
            foreach (string input in new[] { "", "localhost", "127.0.0.1", "127.22.0.1", "224.0.0.1",
                       "0.1.2.3", "1.2.3.456", "192.0.2.17:8888", "192.0.2.1 shell" })
                expect(!EmulatorOptions.IsIPv4(input), "invalid host for emulator");
        }

        static void SharedCases(Action<bool, string> expect, EmulatorOptions config, string journal) {
            foreach (var old in new[] { "null", "", ":0", "proxy.example.test:3128", "split" }) {
                var device = new Device();
                if (old == "split") {
                    device.Put(Host, "proxy.example.test");
                    device.Put(Port, "3128");
                } else if (old != "null") device.Put(Proxy, old);
                var before = device.Snapshot();
                var lease = new ProxyLease(config, CapturePort, journal, device);
                lease.Apply();
                expect(device.Get(Proxy) == Target && device.Get(Host) == Address && device.Get(Port) == "18888",
                    "temporary proxy and split fields applied");
                expect(File.Exists(journal), "recovery state remains until exit");
                int writes = device.Writes;
                lease.Apply();
                expect(device.Writes == writes, "script restart does not overwrite saved proxy");
                lease.Finish();
                expect(device.Snapshot() == before, "all five proxy keys restored for " + old);
                expect(!File.Exists(journal), "normal exit clears journal");
            }
            var same = new Device();
            same.Put(Proxy, Target);
            var existing = new ProxyLease(config, CapturePort, journal, same);
            existing.Apply();
            existing.Finish();
            expect(same.Writes == 1 && !File.Exists(journal), "existing target left alone");

            var conflict = new Device();
            conflict.Put(Proxy, "proxy.example.test:3128");
            conflict.Put(Port, "8080");
            var inconsistent = new ProxyLease(config, CapturePort, journal, conflict);
            expect(Throws(inconsistent.Apply) && conflict.Writes == 2 && !File.Exists(journal),
                "conflicting legacy and framework proxy left alone");

            foreach (var key in new[] { Bypass, Pac }) {
                var device = new Device();
                device.Put(key, key == Pac ? "http://example.test/proxy.pac" : "test.example");
                int writes = device.Writes;
                var lease = new ProxyLease(config, CapturePort, journal, device);
                expect(Throws(lease.Apply) && device.Writes == writes, "leave complex proxy settings untouched");
                expect(!File.Exists(journal), "unsupported configuration not recorded as an active lease");
            }
        }

        static void RecoveryCases(Action<bool, string> expect, EmulatorOptions config, string journal) {
            var device = new Device { Id = Other };
            var lease = new ProxyLease(config, CapturePort, journal, device);
            expect(Throws(lease.Apply) && device.Writes == 0 && !File.Exists(journal), "reject reassigned serial on startup");

            device = new Device { FailAfterPut = true };
            var initial = device.Snapshot();
            lease = new ProxyLease(config, CapturePort, journal, device);
            expect(Throws(lease.Apply), "uncertain device write reported");
            expect(device.Snapshot() == initial && !File.Exists(journal), "rollback after partially successful write");
            lease.Apply();
            expect(device.Get(Proxy) == Target && File.Exists(journal), "retry after rollback");
            device.FailAfterPut = true;
            expect(Throws(lease.Finish) && File.Exists(journal), "interrupted restore is recoverable");
            expect(ProxyLease.Recover(config, journal, device) && device.Snapshot() == initial &&
                !File.Exists(journal), "finish restoring a partially cleared proxy");

            device = new Device();
            device.Put(Proxy, "192.0.2.30:9000");
            initial = device.Snapshot();
            lease = new ProxyLease(config, CapturePort, journal, device);
            lease.Apply();
            int writes = device.Writes;
            device.Offline = true;
            expect(Throws(lease.Finish) && File.Exists(journal), "offline exit preserves journal");
            expect(Throws(delegate { ProxyLease.Recover(config, journal, device); }) && File.Exists(journal),
                "recovery fails closed while offline");
            device.Offline = false;
            device.Id = Other;
            expect(Throws(delegate { ProxyLease.Recover(config, journal, device); }) &&
                File.Exists(journal) && device.Writes == writes, "never restore to another emulator");
            device.Id = Instance;
            expect(ProxyLease.Recover(config, journal, device) && device.Snapshot() == initial &&
                !File.Exists(journal), "retry after original emulator returns");

            device = new Device();
            lease = new ProxyLease(config, CapturePort, journal, device);
            lease.Apply();
            var second = new ProxyLease(config, CapturePort + 1, journal, device);
            expect(Throws(second.Apply) && device.Get(Proxy) == Target, "pending journal cannot be replaced");
            device.Id = Other;
            expect(Throws(lease.Apply), "recheck device identity on script restart");
            device.Id = Instance;
            device.Put(Proxy, "192.0.2.20:9001");
            expect(Throws(lease.Apply) && device.Get(Proxy) == "192.0.2.20:9001",
                "do not claim successful sync after external change on restart");
            string external = device.Snapshot();
            writes = device.Writes;
            expect(!ProxyLease.Recover(config, journal, device), "report externally changed proxy");
            expect(device.Snapshot() == external && writes == device.Writes && !File.Exists(journal),
                "external proxy retained without stale journal");
        }

        internal static void Run(Action<bool, string> expect) {
            Parse(expect);
            string temp = Path.Combine(Path.GetTempPath(), "MitmDesk-checks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try {
                string path = Path.Combine(temp, "options.txt");
                string journal = Path.Combine(temp, "lease.txt");
                expect(EmulatorOptions.Load(path) == null, "no emulator linked on first launch");
                var options = new EmulatorOptions(true, @"C:\Android SDK\platform-tools\adb.exe",
                    "emulator-5554", Address, Instance);
                options.Save(path);
                var loaded = EmulatorOptions.Load(path);
                expect(loaded != null && loaded.Enabled && loaded.Exe == options.Exe &&
                    loaded.Host == Address && loaded.Serial == options.Serial && loaded.DeviceId == Instance,
                    "emulator settings round trip");
                new EmulatorOptions(false, options.Exe, options.Serial, Address, Instance).Save(path);
                var disabled = EmulatorOptions.Load(path);
                expect(!disabled.Enabled, "explicit opt-out persists");
                var offline = new Device { Offline = true };
                var lease = new ProxyLease(disabled, CapturePort, journal, offline);
                lease.Apply();
                lease.Finish();
                expect(offline.Writes == 0 && !File.Exists(journal), "disabled sync does not require ADB");
                SharedCases(expect, loaded, journal);
                RecoveryCases(expect, loaded, journal);
            } finally { Directory.Delete(temp, true); }
        }
    }
}
