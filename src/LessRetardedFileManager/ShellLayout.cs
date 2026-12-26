using System;

namespace LessRetardedFileManager;

// Build 7 shell geometry (Penny 2026-12-26 03:09 EST): the
// old left rail flipped horizontal into one compact top bar
// above the tabs, tabs start at the far left of the window,
// and update is the house tiny U pinned to the upper right
// corner. Pure math, no WinForms, so tests cover it headless.
public static class ShellLayout
{
    public const int TopBarHeight = 46;
    public const int TinyUSize = 30;

    public readonly struct Rect
    {
        public readonly int X, Y, W, H;
        public Rect(int x, int y, int w, int h)
        {
            X = x; Y = y; W = w; H = h;
        }
        public int Right => X + W;
        public int Bottom => Y + H;
    }

    public readonly struct Shell
    {
        public readonly Rect TopBar, Tabs, Splitter, Details;
        public Shell(Rect topBar, Rect tabs, Rect splitter,
            Rect details)
        {
            TopBar = topBar; Tabs = tabs;
            Splitter = splitter; Details = details;
        }
    }

    public static Shell Compute(int clientW, int clientH,
        double detailsRatio)
    {
        int bodyH = Math.Max(100, clientH - TopBarHeight);
        int detailsW = Math.Clamp(
            (int)(clientW * detailsRatio), 320, 440);
        int tabsW = Math.Max(200, clientW - detailsW - 6);
        return new Shell(
            new Rect(0, 0, clientW, TopBarHeight),
            new Rect(0, TopBarHeight, tabsW, bodyH),
            new Rect(tabsW, TopBarHeight, 6, bodyH),
            new Rect(tabsW + 6, TopBarHeight, detailsW, bodyH));
    }

    public readonly struct TopItems
    {
        public readonly Rect Title, Drive, Scan, NewQuad,
            NewSearch, NewTreeSize, Appearance, Stats, TinyU;
        public TopItems(Rect title, Rect drive, Rect scan,
            Rect newQuad, Rect newSearch, Rect newTreeSize,
            Rect appearance, Rect stats, Rect tinyU)
        {
            Title = title; Drive = drive; Scan = scan;
            NewQuad = newQuad; NewSearch = newSearch;
            NewTreeSize = newTreeSize;
            Appearance = appearance; Stats = stats;
            TinyU = tinyU;
        }
    }

    // Compact horizontal flow: title, drive, scan/refresh,
    // new-tab buttons, appearance, stats filling the middle,
    // tiny U at the far right. Stats hides when squeezed.
    public static TopItems ComputeTopItems(int barW)
    {
        int y = 8, h = 30, gap = 6, x = 10;
        Rect Next(int w)
        {
            var r = new Rect(x, y, w, h);
            x += w + gap;
            return r;
        }
        Rect title = Next(300);
        Rect drive = new Rect(x, y + 1, 56, 28); x += 56 + gap;
        Rect scan = Next(116);
        Rect quad = Next(92);
        Rect search = Next(108);
        Rect tree = Next(126);
        Rect appearance = Next(148);
        int uX = Math.Max(x, barW - TinyUSize - 8);
        var tinyU = new Rect(uX, y, TinyUSize, h);
        int statsW = Math.Max(0, uX - gap - x);
        var stats = new Rect(x, y, statsW, h);
        return new TopItems(title, drive, scan, quad, search,
            tree, appearance, stats, tinyU);
    }

    public static bool StatsVisible(int barW) =>
        ComputeTopItems(barW).Stats.W > 60;
}

// Quad pane jump buttons (Penny 2026-12-26 03:12 EST,
// experiment): DESKTOP and PROJECTS one-click jumps, shown
// only on C-drive panes, never on non-C panes.
public static class JumpTargets
{
    public const string ProjectsPath =
        "C:\\Users\\llm_development";

    public static bool ShowForDrive(string? drive) =>
        string.Equals(drive, "C",
            StringComparison.OrdinalIgnoreCase);

    public static bool ShowForPath(string? path) =>
        path != null && path.Length >= 2 && path[1] == ':' &&
        ShowForDrive(path.Substring(0, 1));

    public static string DesktopPath(string? specialFolder) =>
        string.IsNullOrWhiteSpace(specialFolder)
            ? "C:\\Users\\llm_development\\Desktop"
            : specialFolder;
}
