using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LessRetardedFileManager;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(IntPtr hFile);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--self-update")
            return SelfUpdate.RunFromArgs(args);
        if (args.Length > 0 && args[0] == "--binary-update")
            return BinaryUpdate.RunApplyFromArgs(args);
        if (args.Length > 1 && args[0] == "--screenshot")
        {
            ApplicationConfiguration.Initialize();
            return Screenshot(args[1]);
        }
        if (args.Length > 0 && args[0].StartsWith("--"))
            return Cli.Run(args);

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    // Visual proof mode: render the real window to a PNG and
    // exit. Used to verify no clipping/overlap before release.
    private static int Screenshot(string path)
    {
        using var form = new MainForm();
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new System.Drawing.Point(-32000, -32000);
        form.Show();
        Application.DoEvents();
        System.Threading.Thread.Sleep(600);
        Application.DoEvents();
        using var bmp = new System.Drawing.Bitmap(
            form.Width, form.Height);
        form.DrawToBitmap(bmp,
            new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        form.Close();
        return 0;
    }

    internal static void AttachParentConsole()
    {
        // If stdout is already a pipe or file (Finn capturing output),
        // keep it: attaching the parent console would steal the text.
        IntPtr stdout = GetStdHandle(-11);
        uint type = stdout == IntPtr.Zero || stdout == new IntPtr(-1)
            ? 0 : GetFileType(stdout);
        const uint FileTypeDisk = 0x0001;
        const uint FileTypePipe = 0x0003;
        if (type == FileTypeDisk || type == FileTypePipe)
        {
            var writer = new System.IO.StreamWriter(
                Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(writer);
            Console.SetError(writer);
            return;
        }
        AttachConsole(-1);
    }
}

// Headless mode for Finn: prove the MFT read, search, and report
// numbers without touching the GUI.
//   LessRetardedFileManager.exe --scan C --json
//   LessRetardedFileManager.exe --scan C --search kerbal --top 20
//   LessRetardedFileManager.exe --scan C --benchmark-walk "C:\Users"
internal static class Cli
{
    public static int Run(string[] args)
    {
        Program.AttachParentConsole();
        string drive = "C";
        string? search = null;
        string? benchmarkWalk = null;
        int top = 20;
        bool json = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--scan" when i + 1 < args.Length:
                    drive = args[++i];
                    break;
                case "--search" when i + 1 < args.Length:
                    search = args[++i];
                    break;
                case "--top" when i + 1 < args.Length:
                    int.TryParse(args[++i], out top);
                    break;
                case "--benchmark-walk" when i + 1 < args.Length:
                    benchmarkWalk = args[++i];
                    break;
                case "--json":
                    json = true;
                    break;
                case "--help":
                    Console.WriteLine(
                        "LessRetardedFileManager --scan C [--json] [--search text] " +
                        "[--top N] [--benchmark-walk path]");
                    return 0;
            }
        }

        try
        {
            var scanner = new MftScanner();
            SearchIndex index = scanner.Scan(drive);
            ScanStats s = scanner.Stats;
            double totalMs = s.ScanMs + s.IndexMs;
            long recordsPerSec = (long)(s.RecordsRead /
                Math.Max(1, s.ScanMs) * 1000);

            List<Entry> shown = search != null
                ? index.Search(search, null, 0, null, SortMode.SizeDesc, top)
                : index.TopFiles(top);

            long walkMs = -1;
            long walkCount = -1;
            if (benchmarkWalk != null)
            {
                var sw = Stopwatch.StartNew();
                walkCount = 0;
                try
                {
                    foreach (string _ in System.IO.Directory.EnumerateFileSystemEntries(
                        benchmarkWalk, "*",
                        System.IO.SearchOption.AllDirectories))
                        walkCount++;
                }
                catch { /* bounded benchmark, partial count stands */ }
                sw.Stop();
                walkMs = (long)sw.Elapsed.TotalMilliseconds;
            }

            if (json)
            {
                var sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"drive\": \"" + s.Drive + "\",");
                sb.AppendLine("  \"volumeLabel\": \"" + Esc(s.VolumeLabel) + "\",");
                sb.AppendLine("  \"recordsRead\": " + s.RecordsRead + ",");
                sb.AppendLine("  \"recordsInUse\": " + s.RecordsInUse + ",");
                sb.AppendLine("  \"files\": " + index.FileCount + ",");
                sb.AppendLine("  \"folders\": " + index.FolderCount + ",");
                sb.AppendLine("  \"mftBytesRead\": " + s.MftBytesRead + ",");
                sb.AppendLine("  \"scanMs\": " + s.ScanMs.ToString("0") + ",");
                sb.AppendLine("  \"indexMs\": " + s.IndexMs.ToString("0") + ",");
                sb.AppendLine("  \"totalMs\": " + totalMs.ToString("0") + ",");
                sb.AppendLine("  \"recordsPerSec\": " + recordsPerSec + ",");
                sb.AppendLine("  \"totalAllocated\": " + index.TotalAllocated + ",");
                sb.AppendLine("  \"volumeTotalBytes\": " + s.VolumeTotalBytes + ",");
                sb.AppendLine("  \"volumeFreeBytes\": " + s.VolumeFreeBytes + ",");
                if (benchmarkWalk != null)
                {
                    sb.AppendLine("  \"benchmarkWalkPath\": \"" +
                        Esc(benchmarkWalk) + "\",");
                    sb.AppendLine("  \"benchmarkWalkEntries\": " + walkCount + ",");
                    sb.AppendLine("  \"benchmarkWalkMs\": " + walkMs + ",");
                }
                sb.AppendLine("  \"shown\": [");
                for (int i = 0; i < shown.Count; i++)
                {
                    Entry e = shown[i];
                    sb.AppendLine("    {\"name\": \"" + Esc(e.Name) +
                        "\", \"allocated\": " + e.TotalAllocated +
                        ", \"logical\": " + e.TotalLogical +
                        ", \"dir\": " + (e.IsDirectory ? "true" : "false") +
                        ", \"path\": \"" + Esc(e.Path) + "\"}" +
                        (i + 1 < shown.Count ? "," : ""));
                }
                sb.AppendLine("  ]");
                sb.AppendLine("}");
                Console.WriteLine(sb.ToString());
            }
            else
            {
                Console.WriteLine("Less Retarded File Manager - " + MainForm.BuildLabel);
                Console.WriteLine(s.Drive + ": " + s.VolumeLabel + "  " +
                    Format.Count(index.FileCount) + " files, " +
                    Format.Count(index.FolderCount) + " folders");
                Console.WriteLine("MFT " + Format.Bytes(s.MftBytesRead) +
                    " read in " + s.ScanMs.ToString("N0") + " ms (" +
                    Format.Count(recordsPerSec) + " records/sec), index " +
                    s.IndexMs.ToString("N0") + " ms, total " +
                    totalMs.ToString("N0") + " ms");
                if (benchmarkWalk != null)
                    Console.WriteLine("Recursive walk of " + benchmarkWalk +
                        ": " + Format.Count(walkCount) + " entries in " +
                        Format.Count(walkMs) + " ms (one folder tree only)");
                Console.WriteLine(search != null
                    ? "Search '" + search + "':"
                    : "Top files:");
                foreach (Entry e in shown)
                    Console.WriteLine("  " + Format.Bytes(e.TotalAllocated) +
                        "  " + e.Path);
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("SCAN FAILED: " + ex.Message);
            return 1;
        }
    }

    private static string Esc(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
