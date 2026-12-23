using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LessRetardedFileManager;

/// <summary>
/// Dev-path self-update. The app copies itself to a helper exe under
/// the app dir, starts that copy detached, saves the session, and
/// closes. The helper waits for the exact old PID, runs git pull
/// --ff-only, publishes to a fresh temp folder, and swaps the
/// canonical exe only after a successful build. Every failure path
/// keeps the old canonical exe and relaunches it when it is not
/// already running. It never resets, stashes, or deletes repo work,
/// so unrelated dirty files can only make the pull fail safe.
/// </summary>
public static class SelfUpdate
{
    public const string RepoDir = @"C:\Users\llm_development\less-retarded-file-manager";
    public const string DefaultGitExe = @"C:\Program Files\Git\cmd\git.exe";
    public const string DefaultDotnetExe = @"C:\Program Files\dotnet\dotnet.exe";

    public sealed class Options
    {
        public string Repo = RepoDir;
        public string CanonicalExe = string.Empty;
        public string AppDir = string.Empty;
        public string LogPath = string.Empty;
        public string GitExe = DefaultGitExe;
        public string DotnetExe = DefaultDotnetExe;
        public int WaitPid;
        public int WaitSeconds = 60;
        public bool Relaunch = true;
    }


    public static UpdateMode ResolvedMode()
    {
        string exe = Environment.ProcessPath ?? string.Empty;
        return UpdateModeResolver.Resolve(AppPaths.AppDir, exe,
            DefaultGitExe, DefaultDotnetExe);
    }

    // One U button. Explicit config wins, then detection, then
    // binary. Dev: git pull --ff-only + rebuild. Binary: public
    // GitHub Release, mandatory SHA256, version compare refusing
    // same/downgrade, staged swap with rollback. State is saved
    // by the caller before this runs and lives in AppPaths.AppDir.
    public static async void TryStart(Form owner)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.AppDir);
            if (ResolvedMode() == UpdateMode.Dev)
            {
                if (TryStartHelper(out string error)) owner.Close();
                else MessageBox.Show(owner,
                    "Update could not start: " + error,
                    "Less Retarded File Manager");
                return;
            }
            owner.Text = "Less Retarded File Manager - checking for update...";
            BinaryUpdate.ReleaseInfo? release =
                await BinaryUpdate.CheckLatestAsync(AppPaths.AppDir);
            if (release == null)
                throw new InvalidOperationException(
                    "No usable release package found on GitHub.");
            if (BinaryUpdate.CompareVersions(release.Version,
                    BinaryUpdate.CurrentVersion) <= 0)
            {
                MessageBox.Show(owner,
                    "Already on the latest version (" +
                    BinaryUpdate.CurrentVersion + "). Nothing changed.",
                    "Less Retarded File Manager");
                owner.Text = MainForm.WindowTitle;
                return;
            }
            BinaryUpdate.StagedUpdate staged =
                await BinaryUpdate.DownloadAndStageAsync(release,
                    AppPaths.AppDir,
                    msg => owner.Text =
                        "Less Retarded File Manager - " + msg);
            if (BinaryUpdate.TryStartApplyHelper(staged, out string err))
                owner.Close();
            else
                MessageBox.Show(owner,
                    "Update downloaded and verified but could not start: " +
                    err + ". Nothing changed.",
                    "Less Retarded File Manager");
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner,
                "Update did not happen: " + ex.Message +
                " Nothing changed.",
                "Less Retarded File Manager");
            owner.Text = MainForm.WindowTitle;
        }
    }

    public static bool TryStartHelper(out string error)
    {
        error = string.Empty;
        try
        {
            string canonical = Environment.ProcessPath ?? string.Empty;
            if (canonical.Length == 0 || !File.Exists(canonical))
            {
                error = "current exe path not found";
                return false;
            }
            string appDir = AppPaths.AppDir;
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string updateDir = Path.Combine(appDir, "update");
            string logsDir = AppPaths.LogsDir(appDir);
            Directory.CreateDirectory(updateDir);
            Directory.CreateDirectory(logsDir);
            string helper = Path.Combine(updateDir, "LessRetardedFileManager-updater-" + stamp + ".exe");
            File.Copy(canonical, helper, overwrite: true);
            string log = Path.Combine(logsDir, "update-" + stamp + ".log");

            var start = new ProcessStartInfo(helper)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = updateDir
            };
            start.ArgumentList.Add("--self-update");
            start.ArgumentList.Add("--repo"); start.ArgumentList.Add(RepoDir);
            start.ArgumentList.Add("--canonical"); start.ArgumentList.Add(canonical);
            start.ArgumentList.Add("--app-dir"); start.ArgumentList.Add(appDir);
            start.ArgumentList.Add("--log"); start.ArgumentList.Add(log);
            start.ArgumentList.Add("--wait-pid"); start.ArgumentList.Add(Environment.ProcessId.ToString());
            Process.Start(start);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static int RunFromArgs(string[] args)
    {
        var options = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : string.Empty;
            switch (args[i])
            {
                case "--repo": options.Repo = Next(); break;
                case "--canonical": options.CanonicalExe = Next(); break;
                case "--app-dir": options.AppDir = Next(); break;
                case "--log": options.LogPath = Next(); break;
                case "--git": options.GitExe = Next(); break;
                case "--dotnet": options.DotnetExe = Next(); break;
                case "--wait-pid": int.TryParse(Next(), out options.WaitPid); break;
                case "--wait-seconds": int.TryParse(Next(), out options.WaitSeconds); break;
                case "--no-relaunch": options.Relaunch = false; break;
            }
        }
        return Run(options);
    }

    public static int Run(Options o)
    {
        if (o.AppDir.Length == 0) o.AppDir = AppPaths.AppDir;
        if (o.LogPath.Length == 0)
            o.LogPath = Path.Combine(AppPaths.LogsDir(o.AppDir),
                "update-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
        Directory.CreateDirectory(Path.GetDirectoryName(o.LogPath) ?? o.AppDir);
        void Log(string text)
        {
            try
            {
                File.AppendAllText(o.LogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + text + "\r\n",
                    Encoding.UTF8);
            }
            catch { }
        }

        Log("self-update start repo=" + o.Repo + " canonical=" + o.CanonicalExe +
            " waitPid=" + o.WaitPid + " git=" + o.GitExe + " dotnet=" + o.DotnetExe);
        bool oldStillRunning = false;
        try
        {
            if (o.CanonicalExe.Length == 0 || !File.Exists(o.CanonicalExe))
                throw new InvalidOperationException("canonical exe missing: " + o.CanonicalExe);
            if (!Directory.Exists(o.Repo))
                throw new InvalidOperationException("repo missing: " + o.Repo);

            if (o.WaitPid > 0)
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(Math.Max(1, o.WaitSeconds));
                while (IsRunning(o.WaitPid) && DateTime.UtcNow < deadline)
                    Thread.Sleep(200);
                oldStillRunning = IsRunning(o.WaitPid);
                if (oldStillRunning)
                    throw new TimeoutException("old app PID " + o.WaitPid +
                        " did not exit within " + o.WaitSeconds + " seconds; leaving it running");
                Log("old app exited");
            }

            int pull = RunLogged(Log, o.GitExe,
                new[] { "-C", o.Repo, "pull", "--ff-only" }, o.Repo, 180);
            if (pull != 0)
                throw new InvalidOperationException("git pull --ff-only failed with exit " + pull +
                    "; no reset, stash, or delete attempted");

            EnsureFonts(o.Repo, Log);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            string publishDir = Path.Combine(o.AppDir, "update", "publish-" + stamp);
            Directory.CreateDirectory(publishDir);
            string project = Path.Combine(o.Repo, "src", "LessRetardedFileManager",
                "LessRetardedFileManager.csproj");
            int build = RunLogged(Log, o.DotnetExe, new[]
            {
                "publish", project, "-c", "Release", "-r", "win-x64",
                "--self-contained", "true", "-p:PublishSingleFile=true", "-o", publishDir
            }, o.Repo, 600);
            string built = Path.Combine(publishDir, "LessRetardedFileManager.exe");
            if (build != 0)
                throw new InvalidOperationException("dotnet publish failed with exit " + build);
            if (!File.Exists(built) || new FileInfo(built).Length == 0)
                throw new InvalidOperationException("publish produced no exe: " + built);
            Log("build verified exe=" + built + " bytes=" + new FileInfo(built).Length);

            SwapCanonical(built, o.CanonicalExe, Log);
            CopyFonts(publishDir, Path.GetDirectoryName(o.CanonicalExe) ?? o.Repo, Log);
            Log("self-update success");
            Relaunch(o, Log, oldStillRunning);
            return 0;
        }
        catch (Exception ex)
        {
            Log("self-update FAILED: " + ex);
            Log("old canonical preserved: " + o.CanonicalExe);
            Relaunch(o, Log, oldStillRunning);
            return 1;
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch { return false; }
    }

    private static void Relaunch(Options o, Action<string> log, bool oldStillRunning)
    {
        if (!o.Relaunch) { log("relaunch disabled by option"); return; }
        if (oldStillRunning) { log("old app still running; no duplicate launched"); return; }
        try
        {
            if (!File.Exists(o.CanonicalExe))
            {
                log("RELAUNCH IMPOSSIBLE, canonical missing: " + o.CanonicalExe);
                return;
            }
            Process.Start(new ProcessStartInfo(o.CanonicalExe)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(o.CanonicalExe) ?? o.Repo
            });
            log("relaunched " + o.CanonicalExe);
        }
        catch (Exception ex) { log("relaunch failed: " + ex); }
    }

    private static void SwapCanonical(string built, string canonical, Action<string> log)
    {
        string dir = Path.GetDirectoryName(canonical) ?? string.Empty;
        string incoming = Path.Combine(dir, "LessRetardedFileManager.update-incoming.exe");
        string backup = Path.Combine(dir, "LessRetardedFileManager.previous.exe");
        File.Copy(built, incoming, overwrite: true);
        if (new FileInfo(incoming).Length != new FileInfo(built).Length)
            throw new IOException("incoming exe size mismatch");
        File.Copy(canonical, backup, overwrite: true);
        try
        {
            File.Move(incoming, canonical, overwrite: true);
        }
        catch
        {
            if (!File.Exists(canonical) && File.Exists(backup))
                File.Copy(backup, canonical);
            throw;
        }
        log("swapped canonical bytes=" + new FileInfo(canonical).Length + " backup=" + backup);
    }

    private static void EnsureFonts(string repo, Action<string> log)
    {
        try
        {
            string fonts = Path.Combine(repo, "src", "LessRetardedFileManager", "fonts");
            foreach (string name in new[]
            {
                "BigShouldersStencilDisplay-Light.ttf",
                "BigShouldersStencilDisplay-Regular.ttf"
            })
            {
                string ttf = Path.Combine(fonts, name);
                string b64 = ttf + ".b64";
                if (!File.Exists(ttf) && File.Exists(b64))
                {
                    File.WriteAllBytes(ttf,
                        Convert.FromBase64String(File.ReadAllText(b64)));
                    log("decoded font from base64: " + name);
                }
            }
        }
        catch (Exception ex) { log("font decode skipped: " + ex.Message); }
    }

    private static void CopyFonts(string fromDir, string toDir, Action<string> log)
    {
        try
        {
            string srcDir = Path.Combine(fromDir, "fonts");
            if (!Directory.Exists(srcDir)) return;
            string dstDir = Path.Combine(toDir, "fonts");
            Directory.CreateDirectory(dstDir);
            foreach (string f in Directory.GetFiles(srcDir))
                File.Copy(f, Path.Combine(dstDir, Path.GetFileName(f)),
                    overwrite: true);
            log("fonts copied");
        }
        catch (Exception ex) { log("fonts copy skipped: " + ex.Message); }
    }

    private static int RunLogged(Action<string> log, string exe, IEnumerable<string> args,
        string workingDir, int timeoutSeconds)
    {
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDir
        };
        var shown = new List<string>();
        foreach (string arg in args) { start.ArgumentList.Add(arg); shown.Add(arg); }
        log("run: " + exe + " " + string.Join(" ", shown));
        using Process process = Process.Start(start)
            ?? throw new InvalidOperationException("could not start " + exe);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutSeconds * 1000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            log("TIMEOUT after " + timeoutSeconds + " seconds: " + exe);
            return 124;
        }
        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (stdout.Length > 0) log("stdout:\r\n" + stdout.TrimEnd());
        if (stderr.Length > 0) log("stderr:\r\n" + stderr.TrimEnd());
        log("exit=" + process.ExitCode + " " + exe);
        return process.ExitCode;
    }
}
