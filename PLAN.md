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

Later, only if Penny asks: USN journal live updates, content
search, duplicate finder, delete to recycle bin.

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
