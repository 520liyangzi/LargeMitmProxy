using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MitmDesk {
    // Only paths explicitly chosen by the user are stored. No Python is evaluated in the GUI.
    internal sealed class ScriptEntry {
        internal readonly string FileName;
        internal readonly bool Enabled;
        internal ScriptEntry(string fileName, bool enabled) {
            FileName = fileName;
            Enabled = enabled;
        }
    }

    internal static class ScriptSet {
        static readonly char[] Forbidden = { '"', '\0', '\r', '\n', '\t', '*', '?', '<', '>', '|' };

        internal static bool IsScript(string path) {
            if (string.IsNullOrEmpty(path) || path.IndexOfAny(Forbidden) >= 0 ||
                !path.EndsWith(".py", StringComparison.OrdinalIgnoreCase)) return false;
            bool local = path.Length > 3 && char.IsLetter(path[0]) && path[1] == ':' &&
                         (path[2] == '\\' || path[2] == '/') && path.IndexOf(':', 2) < 0;
            bool share = path.StartsWith(@"\\", StringComparison.Ordinal) &&
                        !path.StartsWith(@"\\.\", StringComparison.Ordinal) && !path.Contains(":");
            return local || share;
        }

        internal static string[] Active(IEnumerable<ScriptEntry> items) {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items) {
                if (!item.Enabled) continue;
                if (!IsScript(item.FileName)) throw new InvalidDataException("请选择完整的 Python 脚本路径。");
                if (seen.Add(item.FileName)) names.Add(item.FileName);
            }
            return names.ToArray();
        }

        internal static string Missing(IEnumerable<ScriptEntry> items) {
            foreach (string name in Active(items))
                if (!File.Exists(name)) return name;
            return null;
        }

        internal static List<ScriptEntry> Load(string settings) {
            var items = new List<ScriptEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(settings)) return items;
            foreach (string line in File.ReadAllLines(settings, Encoding.UTF8)) {
                if (line.Length == 0) continue;
                if (line.Length < 3 || (line[0] != '+' && line[0] != '-') || line[1] != '\t' ||
                    !IsScript(line.Substring(2))) throw new InvalidDataException("脚本列表格式无效。");
                if (seen.Add(line.Substring(2)))
                    items.Add(new ScriptEntry(line.Substring(2), line[0] == '+'));
            }
            return items;
        }

        internal static void Save(string settings, IEnumerable<ScriptEntry> items) {
            var lines = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items) {
                if (!IsScript(item.FileName)) throw new InvalidDataException("请选择 .py 文件。");
                if (seen.Add(item.FileName)) lines.Add((item.Enabled ? "+\t" : "-\t") + item.FileName);
            }
            string temp = settings + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllLines(temp, lines.ToArray(), new UTF8Encoding(false));
                if (File.Exists(settings)) File.Replace(temp, settings, null);
                else File.Move(temp, settings);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static string Switches(IEnumerable<string> paths) {
            var parts = new StringBuilder();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths) {
                // Passed directly to CreateProcessW. Quotes are illegal in Windows file names
                // and every path ends in .py, so no trailing backslash can escape a quote.
                if (!IsScript(path)) throw new InvalidDataException("脚本路径无效。");
                if (seen.Add(path)) parts.Append(" -s \"").Append(path).Append('"');
            }
            return parts.ToString();
        }
    }
}
