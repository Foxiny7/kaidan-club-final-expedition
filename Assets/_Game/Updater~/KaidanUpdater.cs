// KaidanUpdater.exe: the last step of the update at launch (GameUpdater in the game; the user, 2026-12-04).
// The game has put the new release's changed files together in <game>\_update\files and checked them, written
// <game>\_update\plan.txt (version, exe, then "D<tab>path" for every file the new release no longer has), copied this
// program to _update\KaidanUpdater.run.exe, started it and quit. This program waits for the game to be gone, moves the
// files in, deletes what the plan says, and starts the game again.
//
//   KaidanUpdater.run.exe --pid <game's process id> --root "<game folder>"
//
// Built by RoomServerBuild.BuildRelease with the .NET Framework's own csc (C# 5, so plain old syntax), into the release
// folder beside KaidanClub.exe. Its log: _update\updater.log.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class KaidanUpdater
{
    private const string Site = "http://47.76.40.89:7800/KaidanClub.zip";
    private static StreamWriter log;

    [STAThread]
    private static int Main(string[] args)
    {
        string root = null;
        int pid = 0;
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--root") root = args[i + 1];
            else if (args[i] == "--pid") int.TryParse(args[i + 1], out pid);
        }
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            Fail("没有找到游戏文件夹。\nThe game folder was not found.", null);
            return 2;
        }
        root = Path.GetFullPath(root);
        string work = Path.Combine(root, "_update");
        string files = Path.Combine(work, "files");
        try
        {
            log = new StreamWriter(Path.Combine(work, "updater.log"), true, new UTF8Encoding(false));
            log.AutoFlush = true;
        }
        catch (Exception) { log = null; }
        Log("start, root " + root + ", pid " + pid);

        string exe = "KaidanClub.exe";
        try
        {
            WaitFor(pid);
            string[] plan = File.ReadAllLines(Path.Combine(work, "plan.txt"), Encoding.UTF8);
            if (plan.Length >= 2 && Safe(plan[1])) exe = plan[1];
            Log("installing " + (plan.Length > 0 ? plan[0] : "?"));

            if (Directory.Exists(files))
            {
                foreach (string source in Directory.GetFiles(files, "*", SearchOption.AllDirectories))
                {
                    string relative = source.Substring(files.Length).TrimStart('\\');
                    string target = Path.Combine(root, relative);
                    Retry(delegate
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal);
                        File.Copy(source, target, true);
                    }, "copy " + relative);
                }
            }
            for (int i = 2; i < plan.Length; i++)
            {
                string line = plan[i];
                if (!line.StartsWith("D\t")) continue;
                string relative = line.Substring(2);
                if (!Safe(relative)) continue;
                string target = Path.Combine(root, relative.Replace('/', '\\'));
                if (!File.Exists(target)) continue;
                Retry(delegate
                {
                    File.SetAttributes(target, FileAttributes.Normal);
                    File.Delete(target);
                }, "delete " + relative);
            }
            Log("files in");
        }
        catch (Exception e)
        {
            Fail("更新没有完成，游戏可能无法启动。请重新下载完整游戏：\n" + Site +
                 "\n\nThe update did not finish and the game may not start. Download the whole game again:\n" + Site, e);
            return 1;
        }

        // What is left of the work (this program's own file stays until the game clears _update next time).
        try { Directory.Delete(files, true); } catch (Exception) { }
        try { Directory.Delete(Path.Combine(work, "chunks"), true); } catch (Exception) { }
        try { File.Delete(Path.Combine(work, "plan.txt")); } catch (Exception) { }

        try
        {
            ProcessStartInfo start = new ProcessStartInfo(Path.Combine(root, exe));
            start.WorkingDirectory = root;
            start.UseShellExecute = true;
            Process.Start(start);
            Log("started " + exe);
        }
        catch (Exception e)
        {
            Fail("更新已完成，但游戏没能自动启动，请手动打开 " + exe + "。\nThe update is in, but the game did not start: open " + exe + ".", e);
            return 1;
        }
        if (log != null) log.Dispose();
        return 0;
    }

    // The game quits on its own a moment after starting this; it is given a minute.
    private static void WaitFor(int pid)
    {
        if (pid <= 0) return;
        try
        {
            Process game = Process.GetProcessById(pid);
            if (!game.WaitForExit(60000)) throw new IOException("the game did not quit");
        }
        catch (ArgumentException) { }   // already gone
        Thread.Sleep(500);
    }

    // Files can stay locked a moment after the game is gone (antivirus scans, Windows' own handles).
    private static void Retry(ThreadStart action, string what)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e)
            {
                if (attempt >= 40 || !(e is IOException || e is UnauthorizedAccessException)) throw;
                if (attempt == 1) Log(what + ": " + e.Message + ", trying again");
                Thread.Sleep(250);
            }
        }
    }

    private static bool Safe(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains(":") || path.Contains("\\") || path.StartsWith("/")) return false;
        foreach (string part in path.Split('/'))
            if (part.Length == 0 || part == "." || part == "..") return false;
        return true;
    }

    private static void Log(string text)
    {
        if (log == null) return;
        try { log.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text); }
        catch (Exception) { }
    }

    private static void Fail(string text, Exception e)
    {
        Log("FAILED: " + (e != null ? e.ToString() : text));
        MessageBox.Show(text, "The Kaidan Club's Final Expedition", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
