using System;
using System.IO;

// Product identity in one place. To rename the product, change these values;
// Build.ps1, the installer, uninstaller and resources read them from here.
internal static class Brand {
    internal const string Name = "Mây Link";
    internal const string Id = "MayLink";                 // exe, folders, registry, mutex, resource prefix
    internal const string Version = "0.6.1";
    internal const string Repository = "896588/may-ai-remote";
    internal const string LegacyId = "MayAiRemote";       // 0.4.x install migrated on first start
    internal const string LegacyName = "May AI Remote";

    internal static string Exe { get { return Id + ".exe"; } }
    internal static string Resource(string file) { return Id + "." + file.Replace('/', '.').Replace('\\', '.'); }
    internal static string Releases { get { return "https://github.com/" + Repository + "/releases"; } }
}

internal static class AppPaths {
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Brand.Id);
    internal static readonly string LegacyRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Brand.LegacyId);
    internal static readonly string Install = Path.Combine(Root, "App");
    internal static string Role {
        get {
            string path = Path.Combine(Install, "role.txt");
            return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
        }
    }
    internal static bool UseCurrentDisplay {
        get {
            string path = Path.Combine(Install, "display-source.txt");
            return File.Exists(path) && File.ReadAllText(path).Trim() == "current";
        }
    }
}
