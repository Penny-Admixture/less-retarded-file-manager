using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LessRetardedFileManager;

// Tab types (Penny 2026-12-26): Quad is the Q-DIR four-pane
// layout, Search is instant MFT filename search, TreeSize is
// the disk-usage view folded in from the treesize app. Pure
// session logic, no WinForms, so tests cover it headless.
public enum TabKind { Quad, Search, TreeSize }

public sealed class TabSessionState
{
    public TabKind Kind { get; set; } = TabKind.Quad;
    public string Title { get; set; } = "";
    public string Drive { get; set; } = "C";
    public string ColorHex { get; set; } = "#6D4C9F";
    // Quad: exactly four pane paths. Search: one browsed path.
    // TreeSize: one root path ("" = whole drive).
    public List<string> Paths { get; set; } = new List<string>();
    public string Query { get; set; } = "";

    public static TabSessionState Quad(string drive, IEnumerable<string>? paths = null)
    {
        // Quad panes are per-drive paths; ALL has no pane root.
        if (AllDrives.IsAll(drive)) drive = "C";
        var state = new TabSessionState
        {
            Kind = TabKind.Quad,
            Title = "QUAD",
            Drive = drive,
        };
        if (paths != null) state.Paths.AddRange(paths);
        while (state.Paths.Count < 4) state.Paths.Add(drive + ":\\");
        if (state.Paths.Count > 4) state.Paths.RemoveRange(4, state.Paths.Count - 4);
        return state;
    }

    public static TabSessionState Search(string drive, string path = "", string query = "") =>
        new TabSessionState
        {
            Kind = TabKind.Search,
            Title = "SEARCH",
            Drive = drive,
            Paths = new List<string> { path },
            Query = query,
        };

    public static TabSessionState TreeSize(string drive, string rootPath = "") =>
        new TabSessionState
        {
            Kind = TabKind.TreeSize,
            Title = "TREESIZE",
            Drive = drive,
            Paths = new List<string> { rootPath },
        };

    // Repair hand-edited or older state so restore never crashes:
    // quad always four panes, others at least one path slot.
    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Drive)) Drive = "C";
        Drive = Drive.Trim().TrimEnd(':', '\\').ToUpperInvariant();
        if (Drive.Length == 0) Drive = "C";
        // ALL is valid for Search/TreeSize, never for Quad.
        if (Kind == TabKind.Quad && AllDrives.IsAll(Drive))
            Drive = "C";
        Paths ??= new List<string>();
        if (Kind == TabKind.Quad)
        {
            for (int i = 0; i < Paths.Count; i++)
                if (string.IsNullOrWhiteSpace(Paths[i])) Paths[i] = Drive + ":\\";
            while (Paths.Count < 4) Paths.Add(Drive + ":\\");
            if (Paths.Count > 4) Paths.RemoveRange(4, Paths.Count - 4);
        }
        else if (Paths.Count == 0) Paths.Add("");
        Title ??= "";
        Query ??= "";
        ColorHex ??= "#6D4C9F";
    }
}

public sealed class SessionState
{
    public List<TabSessionState> Tabs { get; set; } = new List<TabSessionState>();
    public int SelectedIndex { get; set; }

    // Penny default: four-panel tab, search tab, treesize tab.
    public static SessionState Default(string drive = "C") => new SessionState
    {
        Tabs = new List<TabSessionState>
        {
            TabSessionState.Quad(drive),
            TabSessionState.Search(drive),
            TabSessionState.TreeSize(drive),
        },
        SelectedIndex = 0,
    };

    public void Normalize()
    {
        Tabs ??= new List<TabSessionState>();
        Tabs.RemoveAll(t => t == null);
        foreach (TabSessionState t in Tabs) t.Normalize();
        if (Tabs.Count == 0)
        {
            SessionState d = Default();
            Tabs = d.Tabs;
            SelectedIndex = 0;
            return;
        }
        SelectedIndex = Math.Clamp(SelectedIndex, 0, Tabs.Count - 1);
    }

    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    public string Serialize()
    {
        Normalize();
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    // Accepts Build 5 session JSON and Build 4 state (a bare list
    // of {Drive,Path,ColorHex} explorer tabs). Old tabs become
    // Search tabs; a Quad is prepended and a TreeSize appended
    // when missing, so upgrading lands on Penny's default trio
    // without losing her restored paths. Null on garbage.
    public static SessionState? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            string trimmed = json.TrimStart();
            if (trimmed.StartsWith("["))
            {
                var legacy = JsonSerializer.Deserialize<List<LegacyTab>>(json);
                if (legacy == null || legacy.Count == 0) return null;
                var session = new SessionState();
                string drive = "C";
                foreach (LegacyTab old in legacy)
                {
                    if (!string.IsNullOrWhiteSpace(old.Drive)) drive = old.Drive;
                    TabSessionState tab = TabSessionState.Search(
                        string.IsNullOrWhiteSpace(old.Drive) ? "C" : old.Drive,
                        old.Path ?? "");
                    tab.ColorHex = old.ColorHex ?? tab.ColorHex;
                    session.Tabs.Add(tab);
                }
                session.Tabs.Insert(0, TabSessionState.Quad(drive));
                session.Tabs.Add(TabSessionState.TreeSize(drive));
                session.SelectedIndex = 0;
                session.Normalize();
                return session;
            }
            SessionState? state = JsonSerializer.Deserialize<SessionState>(
                json, JsonOptions);
            if (state == null) return null;
            state.Normalize();
            return state;
        }
        catch { return null; }
    }

    private sealed class LegacyTab
    {
        public string Drive { get; set; } = "C";
        public string Path { get; set; } = "";
        public string ColorHex { get; set; } = "#6D4C9F";
    }
}
