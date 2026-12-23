using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Xml;

namespace MitmDesk {
    // Only the native WebView2 loader requires a path on disk. The managed
    // SDK assemblies are loaded once per process, straight from this EXE.
    internal static class PortableBundle {
        const string Core = "Microsoft.Web.WebView2.Core";
        const string Forms = "Microsoft.Web.WebView2.WinForms";
        const string Native = "WebView2Loader.dll";
        static readonly Lazy<Assembly> core = EmbeddedAssembly(Core);
        static readonly Lazy<Assembly> forms = EmbeddedAssembly(Forms);

        internal static void Register() {
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }

        static Stream Open(string name) {
            var stream = typeof(PortableBundle).Assembly.GetManifestResourceStream(name);
            if (stream == null) throw new InvalidDataException("程序缺少内置组件 " + name + "，请重新下载 EXE。");
            return stream;
        }

        static byte[] Read(string name) {
            using (var input = Open(name))
            using (var output = new MemoryStream()) {
                input.CopyTo(output);
                return output.ToArray();
            }
        }

        static Lazy<Assembly> EmbeddedAssembly(string name) {
            return new Lazy<Assembly>(() => Assembly.Load(Read(name + ".dll")));
        }

        static Assembly Resolve(object sender, ResolveEventArgs args) {
            var requested = new AssemblyName(args.Name);
            Assembly loaded;
            switch (requested.Name) {
                case Core: loaded = core.Value; break;
                case Forms: loaded = forms.Value; break;
                default: return null;
            }
            if (requested.Version != null && requested.Version != loaded.GetName().Version) return null;
            return loaded;
        }

        internal static string DefaultSetting(string key) {
            var config = new XmlDocument { XmlResolver = null };
            using (var input = Open("MitmDesk.exe.config")) config.Load(input);
            foreach (XmlElement entry in config.SelectNodes("/configuration/appSettings/add"))
                if (entry.GetAttribute("key") == key) return entry.GetAttribute("value");
            throw new InvalidDataException("缺少内置设置 " + key + "，请重新下载 EXE。");
        }

        internal static string PrepareNative(string data) {
            byte[] loader = Read(Native);
            string id;
            using (var sha = SHA256.Create())
                id = BitConverter.ToString(sha.ComputeHash(loader), 0, 12).Replace("-", "");
            var directory = Path.GetFullPath(Path.Combine(data, "runtime", id));
            Directory.CreateDirectory(directory);
            EnsureFile(directory, "LICENSE.txt", Read("LICENSE.txt"));
            EnsureFile(directory, "NOTICE.txt", Read("NOTICE.txt"));
            EnsureFile(directory, Native, loader);
            return directory;
        }

        static bool Matches(string path, byte[] bytes) {
            var info = new FileInfo(path);
            return info.Exists && info.Length == bytes.Length && File.ReadAllBytes(path).SequenceEqual(bytes);
        }

        // Never load a partial or stale copy. Publish the file only after
        // writing it completely, and verify its contents on every launch.
        static void EnsureFile(string directory, string name, byte[] bytes) {
            string path = Path.Combine(directory, name);
            if (Matches(path, bytes)) return;
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            } catch (IOException) {
                // A simultaneous start in another desktop session can win.
                if (!Matches(path, bytes)) throw;
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
            if (!Matches(path, bytes)) throw new IOException("无法验证内置组件 " + name + "。");
        }
    }
}
