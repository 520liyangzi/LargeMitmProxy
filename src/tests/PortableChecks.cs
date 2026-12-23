using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MitmDesk.Tests {
    // Build as a separate x64 console program. Run PortableChecks.exe <path-to-MitmDesk.exe>.
    // The child process releases LoadFrom's Windows file lock before the parent cleans up.
    static class PortableChecks {
        static void Expect(bool ok, string detail) {
            if (!ok) throw new InvalidDataException(detail);
        }

        static byte[] Resource(Assembly app, string name) {
            using (var stream = app.GetManifestResourceStream(name))
            using (var bytes = new MemoryStream()) {
                Expect(stream != null && stream.Length > 0, "Missing resource " + name);
                stream.CopyTo(bytes);
                return bytes.ToArray();
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr LoadLibraryExW(string file, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll")]
        static extern bool FreeLibrary(IntPtr module);

        static void CheckLoader(string file, byte[] dll) {
            Expect(BitConverter.ToUInt16(dll, 0) == 0x5a4d, "Missing DOS header");
            int offset = BitConverter.ToInt32(dll, 60);
            Expect(BitConverter.ToUInt32(dll, offset) == 0x4550 &&
                   BitConverter.ToUInt16(dll, offset + 4) == 0x8664, "Expected an x64 PE loader");
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            // Restrict dependency search to the loader's own directory and System32.
            IntPtr module = LoadLibraryExW(file, IntPtr.Zero, 0x100 | 0x800);
            Expect(module != IntPtr.Zero, "Cannot load native DLL");
            try {
                Expect(GetProcAddress(module, "GetAvailableCoreWebView2BrowserVersionString") != IntPtr.Zero &&
                       GetProcAddress(module, "CreateCoreWebView2EnvironmentWithOptions") != IntPtr.Zero,
                       "Missing WebView2 loader exports");
            } finally { FreeLibrary(module); }
        }

        static void Probe() {
            var app = Assembly.LoadFrom(Path.GetFullPath("MitmDesk.exe"));
            var bundle = app.GetType("MitmDesk.PortableBundle", true);
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            bundle.GetMethod("Register", flags).Invoke(null, null);
            var setting = bundle.GetMethod("DefaultSetting", flags);
            Resource(app, "MitmDesk.exe.config");
            Expect((string)setting.Invoke(null, new object[] { "sslInsecure" }) == "true" &&
                   (string)setting.Invoke(null, new object[] { "workingDirectory" }) == "%USERPROFILE%",
                   "Incorrect built-in settings");
            foreach (string suffix in new[] { "Core", "WinForms" }) {
                string name = "Microsoft.Web.WebView2." + suffix;
                Resource(app, name + ".dll");
                var reference = app.GetReferencedAssemblies().Single(a => a.Name == name);
                var dll = Assembly.Load(reference);
                Expect(dll.FullName == reference.FullName && string.IsNullOrEmpty(dll.Location),
                       "Expected embedded assembly " + name);
                Expect(ReferenceEquals(dll, Assembly.Load(reference)), "Unexpected duplicate " + name);
            }
            Console.WriteLine("PASS embedded assemblies and configuration");

            string data = Path.GetFullPath(Path.Combine("..", "用户数据"));
            Directory.CreateDirectory(data);
            var prepare = bundle.GetMethod("PrepareNative", flags);
            Func<string> provision = () => (string)prepare.Invoke(null, new object[] { data });
            string cache = provision();
            Expect(Path.IsPathRooted(cache) && Path.GetFullPath(cache).StartsWith(
                data + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "Unexpected cache path");
            const string loader = "WebView2Loader.dll";
            string file = Path.Combine(cache, loader);
            var expected = Resource(app, loader);
            foreach (string name in new[] { loader, "LICENSE.txt", "NOTICE.txt" }) {
                Expect(File.ReadAllBytes(Path.Combine(cache, name)).SequenceEqual(Resource(app, name)),
                       "Incorrect extracted file " + name);
            }
            CheckLoader(file, expected);
            File.SetLastWriteTimeUtc(file, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var prior = File.GetLastWriteTimeUtc(file);
            Expect(provision() == cache && File.GetLastWriteTimeUtc(file) == prior, "Cache not reused");
            byte[] corrupt = (byte[])expected.Clone();
            corrupt[corrupt.Length / 2] ^= 1;
            File.WriteAllBytes(file, corrupt);
            Expect(provision() == cache && File.ReadAllBytes(file).SequenceEqual(expected),
                   "Same-size corruption was not repaired");
            File.Delete(file);
            Expect(provision() == cache && File.ReadAllBytes(file).SequenceEqual(expected),
                   "Missing loader was not recreated");
            Expect(Directory.GetFileSystemEntries(".").Length == 1, "Files were added beside the EXE");
            Console.WriteLine("PASS x64 loader, notices, reuse, repair and single-file directory");
        }

        public static int Main(string[] args) {
            if (args.Length != 1) {
                Console.Error.WriteLine("Usage: PortableChecks.exe <path-to-MitmDesk.exe>");
                return 2;
            }
            if (args[0] == "--probe") {
                try { Probe(); return 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            }
            string root = Path.Combine(Path.GetTempPath(), "MitmDesk 测试 " + Guid.NewGuid().ToString("N"));
            string app = Path.Combine(root, "单文件 测试");
            Directory.CreateDirectory(app);
            try {
                File.Copy(args[0], Path.Combine(app, "MitmDesk.exe"));
                string host;
                using (var process = Process.GetCurrentProcess()) host = process.MainModule.FileName;
                bool dotnet = Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
                string prefix = dotnet ? "\"" + Assembly.GetExecutingAssembly().Location + "\" " : "";
                using (var child = Process.Start(new ProcessStartInfo(host, prefix + "--probe") {
                    UseShellExecute = false, WorkingDirectory = app
                })) {
                    child.WaitForExit();
                    return child.ExitCode;
                }
            } finally { Directory.Delete(root, true); }
        }
    }
}
