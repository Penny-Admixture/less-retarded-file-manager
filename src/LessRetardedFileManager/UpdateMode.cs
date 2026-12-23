// House updater standard (Penny, 2026-12-23): one U button,
// explicit config wins, then detection, then binary.
// Config: %LOCALAPPDATA%\LessRetardedFileManager\update-mode.txt containing
// exactly one of: auto | dev | binary
// Installer writes "binary". Developer checkout may write "dev".
// Missing/invalid file = auto. Auto: exe inside a git checkout
// (any ancestor .git, not one hardcoded path) AND git + build
// tool present = dev pull/rebuild. Anything else = binary
// GitHub Releases update. Tooltip/label shows resolved mode.
using System;
using System.IO;

namespace LessRetardedFileManager;

public enum UpdateMode { Dev, Binary }

public static class UpdateModeResolver
{
    public static string ConfigPath(string appDataDir) =>
        Path.Combine(appDataDir, "update-mode.txt");

    public static string ReadExplicit(string appDataDir)
    {
        try
        {
            string p = ConfigPath(appDataDir);
            if (!File.Exists(p)) return "auto";
            string v = File.ReadAllText(p).Trim().ToLowerInvariant();
            return v is "dev" or "binary" ? v : "auto";
        }
        catch { return "auto"; }
    }

    public static bool HasGitAncestor(string exePath)
    {
        try
        {
            DirectoryInfo? d = new FileInfo(Path.GetFullPath(exePath)).Directory;
            while (d != null)
            {
                if (Directory.Exists(Path.Combine(d.FullName, ".git"))) return true;
                d = d.Parent;
            }
        }
        catch { }
        return false;
    }

    public static UpdateMode Resolve(string appDataDir, string exePath,
        string gitExe, string buildToolExe)
    {
        string explicitMode = ReadExplicit(appDataDir);
        if (explicitMode == "dev") return UpdateMode.Dev;
        if (explicitMode == "binary") return UpdateMode.Binary;
        bool dev = HasGitAncestor(exePath)
            && File.Exists(gitExe) && File.Exists(buildToolExe);
        return dev ? UpdateMode.Dev : UpdateMode.Binary;
    }
}
