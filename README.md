# Less Retarded File Manager

House disk search that reads the NTFS Master File Table directly
instead of walking folders and asking Windows about every file
like it is 1997. Search is the superpower inside a file manager replacement. Built to impress Elliott.
the scan counter is the demo.

Style (Build 4, Penny 2026-12-23): monochrome dark kawaii
transparent plum, after penny-marie-notes and Immutable
Clipboard, slightly less transparent than Clipboard (0.88
opacity, LRP-ghost territory). No bright colors, no tab
rainbow: deep plum wash, pale lavender-grey text, muted plum
borders, one soft plum accent, rounded buttons, sparse
sparkles.

## Run

Double-click run.bat, or:

    publish\LessRetardedFileManager.exe

Runs as administrator on purpose: raw volume access needs it.
Read-only. There is no delete button in v1 and that is deliberate.

Pick a drive and the index loads. First run scans the whole
drive in seconds; after that the index persists per drive in
%LOCALAPPDATA%\LessRetardedFileManager\index, so relaunch is
instant and the NTFS USN journal differential catches up
creates, deletes, renames, and resizes since last run. The
rail shows index age and source (fresh scan, cached + USN
delta with counts, or journal-wrapped full rescan). Live
refresh runs every 5 seconds and on window focus. REFRESH
button forces a differential; Shift-click forces a full MFT
rescan. If the USN journal wrapped or reset, the app says so
and rescans automatically. One index feeds every tab.

Tabs (Build 5, Penny 2026-12-26). Opens with three: QUAD,
SEARCH, TREESIZE.

- QUAD: Q-DIR style four panes, each own path, history, and
  selection. Drag files between panes to copy (never move,
  never delete). Make as many Quad tabs as you want with
  + QUAD or Ctrl+T and switch between layouts.
- SEARCH: instant filename search over the whole drive,
  filters, top files/folders, size map. + SEARCH or
  Ctrl+Shift+S.
- TREESIZE: disk usage on the same index. Whole drive by
  default, treemap top-left, clicked folder top-right,
  largest files top 500, biggest folders, file-types
  breakdown below. + TREESIZE or Ctrl+Shift+T.

Right-click a tab to rename (or F2), close, recolor, or make
another tab. Tabs, pane paths, and titles restore on restart
and survive U updates. Before the first scan, quad panes list
real folders live; after SCAN they list from RAM with folder
size rollups.

## Appearance

APPEARANCE button on the rail, immutable-clipboard / Penny
Marie Notes house style: transparency slider with presets
(Clipboard ghost 70%, house plum 88%, solid), full color
picking for text, background, panels, and accent, and
picture-mapped text plus picture-mapped background (stretch,
tile, or center), all with live preview on the real window.
Cancel restores the previous theme exactly. House plum is
the default and one click away. Settings persist in
%LOCALAPPDATA%\LessRetardedFileManager\theme.json and survive
U updates. Low-contrast picks warn (protan rule) but still
apply if Penny wants them.

## Install (Elliott, no build environment)

Download LessRetardedFileManager-Setup-v0.1.3.exe from GitHub
Releases and run it, or unzip the portable zip and run
install.bat. Installs per-user, Start Menu group "Penny
Admixture", optional Desktop shortcut. SmartScreen may warn
because the exe is unsigned: More info, then Run anyway.

Admin carve-out, declared: this app requires administrator at
runtime because raw NTFS volume access needs it. The installer
itself does not need admin to place files.

## U button (house binary-U standard)

One U button. Explicit config wins
(%LOCALAPPDATA%\LessRetardedFileManager\update-mode.txt:
auto, dev, or binary; installer writes binary), then detection
(exe inside a git checkout with git and dotnet = dev), then
binary. Dev path: git pull --ff-only, rebuild, swap only on
success. Binary path: public GitHub Release download,
mandatory SHA256 verification, version compare refusing same
or downgrade, staged swap with .previous.exe backup and
rollback, tabs kept. State lives in
%LOCALAPPDATA%\LessRetardedFileManager, outside the install
folder. No token, ever.

## Headless (Finn operates it)

    LessRetardedFileManager.exe --scan C --json
    LessRetardedFileManager.exe --scan C --search kerbal --top 20
    LessRetardedFileManager.exe --scan C --benchmark-walk "C:\Users"

## How it works

Open \\.\C: raw, parse the NTFS boot sector, follow the $MFT
data runs, stream FILE records with fixup validation, parse
$FILE_NAME and $DATA attributes, rebuild the tree in RAM.
Hard links count space once. Alternate data streams are summed
and listed. Sparse and compressed files report honest allocated
size from the attribute header. Resident data reports logical
size with zero allocated clusters.

## House UI

Ghost shell, wash, and DWM title bar transplanted from Less
Retarded PowerShell. Build 2 readability fix: solid wash at
0.97 opacity, no see-through soup; full-width search row;
columns share the real list width at any DPI. Orange rail, deep blue, and Big
Shoulders Stencil Display bundled font from the goose-qt popup.
Protan-safe accents; labels carry meaning, never color alone.

## Tests

    dotnet run --project tests\LessRetardedFileManager.Tests
    dotnet run --project test\BinaryUpdateTest

Synthetic NTFS records: data-run decoding, record parsing,
fixup corruption rejection, hard-link rollup, search/filter/sort,
orphan and cycle paths, ADS and sparse handling.
