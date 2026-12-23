Less Retarded File Manager
==========================

A file manager whose search reads the NTFS Master File Table
directly instead of walking folders. Pick a drive, hit SCAN,
watch the whole drive index land, then search any filename
instantly. Click treemap tiles to drill into folders. Tabs
work like Less Retarded PowerShell. Read-only: there is no
delete button, on purpose.

Install: run LessRetardedFileManager-Setup-v0.1.2.exe, or unzip
the portable zip and run install.bat.

Administrator prompt: expected. Reading the raw drive table
needs admin rights. That is the whole trick.

SmartScreen may warn because the exe is unsigned:
More info, then Run anyway.

Updates: click the U button in the app. It downloads the new
version from GitHub Releases, verifies its checksum, swaps,
and restarts with your tabs kept. No git, no compiler.
If anything fails, the old version restarts and the app tells
you what happened in plain English.
