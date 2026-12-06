using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

// Player-facing text lives in lang\vi.txt and lang\en.txt (key = text, \n for a new line).
internal static class L {
    internal static readonly string[] Languages = { "vi", "en" };
    private static Dictionary<string, string> current = new Dictionary<string, string>();
    private static Dictionary<string, string> fallback;
    internal static string Code { get; private set; }

    static L() { Use("vi"); }

    internal static void Use(string code) {
        if (Array.IndexOf(Languages, code) < 0) code = "vi";
        fallback = fallback ?? Load("vi");
        current = code == "vi" ? fallback : Load(code);
        Code = code;
    }

    internal static Dictionary<string, string> Load(string code) {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Brand.Resource("lang/" + code + ".txt"))) {
            if (stream == null) return new Dictionary<string, string>();
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return Parse(reader.ReadToEnd());
        }
    }

    internal static Dictionary<string, string> Parse(string text) {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string raw in text.Split('\n')) {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            int split = line.IndexOf(" = ", StringComparison.Ordinal);
            if (split <= 0) continue;
            map[line.Substring(0, split).Trim()] = line.Substring(split + 3).Replace("\\n", "\n").Replace("{app}", Brand.Name);
        }
        return map;
    }

    internal static string T(string key) {
        string value;
        if (current.TryGetValue(key, out value) || fallback.TryGetValue(key, out value)) return value;
        return key;
    }

    internal static string F(string key, params object[] args) { return String.Format(T(key), args); }
}
