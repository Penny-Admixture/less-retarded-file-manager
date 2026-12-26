# PLAN - less-retarded-file-manager

Build 1 / v0.1.0: raw NTFS MFT scan, in-RAM index, instant
filename search, filters, top files/folders, treemap, house
ghost UI, orange rail, CLI scan/json/search mode, synthetic
parser tests. Read-only, no delete.

House binary-U standard (2026-12-23 rollout step 2): template
updater with mandatory SHA256, version compare, rollback,
state in %LOCALAPPDATA%, config override, Inno installer with
Penny Admixture Start Menu group, release workflow plus local
publish script. Admin carve-out declared in README.

Later, only if Penny asks: content search, duplicate finder,
delete to recycle bin.

Build 5 / v0.2.0 (Penny 2026-12-26 02:35 EST): tab types.
Default session = Quad (Q-DIR four-pane) + Search + TreeSize.
Multiple Quad tabs, rename/close, session restore. All tabs
share one MFT index per drive via IndexStore, no rescan per
tab. TreeSize tab folds in treesize app: whole-drive default,
largest files top 500, treemap, file-types breakdown.
Drag between quad panes copies (never moves/deletes).

Appearance (Penny 2026-12-26 02:37 EST): clipboard/notes house
style, transparency slider/presets, color first-class,
picture-mapped text and background, live preview, plum
default, theme.json persisted, protan contrast warning.

Build 6 / v0.3.0 (Penny 2026-12-26 03:06 EST): persistent
index + differential refresh. Per-drive compact binary cache
in %LOCALAPPDATA%\LessRetardedFileManager\index (versioned,
SHA-256 trailer, atomic write). Startup loads cache instantly
and shows index age/source in the rail, then USN journal
differential applies creates/deletes/renames/resizes since
the saved journal ID + next USN. Journal wrapped/reset/no
position = automatic full MFT rescan, said in the rail.
Live USN refresh every 5s and on window focus; REFRESH
button, Shift-click forces full rescan. Full scan captures
journal position before scanning and replays the delta, so
changes during the scan are not lost.

Build 7 / v0.4.0 (Penny 2026-12-26 03:09 EST): layout.
Left rail flipped horizontal into one compact top bar above
the tabs: title, drive, scan/refresh, +QUAD/+SEARCH/
+TREESIZE, appearance, index age/delta stats one line.
Tabs start at the far left, details below the top bar.
Update is the house tiny U in the upper right corner like
the other apps, big UPDATE button removed.
Jump buttons (Penny 2026-12-26 03:12 EST, experiment):
DESKTOP + PROJECTS (C:\Users\llm_development) in each quad
pane left of back/up, path box shortens, C panes only,
never non-C, history preserved so back returns.
