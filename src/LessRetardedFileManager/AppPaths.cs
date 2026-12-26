using System;
using System.IO;

namespace LessRetardedFileManager;

// House standard: state outside the install folder, so a binary
// swap never touches tabs or settings.
public static class AppPaths
{
    public static string AppDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LessRetardedFileManager");

    public static string LogsDir(string appDir) => Path.Combine(appDir, "logs");

    public static string StatePath => Path.Combine(AppDir, "state.json");

    public static string ThemePath => Path.Combine(AppDir, "theme.json");

    // Build 6: persisted per-drive MFT index cache.
    public static string IndexDir => Path.Combine(AppDir, "index");
}
