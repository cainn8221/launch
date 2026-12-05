using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class FileEntry { public string Rel; public long Bytes; }

class Game
{
    public string Key, Name, Platform, Family, Art, DirectLaunch;
    public long Bytes;
    public List<FileEntry> Launch = new List<FileEntry>();
}

static class Library
{
    static readonly Dictionary<string, string> Types = new Dictionary<string, string> { {"md","Mega Drive"}, {"gen","Mega Drive"}, {"smd","Mega Drive"}, {"32x","32X"}, {"sms","Master System"}, {"gg","Game Gear"}, {"nes","NES"}, {"sfc","SNES"}, {"smc","SNES"}, {"gb","Game Boy"}, {"gbc","Game Boy Color"}, {"gba","Game Boy Advance"}, {"n64","Nintendo 64"}, {"z64","Nintendo 64"}, {"v64","Nintendo 64"}, {"nds","Nintendo DS"}, {"3ds","Nintendo 3DS"}, {"nsp","Switch"}, {"xci","Switch"}, {"wbfs","Wii"}, {"rvz","GameCube / Wii"}, {"gcm","GameCube"}, {"pbp","PSP"}, {"cso","PSP"}, {"pce","PC Engine"}, {"a26","Atari 2600"}, {"iso","Disc image"}, {"chd","Disc image"}, {"cue","Disc image"}, {"gdi","Dreamcast"}, {"zip","Archive"}, {"7z","Archive"}, {"rar","PC"}, {"exe","PC"} };
    static readonly Regex Junk = new Regex("unins|setup|redist|crash|dxweb|dotnet|vc_?red", RegexOptions.IgnoreCase);

    static string Ext(string p) { return Path.GetExtension(p).TrimStart('.').ToLowerInvariant(); }
    static string Base(string p) { return Path.GetFileNameWithoutExtension(p); }
    static string DirOf(string p) { int i = p.LastIndexOf('/'); return i < 0 ? "" : p.Substring(0, i + 1); }
    static string FolderName(string dir) { string[] a = dir.TrimEnd('/').Split('/'); return a[a.Length - 1]; }
    static string Clean(string s) { return Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", ""); }

    // Map a platform name to a system family (Nintendo, Sega, Sony, ...).
    public static string FamilyOf(string platform)
    {
        if (String.IsNullOrEmpty(platform)) return "Other";
        string p = platform.ToLowerInvariant();
        if (p == "pc" || p == "pc games" || p == "pc-games" || p == "pc_games" || p == "computer" || p.Contains("windows")) return "PC";
        if (p == "snes" || p.Contains("super nintendo") || p.Contains("super famicom"))
            return "Super Nintendo";
        if (p.Contains("nintendo") || p == "nes" || p == "game boy" || p == "game boy color"
            || p == "game boy advance" || p == "nintendo 64" || p == "nintendo ds" || p == "nintendo 3ds"
            || p == "gamecube" || p == "wii" || p == "gamecube / wii" || p == "switch"
            || p.Contains("famicom") || p.Contains("ds") && p.Contains("nintendo"))
            return "Nintendo";
        if (p.Contains("sega") || p == "mega drive" || p == "genesis" || p == "32x" || p == "master system"
            || p == "game gear" || p == "dreamcast" || p == "saturn" || p.Contains("mega-cd") || p.Contains("sega cd"))
            return "Sega";
        if (p.Contains("sony") || p.Contains("playstation") || p == "psp" || p == "ps1" || p == "ps2" || p == "ps3"
            || p == "ps4" || p == "ps5" || p == "psx" || p == "ps vita")
            return "Sony";
        if (p.Contains("xbox") || p.Contains("microsoft")) return "Xbox";
        if (p.Contains("atari")) return "Atari";
        if (p.Contains("pc engine") || p.Contains("turbografx") || p == "nec") return "NEC";
        if (p.Contains("neo geo") || p.Contains("neogeo") || p.Contains("snk")) return "SNK";
        if (p == "disc image") return "Nintendo";
        if (p == "archive") return "Other";
        return "Other";
    }

    // If path folders name a known system, prefer that as platform for ambiguous ROMs.
    static string PlatformFromPath(string rel)
    {
        string[] parts = rel.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"nes","NES"}, {"nintendo entertainment system","NES"}, {"famicom","NES"},
            {"snes","SNES"}, {"super nintendo","SNES"}, {"super famicom","SNES"},
            {"n64","Nintendo 64"}, {"nintendo 64","Nintendo 64"},
            {"gb","Game Boy"}, {"game boy","Game Boy"}, {"gameboy","Game Boy"},
            {"gbc","Game Boy Color"}, {"game boy color","Game Boy Color"},
            {"gba","Game Boy Advance"}, {"game boy advance","Game Boy Advance"},
            {"nds","Nintendo DS"}, {"nintendo ds","Nintendo DS"}, {"ds","Nintendo DS"},
            {"3ds","Nintendo 3DS"}, {"nintendo 3ds","Nintendo 3DS"},
            {"gamecube","GameCube"}, {"ngc","GameCube"}, {"wii","Wii"},
            {"switch","Switch"}, {"nintendo switch","Switch"},
            {"mega drive","Mega Drive"}, {"genesis","Mega Drive"}, {"megadrive","Mega Drive"},
            {"master system","Master System"}, {"sms","Master System"},
            {"game gear","Game Gear"}, {"dreamcast","Dreamcast"}, {"saturn","Saturn"},
            {"ps1","PlayStation"}, {"psx","PlayStation"}, {"playstation","PlayStation"},
            {"ps2","PlayStation 2"}, {"playstation 2","PlayStation 2"},
            {"psp","PSP"}, {"ps3","PlayStation 3"},
            {"pc engine","PC Engine"}, {"turbografx","PC Engine"},
            {"atari 2600","Atari 2600"}, {"atari","Atari 2600"},
            {"xbox","Xbox"}, {"pc","PC"}, {"pc games","PC"}, {"pc-games","PC"}, {"pc_games","PC"}, {"windows","PC"}, {"win","PC"}, {"computer","PC"}, {"roms","?"}, {"games","?"}, {"more-games","?"}, {"mega","?"}
        };
        // Walk from deepest folder up
        for (int i = parts.Length - 2; i >= 0; i--)
        {
            string hit;
            if (map.TryGetValue(parts[i].Trim(), out hit) && hit != "?") return hit;
        }
        return null;
    }
    static bool IsCue(string e) { return e == "cue" || e == "gdi"; }

    public static List<FileEntry> Scan(string root)
    {
        if (!Directory.Exists(root)) throw new IOException("Cannot reach " + root + ". Check the server is on.");
        string start = root.TrimEnd('\\');
        var found = new List<FileEntry>();
        var pending = new Stack<string>();
        pending.Push(start + "\\");
        while (pending.Count > 0)
        {
            string dir = pending.Pop();
            try
            {
                var info = new DirectoryInfo(dir);
                foreach (FileSystemInfo item in info.GetFileSystemInfos())
                {
                    if (".@$#".IndexOf(item.Name[0]) >= 0) continue;
                    if ((item.Attributes & FileAttributes.Directory) != 0)
                    {
                        if ((item.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(item.FullName);
                    }
                    else
                    {
                        string rel = item.FullName.Substring(start.Length).TrimStart('\\').Replace('\\', '/');
                        found.Add(new FileEntry { Rel = rel, Bytes = ((FileInfo)item).Length });
                    }
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { if (dir == start + "\\") throw; }
        }
        // 4. GOG / Ubisoft / EA / standalone PC games via Windows Registry Uninstall keys
        try
        {
            string[] regRoots = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            foreach (string subPath in regRoots)
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(subPath))
                {
                    if (key == null) continue;
                    foreach (string subName in key.GetSubKeyNames())
                    {
                        try
                        {
                            using (var sk = key.OpenSubKey(subName))
                            {
                                if (sk == null) continue;
                                string name = sk.GetValue("DisplayName") as string;
                                string loc = sk.GetValue("InstallLocation") as string;
                                string pub = (sk.GetValue("Publisher") as string) ?? "";
                                if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(loc)) continue;
                                if (!Directory.Exists(loc)) continue;
                                bool isGameVendor =
                                    subName.EndsWith("_is1", StringComparison.OrdinalIgnoreCase) ||
                                    pub.IndexOf("GOG", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    pub.IndexOf("Ubisoft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    pub.IndexOf("Electronic Arts", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    pub.IndexOf("Bethesda", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    pub.IndexOf("Rockstar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    loc.IndexOf("\\Games\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    loc.IndexOf("\\GOG", StringComparison.OrdinalIgnoreCase) >= 0;
                                if (!isGameVendor) continue;
                                if (Junk.IsMatch(name)) continue;

                                var exes = Directory.GetFiles(loc, "*.exe", SearchOption.TopDirectoryOnly)
                                    .Where(x => !Junk.IsMatch(Path.GetFileNameWithoutExtension(x)))
                                    .OrderByDescending(x => new FileInfo(x).Length)
                                    .ToList();
                                if (exes.Count == 0) continue;
                                if (!seen.Add("reg:" + name.ToLowerInvariant())) continue;

                                long kb = 0;
                                object szObj = sk.GetValue("EstimatedSize");
                                if (szObj != null) long.TryParse(Convert.ToString(szObj), out kb);
                                found.Add(new Game
                                {
                                    Key = "pc_reg:" + name.ToLowerInvariant(),
                                    Name = BoxArt.Title(name.Trim()),
                                    Platform = "PC",
                                    Family = "PC",
                                    Bytes = kb * 1024L,
                                    DirectLaunch = exes[0],
                                    Launch = new List<FileEntry> { new FileEntry { Rel = exes[0], Bytes = kb * 1024L } }
                                });
                            }
                        }
                        catch { }
                    }
                }
            }
        }
        catch { }

        return found;
    }

    // List files from MEGA cloud via MEGAcmd (no download). Requires MEGAcmd logged in.
    public static List<FileEntry> ScanMegaCloud(string remotePath)
    {
        if (String.IsNullOrEmpty(remotePath)) throw new ArgumentException("Remote path is empty.");
        remotePath = remotePath.Replace('\\', '/').Trim();
        if (!remotePath.StartsWith("/")) remotePath = "/" + remotePath;

        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] megaDirs = new[]
        {
            Path.Combine(localApp, "MEGAcmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MEGAcmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MEGAcmd")
        };

        string megaDir = null;
        string clientExe = null;
        string findBat = null;
        foreach (string dir in megaDirs)
        {
            if (String.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            string c = Path.Combine(dir, "MEGAclient.exe");
            string b = Path.Combine(dir, "mega-find.bat");
            if (File.Exists(c) || File.Exists(b))
            {
                megaDir = dir;
                if (File.Exists(c)) clientExe = c;
                if (File.Exists(b)) findBat = b;
                break;
            }
        }

        if (megaDir == null)
            throw new IOException("MEGAcmd folder not found under %LocalAppData%\\MEGAcmd. Reinstall from https://mega.io/cmd");

        // Prefer MEGAclient.exe (avoids cmd.exe path issues). Fallback to mega-find.bat.
        string output = null, error = null;
        int exit = -1;
        Exception lastLaunch = null;

        if (clientExe != null)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = clientExe,
                    Arguments = "find \"" + remotePath + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = megaDir
                };
                using (var p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd();
                    error = p.StandardError.ReadToEnd();
                    p.WaitForExit(600000);
                    exit = p.ExitCode;
                }
            }
            catch (Exception ex) { lastLaunch = ex; output = null; }
        }

        if ((output == null || (exit != 0 && String.IsNullOrWhiteSpace(output))) && findBat != null)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = findBat,
                    Arguments = "\"" + remotePath + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = megaDir
                };
                using (var p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd();
                    error = p.StandardError.ReadToEnd();
                    p.WaitForExit(600000);
                    exit = p.ExitCode;
                }
            }
            catch (Exception ex) { lastLaunch = ex; }
        }

        if (output == null)
            throw new IOException("Could not start MEGAcmd client.\n" +
                "Folder: " + megaDir + "\n" +
                (lastLaunch != null ? lastLaunch.Message : "No client executable found."));

        string combined = (error ?? "") + "\n" + (output ?? "");
        if (combined.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0 &&
            combined.IndexOf("not logged", StringComparison.OrdinalIgnoreCase) >= 0)
            throw new IOException("MEGAcmd is not logged in. Open MEGAcmdShell, run login, then: quit --only-shell");

        if (exit != 0 && String.IsNullOrWhiteSpace(output))
            throw new IOException("MEGAcmd find failed (exit " + exit + ").\n" +
                "Path tried: " + remotePath + "\n" +
                "Make sure MEGAcmdShell is logged in, then in PowerShell run:\n" +
                "  $env:PATH += \";$env:LOCALAPPDATA\\MEGAcmd\"\n" +
                "  mega-find \"" + remotePath + "\"\n" +
                (String.IsNullOrWhiteSpace(error) ? "" : error));

        string prefix = remotePath.TrimEnd('/');
        var sizesByRel = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (clientExe != null)
        {
            try
            {
                var lsi = new ProcessStartInfo
                {
                    FileName = clientExe,
                    Arguments = "ls -l -r \"" + remotePath + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = megaDir
                };
                using (var lp = Process.Start(lsi))
                {
                    string lsOut = lp.StandardOutput.ReadToEnd();
                    lp.WaitForExit(300000);
                    string curDir = prefix;
                    using (var lr = new StringReader(lsOut ?? ""))
                    {
                        string l;
                        while ((l = lr.ReadLine()) != null)
                        {
                            string t = l.Trim();
                            if (t.Length == 0) continue;
                            if (t.EndsWith(":") && t.StartsWith("/"))
                            {
                                curDir = t.TrimEnd(':', '/');
                                continue;
                            }
                            Match m = Regex.Match(t, @"^[-d]\S*\s+\S+\s+(\d+)\s+\S+\s+\S+\s+(.+)$");
                            if (!m.Success) continue;
                            if (t.StartsWith("d")) continue;
                            long sz;
                            if (!long.TryParse(m.Groups[1].Value, out sz)) continue;
                            string itemPath = m.Groups[2].Value.Trim().Replace('\\', '/');
                            string fullRemote = itemPath.StartsWith("/") ? itemPath : (curDir + "/" + itemPath);
                            if (fullRemote.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
                            {
                                string relKey = fullRemote.Substring(prefix.Length).TrimStart('/');
                                sizesByRel[relKey] = sz;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        var found = new List<FileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = new StringReader(output ?? ""))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                line = line.Trim().Replace('\\', '/');
                if (line.Length == 0) continue;
                if (line == prefix || line == prefix + "/") continue;
                if (!line.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase) &&
                    !line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                string rel = line.Length > prefix.Length
                    ? line.Substring(prefix.Length).TrimStart('/')
                    : line;
                if (rel.Length == 0 || seen.Contains(rel)) continue;
                int slash = rel.LastIndexOf('/');
                string name = slash >= 0 ? rel.Substring(slash + 1) : rel;
                if (name.IndexOf('.') < 0) continue;
                seen.Add(rel);
                long bytes = 0;
                sizesByRel.TryGetValue(rel, out bytes);
                found.Add(new FileEntry { Rel = rel, Bytes = bytes });
            }
        }
        if (found.Count == 0)
            throw new IOException("No files found under " + remotePath +
                ". In MEGAcmdShell run: ls " + remotePath +
                "\n(Change folder / F: drive is only used for local scans, not cloud.)");
        return found;
    }

    public static void DownloadFromMega(string remotePath, string localDir)
    {
        DownloadFromMega(remotePath, localDir, 0, null);
    }

    public static void DownloadFromMega(string remotePath, string localDir, long expectedBytes, Action<int, string> onProgress)
    {
        DownloadFromMega(remotePath, localDir, expectedBytes, onProgress, null);
    }

    public static void DownloadFromMega(string remotePath, string localDir, long expectedBytes, Action<int, string> onProgress, Func<bool> isCancelled)
    {
        if (String.IsNullOrEmpty(remotePath)) throw new ArgumentException("Remote path is empty.");
        remotePath = remotePath.Replace('\\', '/').Trim();
        if (!remotePath.StartsWith("/")) remotePath = "/" + remotePath;
        localDir = Path.GetFullPath(localDir).TrimEnd('\\', '/');
        if (localDir.StartsWith("\\\\"))
            throw new IOException("MEGAcmd cannot download to a network/UNC folder (" + localDir + "). Pick a local drive folder like C:\\ or D:\\.");
        Directory.CreateDirectory(localDir);

        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] megaDirs = new[]
        {
            Path.Combine(localApp, "MEGAcmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MEGAcmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MEGAcmd")
        };

        string megaDir = null, clientExe = null, getBat = null;
        foreach (string dir in megaDirs)
        {
            if (String.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            string c = Path.Combine(dir, "MEGAclient.exe");
            string b = Path.Combine(dir, "mega-get.bat");
            if (File.Exists(c) || File.Exists(b))
            {
                megaDir = dir;
                if (File.Exists(c)) clientExe = c;
                if (File.Exists(b)) getBat = b;
                break;
            }
        }
        if (megaDir == null)
            throw new IOException("MEGAcmd folder not found under %LocalAppData%\\MEGAcmd. Reinstall from https://mega.io/cmd");

        // Clear any leftover/stuck transfers in MEGAcmdServer and stale .getxfer.*.mega temp files
        if (clientExe != null)
        {
            try
            {
                using (var cp = Process.Start(new ProcessStartInfo { FileName = clientExe, Arguments = "transfers -ca", UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = megaDir }))
                    cp.WaitForExit(5000);
            }
            catch { }
        }
        try
        {
            foreach (string stale in Directory.GetFiles(localDir, ".getxfer.*.mega", SearchOption.AllDirectories))
                try { File.Delete(stale); } catch { }
        }
        catch { }

        // Pre-fetch exact remote byte size if library entry was 0 KB
        if (expectedBytes <= 0 && clientExe != null)
        {
            try
            {
                if (onProgress != null) onProgress(0, "Checking file size on MEGA...");
                var lsi = new ProcessStartInfo
                {
                    FileName = clientExe,
                    Arguments = "ls -l -r \"" + remotePath + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = megaDir
                };
                using (var lp = Process.Start(lsi))
                {
                    string lsOut = lp.StandardOutput.ReadToEnd();
                    lp.WaitForExit(15000);
                    long sum = 0;
                    using (var lr = new StringReader(lsOut ?? ""))
                    {
                        string l;
                        while ((l = lr.ReadLine()) != null)
                        {
                            string t = l.Trim();
                            if (!t.StartsWith("-")) continue;
                            Match m = Regex.Match(t, @"^-\S*\s+\S+\s+(\d+)\s+");
                            long sz;
                            if (m.Success && long.TryParse(m.Groups[1].Value, out sz)) sum += sz;
                        }
                    }
                    if (sum > 0) expectedBytes = sum;
                }
            }
            catch { }
        }

        Func<string, string, int> runMega = delegate(string exePath, string argsStr)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = argsStr,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = localDir
            };
            var sbOut = new StringBuilder();
            var sbErr = new StringBuilder();
            int lastPctFromOut = -1;
            long prevBytes = 0;
            DateTime prevTime = DateTime.UtcNow;
            double smoothMbps = 0;
            int zeroTicks = 0;
            string transferNote = "";

            using (var p = Process.Start(psi))
            {
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (sbOut) { sbOut.AppendLine(e.Data); }
                    Match pm = Regex.Match(e.Data, @"(\d{1,3})(?:\.\d+)?\s*%");
                    if (pm.Success)
                    {
                        int parsed;
                        if (int.TryParse(pm.Groups[1].Value, out parsed)) lastPctFromOut = Math.Max(0, Math.Min(99, parsed));
                    }
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) lock (sbErr) { sbErr.AppendLine(e.Data); }
                };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                while (!p.WaitForExit(400))
                {
                    if (isCancelled != null && isCancelled())
                    {
                        try { p.Kill(); } catch { }
                        if (clientExe != null)
                        {
                            try
                            {
                                using (var cp = Process.Start(new ProcessStartInfo { FileName = clientExe, Arguments = "transfers -ca", UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = megaDir }))
                                    cp.WaitForExit(5000);
                            }
                            catch { }
                        }
                        throw new OperationCanceledException("Download canceled.");
                    }

                    if (onProgress == null) continue;
                    try
                    {
                        long curBytes = 0;
                        string curFile = Path.GetFileName(remotePath.TrimEnd('/'));
                        var filesNow = Directory.GetFiles(localDir, "*", SearchOption.AllDirectories);
                        DateTime newest = DateTime.MinValue;
                        foreach (string f in filesNow)
                        {
                            var fi = new FileInfo(f);
                            curBytes += fi.Length;
                            if (!fi.Name.StartsWith(".getxfer", StringComparison.OrdinalIgnoreCase) &&
                                !fi.Name.EndsWith(".mega", StringComparison.OrdinalIgnoreCase) &&
                                fi.LastWriteTimeUtc >= newest)
                            {
                                newest = fi.LastWriteTimeUtc;
                                curFile = fi.Name;
                            }
                        }

                        DateTime now = DateTime.UtcNow;
                        double dt = Math.Max(0.2, (now - prevTime).TotalSeconds);
                        double instMbps = Math.Max(0, (curBytes - prevBytes) / 1048576.0 / dt);
                        smoothMbps = smoothMbps <= 0.01 ? instMbps : (0.2 * instMbps + 0.8 * smoothMbps);
                        double mbps = smoothMbps;
                        if (curBytes == prevBytes) zeroTicks++;
                        else { zeroTicks = 0; transferNote = ""; }
                        prevBytes = curBytes;
                        prevTime = now;

                        if (zeroTicks >= 12 && zeroTicks % 12 == 0 && clientExe != null)
                        {
                            try
                            {
                                using (var tp = Process.Start(new ProcessStartInfo { FileName = clientExe, Arguments = "transfers", UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true, WorkingDirectory = megaDir }))
                                {
                                    string tr = tp.StandardOutput.ReadToEnd();
                                    tp.WaitForExit(3000);
                                    if (!String.IsNullOrWhiteSpace(tr))
                                    {
                                        string lastLine = tr.Trim().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
                                        if (lastLine.Length > 45) lastLine = lastLine.Substring(0, 45);
                                        transferNote = " [" + lastLine.Trim() + "]";
                                    }
                                }
                            }
                            catch { }
                        }

                        int pct = lastPctFromOut >= 0 ? lastPctFromOut : 0;
                        if (expectedBytes > 0 && curBytes > 0)
                            pct = Math.Max(pct, Math.Min(99, (int)((curBytes * 100L) / expectedBytes)));

                        string mbInfo = expectedBytes > 0
                            ? String.Format("{0:0.0} / {1:0.0} MB ({2}%)  •  {3:0.0} MB/s", curBytes / 1048576.0, expectedBytes / 1048576.0, pct, mbps)
                            : String.Format("{0:0.0} MB downloaded  •  {1:0.0} MB/s", curBytes / 1048576.0, mbps);
                        onProgress(pct, curFile + "  —  " + mbInfo + transferNote);
                    }
                    catch { }
                }
                p.WaitForExit();
                string errText;
                lock (sbErr) { errText = sbErr.ToString(); }
                string outText;
                lock (sbOut) { outText = sbOut.ToString(); }
                if (p.ExitCode != 0) throw new IOException(String.IsNullOrWhiteSpace(errText) ? outText : errText);
                if (onProgress != null) onProgress(100, "Download complete.");
                return p.ExitCode;
            }
        };

        int exit = -1;
        string msg = "";
        if (clientExe != null)
        {
            try { exit = runMega(clientExe, "get \"" + remotePath + "\" \"" + localDir + "\""); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { exit = 1; msg = ex.Message; }
        }
        if (exit != 0 && getBat != null)
        {
            if (isCancelled != null && isCancelled()) throw new OperationCanceledException("Download canceled.");
            try { exit = runMega(getBat, "\"" + remotePath + "\" \"" + localDir + "\""); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { exit = 1; msg = ex.Message; }
        }

        if (exit != 0)
            throw new IOException("MEGA download failed (exit " + exit + "):\n" + (msg ?? "").Trim());
    }

    public static void UploadToMega(string localPath, string remoteDir)
    {
        if (String.IsNullOrEmpty(localPath) || (!File.Exists(localPath) && !Directory.Exists(localPath)))
            throw new IOException("Local path not found: " + localPath);
        remoteDir = (remoteDir ?? "/MEGA/SWBLauncher_Backup").Replace('\\', '/').Trim();
        if (!remoteDir.StartsWith("/")) remoteDir = "/" + remoteDir;

        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] megaDirs = new[]
        {
            Path.Combine(localApp, "MEGAcmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MEGAcmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MEGAcmd")
        };

        string megaDir = null, clientExe = null, putBat = null;
        foreach (string dir in megaDirs)
        {
            if (String.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            string c = Path.Combine(dir, "MEGAclient.exe");
            string b = Path.Combine(dir, "mega-put.bat");
            if (File.Exists(c) || File.Exists(b))
            {
                megaDir = dir;
                if (File.Exists(c)) clientExe = c;
                if (File.Exists(b)) putBat = b;
                break;
            }
        }
        if (megaDir == null)
            throw new IOException("MEGAcmd folder not found under %LocalAppData%\\MEGAcmd.");

        if (clientExe != null)
        {
            try
            {
                using (var mk = Process.Start(new ProcessStartInfo { FileName = clientExe, Arguments = "mkdir -p \"" + remoteDir + "\"", UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = megaDir }))
                    mk.WaitForExit(15000);
            }
            catch { }
        }

        string exe = clientExe ?? putBat;
        string args = clientExe != null
            ? "put \"" + localPath + "\" \"" + remoteDir + "\""
            : "\"" + localPath + "\" \"" + remoteDir + "\"";

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = megaDir
        };
        using (var p = Process.Start(psi))
        {
            string output = p.StandardOutput.ReadToEnd();
            string error = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0)
            {
                string msg = String.IsNullOrWhiteSpace(error) ? output : error;
                throw new IOException("MEGA upload failed (exit " + p.ExitCode + "):\n" + (msg ?? "").Trim());
            }
        }
    }

    public static List<Game> ScanInstalledPcGames()
    {
        var found = new List<Game>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Steam games (all library folders via libraryfolders.vdf + appmanifest_*.acf)
        try
        {
            string steamRoot = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (String.IsNullOrEmpty(steamRoot))
                steamRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            if (!String.IsNullOrEmpty(steamRoot) && Directory.Exists(steamRoot))
            {
                var libDirs = new List<string>();
                string mainApps = Path.Combine(steamRoot.Replace('/', '\\'), "steamapps");
                if (Directory.Exists(mainApps)) libDirs.Add(mainApps);

                string vdf = Path.Combine(mainApps, "libraryfolders.vdf");
                if (File.Exists(vdf))
                {
                    string vdfTxt = File.ReadAllText(vdf, Encoding.UTF8);
                    foreach (Match m in Regex.Matches(vdfTxt, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
                    {
                        string p = Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps");
                        if (Directory.Exists(p) && !libDirs.Contains(p, StringComparer.OrdinalIgnoreCase))
                            libDirs.Add(p);
                    }
                }

                foreach (string appsDir in libDirs)
                {
                    foreach (string acf in Directory.GetFiles(appsDir, "appmanifest_*.acf"))
                    {
                        try
                        {
                            string txt = File.ReadAllText(acf, Encoding.UTF8);
                            string appId = Regex.Match(txt, "\"appid\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase).Groups[1].Value;
                            string name = Regex.Match(txt, "\"name\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase).Groups[1].Value;
                            string sizeStr = Regex.Match(txt, "\"SizeOnDisk\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase).Groups[1].Value;
                            if (String.IsNullOrEmpty(appId) || String.IsNullOrEmpty(name)) continue;
                            if (name.IndexOf("Steamworks Common", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (name.IndexOf("Proton ", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (!seen.Add("steam:" + appId)) continue;
                            long bytes = 0;
                            long.TryParse(sizeStr, out bytes);
                            found.Add(new Game
                            {
                                Key = "pc_steam:" + appId,
                                Name = name,
                                Platform = "PC",
                                Family = "PC",
                                Bytes = bytes,
                                DirectLaunch = "steam://rungameid/" + appId,
                                Launch = new List<FileEntry> { new FileEntry { Rel = "steam:" + appId, Bytes = bytes } }
                            });
                        }
                        catch { }
                    }
                }
            }
        }
        catch { }

        // 2. Epic Games Store manifests
        try
        {
            string epicDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (Directory.Exists(epicDir))
            {
                var ser = new JavaScriptSerializer();
                foreach (string itemFile in Directory.GetFiles(epicDir, "*.item"))
                {
                    try
                    {
                        var d = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(itemFile, Encoding.UTF8));
                        if (d == null) continue;
                        string name = d.ContainsKey("DisplayName") ? Convert.ToString(d["DisplayName"]) : "";
                        string loc = d.ContainsKey("InstallLocation") ? Convert.ToString(d["InstallLocation"]) : "";
                        string exe = d.ContainsKey("LaunchExecutable") ? Convert.ToString(d["LaunchExecutable"]) : "";
                        long bytes = d.ContainsKey("InstallSize") ? Convert.ToInt64(d["InstallSize"]) : 0;
                        if (String.IsNullOrEmpty(name) || String.IsNullOrEmpty(loc) || String.IsNullOrEmpty(exe)) continue;
                        string fullExe = Path.Combine(loc, exe);
                        if (!File.Exists(fullExe) || !seen.Add("epic:" + name)) continue;
                        found.Add(new Game
                        {
                            Key = "pc_epic:" + name.ToLowerInvariant(),
                            Name = name,
                            Platform = "PC",
                            Family = "PC",
                            Bytes = bytes,
                            DirectLaunch = fullExe,
                            Launch = new List<FileEntry> { new FileEntry { Rel = fullExe, Bytes = bytes } }
                        });
                    }
                    catch { }
                }
            }
        }
        catch { }

        // 3. Xbox / PC Game Pass & C:\Games / D:\Games folders
        try
        {
            foreach (DriveInfo drv in DriveInfo.GetDrives())
            {
                if (!drv.IsReady || drv.DriveType != DriveType.Fixed) continue;
                foreach (string sub in new[] { "XboxGames", "Games" })
                {
                    string folder = Path.Combine(drv.RootDirectory.FullName, sub);
                    if (!Directory.Exists(folder)) continue;
                    foreach (string gameDir in Directory.GetDirectories(folder))
                    {
                        string gName = Path.GetFileName(gameDir);
                        if (String.IsNullOrEmpty(gName) || !seen.Add("dir:" + gName.ToLowerInvariant())) continue;
                        var exes = Directory.GetFiles(gameDir, "*.exe", SearchOption.AllDirectories)
                            .Where(x => !Junk.IsMatch(Path.GetFileNameWithoutExtension(x)))
                            .ToList();
                        if (exes.Count == 0) continue;
                        found.Add(new Game
                        {
                            Key = "pc_dir:" + gameDir.ToLowerInvariant(),
                            Name = BoxArt.Title(gName),
                            Platform = "PC",
                            Family = "PC",
                            Bytes = 0,
                            DirectLaunch = exes[0],
                            Launch = new List<FileEntry> { new FileEntry { Rel = exes[0], Bytes = 0 } }
                        });
                    }
                }
            }
        }
        catch { }

        return found;
    }

    static string StripParts(string name)
    {
        string t = name.Replace('_', ' ');
        t = Regex.Replace(t, @"[\(\[]?(?<![A-Za-z])(track|disc|disk|cd|dvd|bin|part)[\s.\-]*\d{1,3}(\s*of\s*\d+)?[\)\]]?", " ", RegexOptions.IgnoreCase);
        t = Regex.Replace(t.Trim(' ', '.', '-'), @"\.(bin|iso|img|zip|rar|7z)$", "", RegexOptions.IgnoreCase);
        return Regex.Replace(t, @"\s+", " ").Trim(' ', '.', '-');
    }

    public static List<Game> Build(List<FileEntry> files)
    {
        var exeDirs = files.Where(f => Ext(f.Rel) == "exe" && !Junk.IsMatch(Base(f.Rel)))
            .Select(f => DirOf(f.Rel)).Where(d => d.Length > 0).Distinct().OrderBy(d => d.Length).ToList();
        var exeSet = new HashSet<string>(exeDirs);
        // Installer folders: a setup program with .bin data files beside it is one PC game.
        var setupDirs = new HashSet<string>(files.Where(f => Ext(f.Rel) == "exe" && Base(f.Rel).StartsWith("setup", StringComparison.OrdinalIgnoreCase)).Select(f => DirOf(f.Rel)));
        var installers = new HashSet<string>(files.Where(f => Ext(f.Rel) == "bin" && DirOf(f.Rel).Length > 0 && setupDirs.Contains(DirOf(f.Rel))
            && Regex.IsMatch(Base(f.Rel), "^(fg-|setup|data)", RegexOptions.IgnoreCase)).Select(f => DirOf(f.Rel)));
        var games = new Dictionary<string, Game>();

        foreach (FileEntry f in files)
        {
            string e = Ext(f.Rel), d = DirOf(f.Rel), pc = null, key, name, platform;
            for (int i = d.IndexOf('/'); i >= 0; i = d.IndexOf('/', i + 1))
            {
                string parent = d.Substring(0, i + 1);
                if (installers.Contains(parent)) { pc = parent; break; }
            }
            for (int i = d.IndexOf('/'); i >= 0 && pc == null; i = d.IndexOf('/', i + 1))
            {
                string parent = d.Substring(0, i + 1);
                if (exeSet.Contains(parent)) pc = parent;
            }
            if (pc != null) { key = pc; name = FolderName(pc); platform = "PC"; }
            else
            {
                bool disc = Regex.IsMatch(e, @"^(cue|gdi|ccd|sub|mdf|mds|raw|img|iso|chd|bin\d*|part\d*|\d{3})$");
                if (!Types.TryGetValue(e, out platform) && !disc) continue;
                name = StripParts(Base(f.Rel));
                if (d.Length > 0 && Regex.IsMatch(name, @"^(|track|data|disc|disk|image|game|bin|\d{1,2})$", RegexOptions.IgnoreCase))
                    name = StripParts(FolderName(d));
                if (name.Length == 0) name = Base(f.Rel);
                if (name.IndexOf("bios", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                // Prefer folder names that clearly identify the system (e.g. .../Nintendo/NES/Game.nes)
                string fromPath = PlatformFromPath(f.Rel);
                if (fromPath != null && (platform == null || platform == "Disc image" || platform == "Archive"))
                    platform = fromPath;
                if (platform == null || platform == "Disc image" || platform == "Archive")
                {
                    string top = f.Rel.Contains("/") ? f.Rel.Split('/')[0] : null;
                    if (top != null && !top.Equals(name, StringComparison.OrdinalIgnoreCase)
                        && !Regex.IsMatch(top, "^(games?|roms?|more-games|mega)$", RegexOptions.IgnoreCase))
                        platform = top;
                    else if (fromPath != null)
                        platform = fromPath;
                    else
                        platform = "Nintendo";
                }
                key = d + name.ToLowerInvariant();
            }
            Game g;
            if (!games.TryGetValue(key, out g))
            {
                g = new Game { Key = key, Name = name, Platform = platform, Family = FamilyOf(platform) };
                games[key] = g;
            }
            g.Bytes += f.Bytes;
            bool canLaunch = pc == null || (e == "exe" && (installers.Contains(pc) || !Junk.IsMatch(Base(f.Rel))));
            if (canLaunch) g.Launch.Add(f);
        }

        var art = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (FileEntry f in files)
        {
            string e = Ext(f.Rel);
            if (e == "jpg" || e == "jpeg" || e == "png") art[DirOf(f.Rel) + Base(f.Rel)] = f.Rel;
        }

        var result = games.Values.Where(g => g.Launch.Count > 0).ToList();
        foreach (Game g in result)
        {
            string wanted = Clean(g.Name);
            g.Launch = g.Launch.OrderByDescending(f => (Base(f.Rel).Equals("setup", StringComparison.OrdinalIgnoreCase) ? 4 : 0) + (IsCue(Ext(f.Rel)) ? 2 : 0) + (Clean(Base(f.Rel)) == wanted ? 1 : 0))
                .ThenBy(f => f.Rel).ToList();
            string first = g.Launch[0].Rel, cover;
            if (art.TryGetValue(DirOf(first) + Base(first), out cover)) g.Art = cover;
            else if (Clean(FolderName(DirOf(first))) == wanted && art.TryGetValue(DirOf(first) + "cover", out cover)) g.Art = cover;
            g.Name = BoxArt.Title(g.Name);
            if (String.IsNullOrEmpty(g.Family)) g.Family = FamilyOf(g.Platform);
        }
        // Show one tile per title. Other versions and discs go in the file list.
        return result.GroupBy(x => x.Platform + "|" + x.Name.ToLowerInvariant()).Select(same =>
        {
            var versions = same.OrderBy(x => x.Key).ToList();
            Game main = versions.FirstOrDefault(x => x.Art != null) ?? versions[0];
            foreach (Game other in versions)
            {
                if (other == main) continue;
                main.Bytes += other.Bytes;
                main.Launch.AddRange(other.Launch);
            }
            if (String.IsNullOrEmpty(main.Family)) main.Family = FamilyOf(main.Platform);
            return main;
        }).ToList();
    }
}

static class BoxArt
{
    const string Thumbs = "https://thumbnails.libretro.com/";
    static readonly Dictionary<string, string[]> Systems = new Dictionary<string, string[]>
    {
        {"megadrive", new[]{"Sega - Mega Drive - Genesis"}}, {"genesis", new[]{"Sega - Mega Drive - Genesis"}},
        {"32x", new[]{"Sega - 32X"}}, {"mastersystem", new[]{"Sega - Master System - Mark III"}},
        {"gamegear", new[]{"Sega - Game Gear"}}, {"saturn", new[]{"Sega - Saturn"}}, {"dreamcast", new[]{"Sega - Dreamcast"}},
        {"segacd", new[]{"Sega - Mega-CD - Sega CD"}}, {"megacd", new[]{"Sega - Mega-CD - Sega CD"}},
        {"nes", new[]{"Nintendo - Nintendo Entertainment System"}}, {"snes", new[]{"Nintendo - Super Nintendo Entertainment System"}},
        {"gameboy", new[]{"Nintendo - Game Boy"}}, {"gb", new[]{"Nintendo - Game Boy"}},
        {"gameboycolor", new[]{"Nintendo - Game Boy Color"}}, {"gbc", new[]{"Nintendo - Game Boy Color"}},
        {"gameboyadvance", new[]{"Nintendo - Game Boy Advance"}}, {"gba", new[]{"Nintendo - Game Boy Advance"}},
        {"nintendo64", new[]{"Nintendo - Nintendo 64"}}, {"n64", new[]{"Nintendo - Nintendo 64"}},
        {"nintendods", new[]{"Nintendo - Nintendo DS"}}, {"nds", new[]{"Nintendo - Nintendo DS"}},
        {"nintendo3ds", new[]{"Nintendo - Nintendo 3DS"}}, {"3ds", new[]{"Nintendo - Nintendo 3DS"}},
        {"gamecube", new[]{"Nintendo - GameCube"}}, {"wii", new[]{"Nintendo - Wii"}},
        {"gamecubewii", new[]{"Nintendo - GameCube", "Nintendo - Wii"}},
        {"playstation", new[]{"Sony - PlayStation"}}, {"ps1", new[]{"Sony - PlayStation"}}, {"psx", new[]{"Sony - PlayStation"}},
        {"playstation2", new[]{"Sony - PlayStation 2"}}, {"ps2", new[]{"Sony - PlayStation 2"}},
        {"psp", new[]{"Sony - PlayStation Portable"}}, {"pcengine", new[]{"NEC - PC Engine - TurboGrafx 16"}},
        {"atari2600", new[]{"Atari - 2600"}}, {"discimage", new[]{"Nintendo - GameCube", "Nintendo - Wii", "Sony - PlayStation", "Sony - PlayStation 2", "Sega - Dreamcast", "Sega - Saturn"}}, {"nintendo", new[]{"Nintendo - GameCube", "Nintendo - Wii", "Nintendo - Nintendo Entertainment System", "Nintendo - Super Nintendo Entertainment System"}}
    };
    static readonly Dictionary<string, Dictionary<string, string>> Indexes = new Dictionary<string, Dictionary<string, string>>();

    public static string Title(string name)
    {
        if (String.IsNullOrEmpty(name)) return "";
        string trimmed = Regex.Replace(name, @"[\s_.\-\[\(]*(?<![A-Za-z])(fit[\s_.\-]?girl|dodi|elamigos|repack).*$", "", RegexOptions.IgnoreCase);
        if (trimmed.Trim().Length > 0) name = trimmed;
        string t = Regex.Replace(name, @"\([^)]*\)|\[[^\]]*\]", " ").Replace('_', ' ');
        t = Regex.Replace(t, @"[\s.\-]+(GOG|CODEX|RUNE|TENOKE|EMPRESS|FLT|RAZOR1911|SKIDROW|PLAZA|HOODLUM|PROPHET|RELOADED|CPY|GOLDBERG|P2P|SiMPLEX|DARKSiDERS|TiNYiSO|I_KnoW)\b.*$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"[\s.\-]+v?\d+(\.\d+){1,3}.*$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"(?<=[A-Za-z0-9])\.(?=[A-Za-z0-9])", " ");
        t = Regex.Replace(t, @"\s+", " ").Trim(' ', '-', '.');
        t = Regex.Replace(t, @"^(.+?), (The|A|An)\b", "$2 $1");
        return t.Length == 0 ? name : t;
    }
    static string MatchKey(string name)
    {
        string t = Title(name).ToLowerInvariant().Replace("&", " ");
        t = Regex.Replace(t, @"\b(the|and)\b", " ");
        return Regex.Replace(t, "[^a-z0-9]", "");
    }
    static int Score(string file)
    {
        int n = 0;
        if (file.Contains("(USA")) n = 4; else if (file.Contains("(World")) n = 3; else if (file.Contains("(Europe")) n = 2;
        if (Regex.IsMatch(file, @"\((Beta|Proto|Demo|Sample|Pirate)")) n -= 10;
        return n;
    }
    static byte[] Get(string url)
    {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = "SWBLauncher/1.0";
        request.Timeout = 30000;
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (WebResponse response = request.GetResponse())
        using (Stream stream = response.GetResponseStream())
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            return memory.ToArray();
        }
    }
    static Dictionary<string, string> Index(string system)
    {
        Dictionary<string, string> index;
        if (Indexes.TryGetValue(system, out index)) return index;
        string url = Thumbs + Uri.EscapeDataString(system) + "/Named_Boxarts/";
        string page = Encoding.UTF8.GetString(Get(url));
        index = new Dictionary<string, string>();
        var best = new Dictionary<string, int>();
        foreach (Match m in Regex.Matches(page, "href=\"([^\"?/]+\\.png)\"", RegexOptions.IgnoreCase))
        {
            string href = WebUtility.HtmlDecode(m.Groups[1].Value);
            string file = Uri.UnescapeDataString(href);
            string key = MatchKey(file.Substring(0, file.Length - 4));
            int score = Score(file);
            if (!best.ContainsKey(key) || score > best[key]) { best[key] = score; index[key] = url + Uri.EscapeDataString(file); }
        }
        if (index.Count == 0) throw new IOException("The box art list for " + system + " could not be read.");
        Indexes[system] = index;
        return index;
    }
    static string FindConsole(string[] systems, string name)
    {
        string key = MatchKey(name);
        if (key.Length == 0) return null;
        foreach (string system in systems)
        {
            Dictionary<string, string> index = Index(system);
            string url;
            if (index.TryGetValue(key, out url)) return url;
            if (key.Length >= 8)
            {
                var close = index.Keys.Where(k => k.StartsWith(key)).Take(2).ToList();
                if (close.Count == 1) return index[close[0]];
            }
        }
        return null;
    }
    static string FindPc(string name)
    {
        Thread.Sleep(400);
        string json = Encoding.UTF8.GetString(Get("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(Title(name))));
        var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
        object items;
        if (!data.TryGetValue("items", out items)) return null;
        foreach (object entry in (System.Collections.IEnumerable)items)
        {
            var item = (Dictionary<string, object>)entry;
            if (MatchKey(Convert.ToString(item["name"])) == MatchKey(name))
                return "https://cdn.cloudflare.steamstatic.com/steam/apps/" + Convert.ToString(item["id"]) + "/library_600x900.jpg";
        }
        return null;
    }

    // Browser-like GET so image hosts and Google accept the request.
    static byte[] GetBrowser(string url)
    {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
        request.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,image/webp,image/apng,*/*;q=0.8";
        request.Headers["Accept-Language"] = "en-US,en;q=0.9";
        request.Timeout = 25000;
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        request.AllowAutoRedirect = true;
        using (WebResponse response = request.GetResponse())
        using (Stream stream = response.GetResponseStream())
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            return memory.ToArray();
        }
    }

    static bool LooksLikeImage(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 24) return false;
        // JPEG
        if (bytes[0] == 0xFF && bytes[1] == 0xD8) return true;
        // PNG
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return true;
        // GIF
        if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) return true;
        // WEBP (RIFF....WEBP)
        if (bytes.Length > 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50) return true;
        return false;
    }

    // Google Images fallback: search for box art and take the first usable image URL.
    static string FindGoogle(string name, string platform)
    {
        Thread.Sleep(500);
        string query = Title(name);
        if (!String.IsNullOrEmpty(platform) && platform != "PC" && platform != "Archive" && platform != "Disc image")
            query += " " + platform;
        query += " box art";

        string searchUrl = "https://www.google.com/search?tbm=isch&hl=en&q=" + Uri.EscapeDataString(query);
        string html;
        try { html = Encoding.UTF8.GetString(GetBrowser(searchUrl)); }
        catch { return null; }

        // Google embeds original image URLs in the page as "ou":"https://..."
        var urls = new List<string>();
        foreach (Match m in Regex.Matches(html, "\"ou\"\\s*:\\s*\"(https?:\\\\?/\\\\?/[^\"]+)\"", RegexOptions.IgnoreCase))
        {
            string u = Regex.Unescape(m.Groups[1].Value).Replace("\\u003d", "=").Replace("\\u0026", "&");
            u = WebUtility.HtmlDecode(u);
            if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) urls.Add(u);
        }
        // Fallback patterns sometimes present in the HTML
        if (urls.Count == 0)
        {
            foreach (Match m in Regex.Matches(html, "\"(https?://[^\"]+\\.(?:jpg|jpeg|png|webp)(?:\\?[^\"]*)?)\"", RegexOptions.IgnoreCase))
            {
                string u = m.Groups[1].Value;
                if (u.IndexOf("gstatic.com", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (u.IndexOf("google.com", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                urls.Add(u);
            }
        }

        foreach (string u in urls.Take(8))
        {
            string lower = u.ToLowerInvariant();
            if (lower.Contains("logo") || lower.Contains("sprite") || lower.Contains("icon")) continue;
            return u;
        }
        return urls.Count > 0 ? urls[0] : null;
    }

    // --- SteamGridDB ----------------------------------------------------------
    static string SgdbKeyPath()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher", "steamgriddb.key");
    }

    public static string LoadSgdbKey()
    {
        try
        {
            string path = SgdbKeyPath();
            if (File.Exists(path))
            {
                string k = File.ReadAllText(path, Encoding.UTF8).Trim();
                if (k.Length > 0) return k;
            }
        }
        catch { }
        return null;
    }

    public static void SaveSgdbKey(string key)
    {
        string path = SgdbKeyPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, key == null ? "" : key.Trim(), Encoding.UTF8);
    }

    static string GetSgdbJson(string relativeUrl, string apiKey)
    {
        var request = (HttpWebRequest)WebRequest.Create("https://www.steamgriddb.com/api/v2/" + relativeUrl.TrimStart('/'));
        request.Method = "GET";
        request.UserAgent = "SWBLauncher/1.0";
        request.Headers["Authorization"] = "Bearer " + apiKey;
        request.Accept = "application/json";
        request.Timeout = 25000;
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (WebResponse response = request.GetResponse())
        using (Stream stream = response.GetResponseStream())
        using (var reader = new StreamReader(stream, Encoding.UTF8))
            return reader.ReadToEnd();
    }

    // Search SteamGridDB by name, then pick a vertical grid (box-style) URL.
    static string FindSgdb(string name, string apiKey)
    {
        if (String.IsNullOrEmpty(apiKey)) return null;
        Thread.Sleep(200);
        string term = Title(name);
        if (term.Length == 0) return null;

        string searchJson;
        try { searchJson = GetSgdbJson("search/autocomplete/" + Uri.EscapeDataString(term), apiKey); }
        catch (WebException) { return null; }

        var search = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(searchJson);
        object successObj, dataObj;
        if (search == null || !search.TryGetValue("success", out successObj) || !Convert.ToBoolean(successObj))
            return null;
        if (!search.TryGetValue("data", out dataObj) || !(dataObj is System.Collections.IEnumerable))
            return null;

        int gameId = 0;
        string wanted = MatchKey(term);
        foreach (object entry in (System.Collections.IEnumerable)dataObj)
        {
            var item = entry as Dictionary<string, object>;
            if (item == null) continue;
            string itemName = Convert.ToString(item.ContainsKey("name") ? item["name"] : "");
            if (wanted.Length > 0 && MatchKey(itemName) == wanted)
            {
                gameId = Convert.ToInt32(item["id"]);
                break;
            }
            if (gameId == 0 && item.ContainsKey("id"))
                gameId = Convert.ToInt32(item["id"]);
        }
        if (gameId == 0) return null;

        string gridsJson;
        try { gridsJson = GetSgdbJson("grids/game/" + gameId + "?dimensions=600x900&types=static", apiKey); }
        catch (WebException)
        {
            try { gridsJson = GetSgdbJson("grids/game/" + gameId, apiKey); }
            catch { return null; }
        }

        var grids = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(gridsJson);
        if (grids == null || !grids.TryGetValue("data", out dataObj) || !(dataObj is System.Collections.IEnumerable))
            return null;

        string bestUrl = null;
        int bestScore = int.MinValue;
        foreach (object entry in (System.Collections.IEnumerable)dataObj)
        {
            var item = entry as Dictionary<string, object>;
            if (item == null || !item.ContainsKey("url")) continue;
            if (item.ContainsKey("nsfw") && Convert.ToBoolean(item["nsfw"])) continue;
            int score = item.ContainsKey("score") ? Convert.ToInt32(item["score"]) : 0;
            string style = item.ContainsKey("style") ? Convert.ToString(item["style"]) : "";
            if (style.IndexOf("alternate", StringComparison.OrdinalIgnoreCase) >= 0) score += 2;
            if (style.IndexOf("white_logo", StringComparison.OrdinalIgnoreCase) >= 0) score += 1;
            if (score >= bestScore)
            {
                bestScore = score;
                bestUrl = Convert.ToString(item["url"]);
            }
        }
        return bestUrl;
    }

    public static string CachePath(string folder, Game g)
    {
        using (MD5 md5 = MD5.Create())
            return Path.Combine(folder, BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(g.Platform + "|" + g.Key))).Replace("-", "") + ".img");
    }

    // Returns true when art was saved, false when there is no confident match.
    public static bool Fetch(Game g, string target)
    {
        string url = null;
        if (g.Platform == "PC") url = FindPc(g.Name);
        else
        {
            string key = Regex.Replace(g.Platform.ToLowerInvariant(), "[^a-z0-9]", "");
            string[] systems;
            if (!Systems.TryGetValue(key, out systems)) Systems.TryGetValue(Regex.Replace(key, "^(sega|nintendo|sony)", ""), out systems);
            if (systems != null)
            {
                try { url = FindConsole(systems, g.Name); }
                catch { url = null; }
            }
        }

        // SteamGridDB (free API key, saved once)
        if (url == null)
            url = FindSgdb(g.Name, LoadSgdbKey());

        // Google Images last resort
        if (url == null)
            url = FindGoogle(g.Name, g.Platform);

        if (url == null) return false;

        try
        {
            byte[] bytes;
            try { bytes = GetBrowser(url); }
            catch { bytes = Get(url); }

            if (!LooksLikeImage(bytes)) return false;

            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllBytes(target, bytes);
            return true;
        }
        catch (WebException ex)
        {
            var response = ex.Response as HttpWebResponse;
            if (response != null && response.StatusCode == HttpStatusCode.NotFound) return false;
            throw;
        }
    }
}

static class CoverCache
{
    static readonly Dictionary<string, Image> Cache = new Dictionary<string, Image>();

    public static void Clear()
    {
        foreach (Image i in Cache.Values) if (i != null) i.Dispose();
        Cache.Clear();
    }

    public static Image Get(string root, Game g, int w, int h, int caption)
    {
        if (g == null || String.IsNullOrEmpty(g.Art)) return null;
        string key = g.Art + "|" + w + "x" + h;
        Image image;
        if (Cache.TryGetValue(key, out image)) return image;
        try
        {
            string fullPath = Path.Combine(root ?? "", g.Art.Replace('/', '\\'));
            if (!File.Exists(fullPath)) { Cache[key] = null; return null; }
            using (var stream = new MemoryStream(File.ReadAllBytes(fullPath)))
            using (Image full = Image.FromStream(stream))
            {
                image = new Bitmap(w, h);
                using (Graphics canvas = Graphics.FromImage(image))
                {
                    canvas.Clear(Color.FromArgb(20, 20, 20));
                    canvas.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    float scale = Math.Min(w / (float)full.Width, (h - caption) / (float)full.Height);
                    float dw = full.Width * scale, dh = full.Height * scale;
                    canvas.DrawImage(full, (w - dw) / 2f, (h - caption - dh) / 2f, dw, dh);
                }
            }
        }
        catch (Exception) { image = null; }
        Cache[key] = image;
        return image;
    }

    public static string HumanSize(long b)
    {
        if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
        if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0") + " MB";
        return Math.Ceiling(b / 1024.0) + " KB";
    }

    public static Color FamilyAccent(string family)
    {
        string f = (family ?? "").ToLowerInvariant();
        if (f == "nintendo" || f == "super nintendo") return Color.FromArgb(229, 9, 20);
        if (f == "sega") return Color.FromArgb(0, 140, 220);
        if (f == "sony") return Color.FromArgb(98, 114, 224);
        if (f == "pc") return Color.FromArgb(46, 204, 113);
        if (f == "atari") return Color.FromArgb(243, 156, 18);
        if (f == "nec") return Color.FromArgb(230, 126, 34);
        return Color.FromArgb(160, 160, 175);
    }

    public static void DrawRetroFallback(Graphics g, Rectangle r, string title, string family, int captionH)
    {
        Color accent = FamilyAccent(family);
        Color top = Color.FromArgb(Math.Max(20, accent.R / 3), Math.Max(20, accent.G / 3), Math.Max(26, accent.B / 3));
        using (var brush = new LinearGradientBrush(r, top, Color.FromArgb(14, 14, 18), 75f))
            g.FillRectangle(brush, r);
        using (var scanPen = new Pen(Color.FromArgb(28, 0, 0, 0), 1))
        {
            for (int y = r.Y + 2; y < r.Bottom - captionH; y += 4)
                g.DrawLine(scanPen, r.X + 1, y, r.Right - 2, y);
        }
        using (var monoFont = new Font("Consolas", 13.5f, FontStyle.Bold))
            TextRenderer.DrawText(g, title ?? "", monoFont, new Rectangle(r.X + 10, r.Y + 28, r.Width - 20, r.Height - captionH - 36), Color.FromArgb(235, 245, 255), TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    public static GraphicsPath RoundedPath(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Max(2, radius * 2);
        if (r.Width < d) d = r.Width;
        if (r.Height < d) d = r.Height;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

static class SystemIcons
{
    const string BaseUrl = "https://raw.githubusercontent.com/libretro/retroarch-assets/master/ozone/png/icons/";
    static readonly Dictionary<string, Image> Mem = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> InFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    static readonly Dictionary<string, string> LibretroNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        {"nes", "Nintendo - Nintendo Entertainment System"},
        {"nintendo", "Nintendo - Nintendo Entertainment System"},
        {"snes", "Nintendo - Super Nintendo Entertainment System"}, {"super nintendo", "Nintendo - Super Nintendo Entertainment System"},
        {"nintendo 64", "Nintendo - Nintendo 64"},
        {"game boy", "Nintendo - Game Boy"},
        {"game boy color", "Nintendo - Game Boy Color"},
        {"game boy advance", "Nintendo - Game Boy Advance"},
        {"nintendo ds", "Nintendo - Nintendo DS"},
        {"nintendo 3ds", "Nintendo - Nintendo 3DS"},
        {"gamecube", "Nintendo - GameCube"},
        {"wii", "Nintendo - Wii"},
        {"gamecube / wii", "Nintendo - Wii"},
        {"switch", "Nintendo - Switch"},
        {"disc image", "Nintendo - GameCube"},
        {"mega drive", "Sega - Mega Drive - Genesis"},
        {"genesis", "Sega - Mega Drive - Genesis"},
        {"sega", "Sega - Mega Drive - Genesis"},
        {"master system", "Sega - Master System - Mark III"},
        {"game gear", "Sega - Game Gear"},
        {"saturn", "Sega - Saturn"},
        {"dreamcast", "Sega - Dreamcast"},
        {"playstation", "Sony - PlayStation"},
        {"sony", "Sony - PlayStation"},
        {"playstation 2", "Sony - PlayStation 2"},
        {"psp", "Sony - PlayStation Portable"},
        {"pc engine", "NEC - PC Engine - TurboGrafx 16"},
        {"nec", "NEC - PC Engine - TurboGrafx 16"},
        {"atari 2600", "Atari - 2600"},
        {"atari", "Atari - 2600"},
        {"pc", "DOS"},
        {"xbox", "Microsoft - Xbox"},
        {"other", "default"},
        {"all games", "default"},
        {"home", "default"}
    };

    static string CacheFolder
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher", "system_icons"); }
    }

    static string SafeKey(string name)
    {
        return Regex.Replace((name ?? "default").ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
    }

    public static void ClearCustomBanner(string name)
    {
        if (String.IsNullOrEmpty(name)) return;
        Mem.Remove("custom:" + name);
        Mem.Remove(name);
    }

    public static Image GetCustomBanner(string name)
    {
        if (String.IsNullOrEmpty(name)) return null;
        string key = "custom:" + name;
        Image cached;
        if (Mem.TryGetValue(key, out cached)) return cached;
        string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "systems");
        foreach (string ext in new[] { ".png", ".jpg", ".jpeg" })
        {
            string p = Path.Combine(dir, name + ext);
            if (File.Exists(p))
            {
                try
                {
                    using (var ms = new MemoryStream(File.ReadAllBytes(p)))
                    {
                        Image img = Image.FromStream(ms);
                        Mem[key] = img;
                        Mem[name] = img;
                        return img;
                    }
                }
                catch { }
            }
        }
        Mem[key] = null;
        return null;
    }

    public static Image Get(string name, Action onLoaded)
    {
        if (String.IsNullOrEmpty(name)) return null;
        Image img;
        if (Mem.TryGetValue(name, out img)) return img;

        Image custom = GetCustomBanner(name);
        if (custom != null) return custom;

        string cacheFile = Path.Combine(CacheFolder, SafeKey(name) + ".png");
        if (File.Exists(cacheFile))
        {
            try
            {
                using (var ms = new MemoryStream(File.ReadAllBytes(cacheFile)))
                    img = Image.FromStream(ms);
                Mem[name] = img;
                return img;
            }
            catch { }
        }

        string mapped;
        if (!LibretroNames.TryGetValue(name.Trim(), out mapped))
            mapped = "default";

        if (!InFlight.Contains(name))
        {
            InFlight.Add(name);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string url = BaseUrl + Uri.EscapeDataString(mapped) + ".png";
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "SWBLauncher/1.0";
                    req.Timeout = 15000;
                    using (var resp = req.GetResponse())
                    using (var s = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        byte[] data = ms.ToArray();
                        if (data.Length > 100 && data[0] == 0x89 && data[1] == 0x50)
                        {
                            Directory.CreateDirectory(CacheFolder);
                            File.WriteAllBytes(cacheFile, data);
                            using (var imgStream = new MemoryStream(data))
                                Mem[name] = Image.FromStream(imgStream);
                            if (onLoaded != null) onLoaded();
                        }
                    }
                }
                catch { }
                finally { InFlight.Remove(name); }
            });
        }
        return null;
    }

    public static void DrawIcon(Graphics g, Rectangle r, string name, string family, Action onLoaded)
    {
        Image img = Get(name, onLoaded);
        if (img != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, r);
            return;
        }
        // Crisp retro arcade fallback icon (controller / monitor / disc)
        Color c = CoverCache.FamilyAccent(family ?? name);
        using (var bg = new SolidBrush(Color.FromArgb(40, c.R, c.G, c.B)))
        using (var pen = new Pen(c, 1.5f))
        {
            g.FillRectangle(bg, r);
            g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            int pad = Math.Max(3, r.Width / 5);
            var inner = new Rectangle(r.X + pad, r.Y + pad + 1, r.Width - pad * 2, r.Height - pad * 2 - 2);
            g.DrawRectangle(pen, inner);
            using (var dot = new SolidBrush(c))
            {
                int d = Math.Max(3, r.Width / 6);
                g.FillEllipse(dot, inner.X + 2, inner.Y + inner.Height / 2 - d / 2, d, d);
                g.FillEllipse(dot, inner.Right - d - 2, inner.Y + inner.Height / 2 - d / 2, d, d);
            }
        }
    }
}

class PlayRecord
{
    public double Minutes;
    public string LastPlayed = "";
    public string Status = "";
    public string Notes = "";
}

static class PlayStats
{
    static readonly Dictionary<string, PlayRecord> Records = new Dictionary<string, PlayRecord>(StringComparer.OrdinalIgnoreCase);
    static bool loaded = false;

    static string StatsPath
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher", "playtime.txt"); }
    }

    static readonly string[] SaveExts = new[] { ".srm", ".sav", ".eep", ".fla", ".sra", ".mpk", ".mcr", ".mcd" };

    public static string GameSaveFolder(Game g)
    {
        using (MD5 md5 = MD5.Create())
        {
            string hash = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(KeyOf(g)))).Replace("-", "");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher", "saves", hash);
        }
    }

    public static void RestoreSavesToTemp(Game g, string tempDir)
    {
        try
        {
            string srcDir = GameSaveFolder(g);
            if (!Directory.Exists(srcDir) || !Directory.Exists(tempDir)) return;
            foreach (string f in Directory.GetFiles(srcDir))
                File.Copy(f, Path.Combine(tempDir, Path.GetFileName(f)), true);
        }
        catch { }
    }

    public static void BackupSavesFromTemp(Game g, string tempDir)
    {
        try
        {
            if (!Directory.Exists(tempDir)) return;
            string dstDir = GameSaveFolder(g);
            foreach (string f in Directory.GetFiles(tempDir, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (SaveExts.Contains(ext) || ext.StartsWith(".state"))
                {
                    Directory.CreateDirectory(dstDir);
                    File.Copy(f, Path.Combine(dstDir, Path.GetFileName(f)), true);
                }
            }
        }
        catch { }
    }

    public static string KeyOf(Game g)
    {
        return g == null ? "" : ((g.Platform ?? "") + "|" + (g.Name ?? "")).ToLowerInvariant();
    }

    public static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (!File.Exists(StatsPath)) return;
            foreach (string line in File.ReadAllLines(StatsPath, Encoding.UTF8))
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 3) continue;
                double mins;
                if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out mins))
                    mins = 0;
                Records[parts[0]] = new PlayRecord
                {
                    Minutes = mins,
                    LastPlayed = parts[2].Trim(),
                    Status = parts.Length > 3 ? parts[3].Trim() : "",
                    Notes = parts.Length > 4 ? parts[4].Replace("\\n", Environment.NewLine) : ""
                };
            }
        }
        catch { }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatsPath));
            var lines = new List<string>();
            lock (Records)
            {
                foreach (var kv in Records)
                    lines.Add(kv.Key + "\t" + kv.Value.Minutes.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "\t" + (kv.Value.LastPlayed ?? "") + "\t" + (kv.Value.Status ?? "") + "\t" + (kv.Value.Notes ?? "").Replace("\r", "").Replace("\n", "\\n"));
            }
            File.WriteAllLines(StatsPath, lines, Encoding.UTF8);
        }
        catch { }
    }

    public static PlayRecord Get(Game g)
    {
        EnsureLoaded();
        string k = KeyOf(g);
        lock (Records)
        {
            PlayRecord r;
            if (Records.TryGetValue(k, out r)) return r;
        }
        return new PlayRecord { Minutes = 0, LastPlayed = "" };
    }

    public static double TotalMinutes()
    {
        EnsureLoaded();
        double sum = 0;
        lock (Records)
        {
            foreach (var r in Records.Values) sum += r.Minutes;
        }
        return sum;
    }

    public static void SetStatusAndNotes(Game g, string status, string notes)
    {
        if (g == null) return;
        EnsureLoaded();
        string k = KeyOf(g);
        lock (Records)
        {
            PlayRecord r;
            if (!Records.TryGetValue(k, out r))
            {
                r = new PlayRecord();
                Records[k] = r;
            }
            r.Status = status ?? "";
            r.Notes = notes ?? "";
        }
        Save();
    }

    public static string FormatMinutes(double mins)
    {
        if (mins <= 0.1) return "0m";
        int total = (int)Math.Round(mins);
        if (total < 1) return "< 1m";
        int h = total / 60;
        int m = total % 60;
        if (h == 0) return m + "m";
        return h + "h " + m + "m";
    }

    public static void TrackProcess(Game g, Process proc)
    {
        if (g == null) return;
        EnsureLoaded();
        string k = KeyOf(g);
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        lock (Records)
        {
            PlayRecord r;
            if (!Records.TryGetValue(k, out r))
            {
                r = new PlayRecord();
                Records[k] = r;
            }
            r.LastPlayed = today;
        }
        Save();

        if (proc == null) return;
        DateTime start = DateTime.UtcNow;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                proc.WaitForExit();
                double elapsed = (DateTime.UtcNow - start).TotalMinutes;
                if (elapsed > 0.05)
                {
                    lock (Records)
                    {
                        PlayRecord r;
                        if (Records.TryGetValue(k, out r)) r.Minutes += elapsed;
                    }
                    Save();
                }
            }
            catch { }
        });
    }
}

class GameMetadata
{
    public string Summary = "";
    public string Reviews = "";
    public string Developer = "";
    public string Publisher = "";
    public string ReleaseDate = "";
    public string Genres = "";
}

static class GameInfoFetcher
{
    static string CacheDir
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher", "game_info_v2"); }
    }

    static string CacheFile(Game g)
    {
        using (MD5 md5 = MD5.Create())
        {
            string raw = (g.Platform ?? "") + "|" + (g.Name ?? "");
            string hash = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(raw))).Replace("-", "");
            return Path.Combine(CacheDir, hash + ".txt");
        }
    }

    static string HttpGet(string url)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "SWBLauncher/1.0";
        req.Timeout = 15000;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (var resp = req.GetResponse())
        using (var s = resp.GetResponseStream())
        using (var r = new StreamReader(s, Encoding.UTF8))
            return r.ReadToEnd();
    }

    static string StripHtml(string html)
    {
        if (String.IsNullOrEmpty(html)) return "";
        string t = Regex.Replace(html, @"<br\s*/?>|</p>|</div>|</li>", "\n", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"<li[^>]*>", "• ", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, "<[^>]+>", " ");
        t = WebUtility.HtmlDecode(t);
        t = Regex.Replace(t, @"[ \t]+", " ");
        t = Regex.Replace(t, @"(\r?\n\s*){3,}", "\n\n");
        return t.Trim();
    }

    static string JoinArray(Dictionary<string, object> dict, string key)
    {
        object obj;
        if (dict == null || !dict.TryGetValue(key, out obj) || !(obj is System.Collections.IEnumerable)) return "";
        var list = new List<string>();
        foreach (object item in (System.Collections.IEnumerable)obj)
        {
            string s = Convert.ToString(item);
            if (!String.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
        }
        return String.Join(", ", list.ToArray());
    }

    static GameMetadata TrySteam(string title)
    {
        try
        {
            string searchJson = HttpGet("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(title));
            var ser = new JavaScriptSerializer();
            var data = ser.Deserialize<Dictionary<string, object>>(searchJson);
            object itemsObj;
            if (data == null || !data.TryGetValue("items", out itemsObj) || !(itemsObj is System.Collections.IEnumerable)) return null;

            string appId = null;
            string cleanWanted = Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]", "");
            foreach (object entry in (System.Collections.IEnumerable)itemsObj)
            {
                var item = entry as Dictionary<string, object>;
                if (item == null) continue;
                string itemName = Convert.ToString(item.ContainsKey("name") ? item["name"] : "");
                string cleanItem = Regex.Replace(itemName.ToLowerInvariant(), "[^a-z0-9]", "");
                if (cleanItem == cleanWanted || (appId == null && cleanItem.Contains(cleanWanted)))
                {
                    appId = Convert.ToString(item["id"]);
                    if (cleanItem == cleanWanted) break;
                }
            }
            if (String.IsNullOrEmpty(appId)) return null;

            string detailJson = HttpGet("https://store.steampowered.com/api/appdetails?l=english&appids=" + appId);
            var detailRoot = ser.Deserialize<Dictionary<string, object>>(detailJson);
            object appEntryObj;
            if (detailRoot == null || !detailRoot.TryGetValue(appId, out appEntryObj)) return null;
            var appEntry = appEntryObj as Dictionary<string, object>;
            if (appEntry == null || !appEntry.ContainsKey("data")) return null;
            var appData = appEntry["data"] as Dictionary<string, object>;
            if (appData == null) return null;

            var meta = new GameMetadata();
            string shortDesc = appData.ContainsKey("short_description") ? StripHtml(Convert.ToString(appData["short_description"])) : "";
            string aboutGame = appData.ContainsKey("about_the_game") ? StripHtml(Convert.ToString(appData["about_the_game"])) : "";
            if (!String.IsNullOrEmpty(shortDesc) && !String.IsNullOrEmpty(aboutGame) && !aboutGame.StartsWith(shortDesc, StringComparison.OrdinalIgnoreCase))
                meta.Summary = shortDesc + "\n\n" + aboutGame;
            else
                meta.Summary = !String.IsNullOrEmpty(aboutGame) ? aboutGame : shortDesc;

            meta.Developer = JoinArray(appData, "developers");
            meta.Publisher = JoinArray(appData, "publishers");

            if (appData.ContainsKey("release_date"))
            {
                var rd = appData["release_date"] as Dictionary<string, object>;
                if (rd != null && rd.ContainsKey("date"))
                    meta.ReleaseDate = Convert.ToString(rd["date"]);
            }

            if (appData.ContainsKey("genres") && appData["genres"] is System.Collections.IEnumerable)
            {
                var genres = new List<string>();
                foreach (object gObj in (System.Collections.IEnumerable)appData["genres"])
                {
                    var gd = gObj as Dictionary<string, object>;
                    if (gd != null && gd.ContainsKey("description"))
                        genres.Add(Convert.ToString(gd["description"]));
                }
                meta.Genres = String.Join(", ", genres.ToArray());
            }

            var revParts = new List<string>();
            if (appData.ContainsKey("metacritic"))
            {
                var mc = appData["metacritic"] as Dictionary<string, object>;
                if (mc != null && mc.ContainsKey("score"))
                    revParts.Add("Metacritic: " + Convert.ToString(mc["score"]) + "/100");
            }
            if (appData.ContainsKey("recommendations"))
            {
                var rec = appData["recommendations"] as Dictionary<string, object>;
                if (rec != null && rec.ContainsKey("total"))
                    revParts.Add(String.Format("{0:N0} Steam User Reviews", Convert.ToInt32(rec["total"])));
            }
            meta.Reviews = revParts.Count > 0 ? String.Join("   |   ", revParts.ToArray()) : "Listed on Steam (no aggregate review score available).";
            return String.IsNullOrEmpty(meta.Summary) ? null : meta;
        }
        catch { return null; }
    }

    static GameMetadata TryWikipedia(string title, string platform)
    {
        try
        {
            string q = title + (!String.IsNullOrEmpty(platform) && platform != "PC" && platform != "Disc image" ? (" " + platform) : "") + " video game";
            string searchUrl = "https://en.wikipedia.org/w/api.php?action=query&list=search&srsearch=" + Uri.EscapeDataString(q) + "&format=json&srlimit=3";
            var ser = new JavaScriptSerializer();
            var sData = ser.Deserialize<Dictionary<string, object>>(HttpGet(searchUrl));
            var qObj = sData != null && sData.ContainsKey("query") ? sData["query"] as Dictionary<string, object> : null;
            var list = qObj != null && qObj.ContainsKey("search") ? qObj["search"] as System.Collections.IEnumerable : null;
            if (list == null) return null;

            string pageTitle = null;
            foreach (object entry in list)
            {
                var item = entry as Dictionary<string, object>;
                if (item != null && item.ContainsKey("title"))
                {
                    pageTitle = Convert.ToString(item["title"]);
                    break;
                }
            }
            if (String.IsNullOrEmpty(pageTitle)) return null;

            string sumJson = HttpGet("https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(pageTitle.Replace(' ', '_')));
            var sumData = ser.Deserialize<Dictionary<string, object>>(sumJson);
            string extract = sumData != null && sumData.ContainsKey("extract") ? Convert.ToString(sumData["extract"]) : "";
            if (String.IsNullOrEmpty(extract)) return null;

            string reviews = "";
            string gameplay = "";
            try
            {
                string fullUrl = "https://en.wikipedia.org/w/api.php?action=query&prop=extracts&explaintext=1&titles=" + Uri.EscapeDataString(pageTitle) + "&format=json";
                var fullData = ser.Deserialize<Dictionary<string, object>>(HttpGet(fullUrl));
                var fq = fullData != null && fullData.ContainsKey("query") ? fullData["query"] as Dictionary<string, object> : null;
                var pages = fq != null && fq.ContainsKey("pages") ? fq["pages"] as Dictionary<string, object> : null;
                if (pages != null)
                {
                    foreach (var kv in pages)
                    {
                        var p = kv.Value as Dictionary<string, object>;
                        if (p == null || !p.ContainsKey("extract")) continue;
                        string body = Convert.ToString(p["extract"]);
                        Match gm = Regex.Match(body, @"==\s*Gameplay\s*==\s*(.+?)(?:\n==|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                        if (gm.Success)
                        {
                            gameplay = Regex.Replace(gm.Groups[1].Value, @"[ \t]+", " ").Trim();
                            if (gameplay.Length > 550) gameplay = gameplay.Substring(0, 550).TrimEnd() + "...";
                        }
                        Match rm = Regex.Match(body, @"==\s*(?:Critical\s+)?Reception\s*==\s*(.+?)(?:\n==|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                        if (rm.Success)
                        {
                            string rec = Regex.Replace(rm.Groups[1].Value, @"\s+", " ").Trim();
                            if (rec.Length > 500) rec = rec.Substring(0, 500).TrimEnd() + "...";
                            reviews = rec;
                        }
                        break;
                    }
                }
            }
            catch { }

            string fullSummary = extract + (String.IsNullOrEmpty(gameplay) ? "" : ("\n\nGAMEPLAY\n" + gameplay));
            return new GameMetadata
            {
                Summary = fullSummary,
                Reviews = String.IsNullOrEmpty(reviews) ? "Wikipedia article found (no separate Reception section)." : reviews,
                Developer = platform ?? "",
                Genres = "Retro / Console"
            };
        }
        catch { return null; }
    }

    static string EncodeField(string s)
    {
        return (s ?? "").Replace("\r", "").Replace("\n", "\\n");
    }

    static string DecodeField(string s)
    {
        return (s ?? "").Replace("\\n", Environment.NewLine);
    }

    public static GameMetadata Get(Game g)
    {
        if (g == null) return new GameMetadata();
        string cache = CacheFile(g);
        try
        {
            if (File.Exists(cache))
            {
                string[] lines = File.ReadAllLines(cache, Encoding.UTF8);
                if (lines.Length >= 6)
                {
                    return new GameMetadata
                    {
                        Summary = DecodeField(lines[0]),
                        Reviews = DecodeField(lines[1]),
                        Developer = DecodeField(lines[2]),
                        Publisher = DecodeField(lines[3]),
                        ReleaseDate = DecodeField(lines[4]),
                        Genres = DecodeField(lines[5])
                    };
                }
            }
        }
        catch { }

        string cleanTitle = BoxArt.Title(g.Name);
        GameMetadata meta = null;
        if (String.Equals(g.Platform, "PC", StringComparison.OrdinalIgnoreCase))
            meta = TrySteam(cleanTitle);
        if (meta == null)
            meta = TryWikipedia(cleanTitle, g.Platform);
        if (meta == null && !String.Equals(g.Platform, "PC", StringComparison.OrdinalIgnoreCase))
            meta = TrySteam(cleanTitle);

        if (meta == null)
        {
            meta = new GameMetadata
            {
                Summary = "No online store page summary found for " + cleanTitle + ".",
                Reviews = "No review data available."
            };
            return meta;
        }

        try
        {
            Directory.CreateDirectory(CacheDir);
            File.WriteAllLines(cache, new[]
            {
                EncodeField(meta.Summary),
                EncodeField(meta.Reviews),
                EncodeField(meta.Developer),
                EncodeField(meta.Publisher),
                EncodeField(meta.ReleaseDate),
                EncodeField(meta.Genres)
            }, Encoding.UTF8);
        }
        catch { }
        return meta;
    }
}

class TileGrid : Panel
{
    const int W = 164, H = 256, Gap = 16, Caption = 62;
    List<Game> items = new List<Game>();
    public string Root = "";
    public string EmptyText = "";
    public Game Selected;
    public List<Game> ArtPool = new List<Game>();
    Image bgImage;
    string bgKey = "";
    readonly Random bgRng = new Random();
    Game hovered;
    Game hoveredDots;
    public event EventHandler Picked;
    public event EventHandler Activated;
    public event Action<Game> DownloadRequested;
    public event Action<Game> DownloadArtRequested;
    public event Action<Game> UploadArtRequested;
    public event Action<Game> ToggleFavoriteRequested;
    public event Action<Game> CollectionRequested;
    public event Action<Game> HideRequested;
    public event Action RestoreHiddenRequested;
    public Func<int> GetHiddenCount;
    public Func<Game, bool> IsFavorite;

    public TileGrid()
    {
        DoubleBuffered = true;
        AutoScroll = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }
    int Columns { get { return Math.Max(1, (ClientSize.Width - Gap) / (W + Gap)); } }

    public void Show(List<Game> list)
    {
        Show(list, false);
    }

    void PickRandomBackground()
    {
        var pool = items.Where(g => !String.IsNullOrEmpty(g.Art)).ToList();
        if (pool.Count == 0 && ArtPool != null)
            pool = ArtPool.Where(g => !String.IsNullOrEmpty(g.Art)).ToList();
        if (pool.Count == 0)
        {
            if (bgImage != null) { bgImage.Dispose(); bgImage = null; }
            bgKey = "";
            return;
        }
        Game pick = pool[bgRng.Next(pool.Count)];
        if (pick.Art == bgKey && bgImage != null) return;
        try
        {
            string full = Path.Combine(Root ?? "", pick.Art.Replace('/', '\\'));
            if (!File.Exists(full)) return;
            using (var ms = new MemoryStream(File.ReadAllBytes(full)))
            using (Image raw = Image.FromStream(ms))
            {
                if (bgImage != null) bgImage.Dispose();
                bgImage = new Bitmap(raw);
                bgKey = pick.Art;
            }
        }
        catch { }
    }

    public void Show(List<Game> list, bool keepScroll)
    {
        Point saved = keepScroll ? new Point(-AutoScrollPosition.X, -AutoScrollPosition.Y) : new Point(0, 0);
        items = list ?? new List<Game>();
        hovered = null;
        if (!keepScroll) PickRandomBackground();
        Arrange();
        if (keepScroll)
            AutoScrollPosition = saved;
        else
            AutoScrollPosition = new Point(0, 0);
    }

    public void MoveSelection(int dx, int dy)
    {
        if (items == null || items.Count == 0) return;
        int idx = Selected != null ? items.IndexOf(Selected) : -1;
        if (idx < 0) idx = 0;
        else
        {
            int cols = Columns;
            int next = idx + dx + dy * cols;
            if (next >= 0 && next < items.Count) idx = next;
        }
        Selected = items[idx];
        Rectangle r = TileRect(idx);
        int scrollY = -AutoScrollPosition.Y;
        if (r.Top < 0)
            AutoScrollPosition = new Point(0, Math.Max(0, scrollY + r.Top - Gap));
        else if (r.Bottom > ClientSize.Height)
            AutoScrollPosition = new Point(0, scrollY + (r.Bottom - ClientSize.Height) + Gap);
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter && Selected != null && Activated != null)
            Activated(this, EventArgs.Empty);
    }
    public void ClearCovers() { CoverCache.Clear(); }

    void Arrange()
    {
        int rows = (items.Count + Columns - 1) / Columns;
        AutoScrollMinSize = new Size(0, rows * (H + Gap) + Gap);
        Invalidate();
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
    protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }

    Rectangle TileRect(int i)
    {
        return new Rectangle(Gap + (i % Columns) * (W + Gap), Gap + (i / Columns) * (H + Gap) + AutoScrollPosition.Y, W, H);
    }
    static bool IsSystemTile(Game g)
    {
        return g != null && g.Key != null && g.Key.StartsWith("sys:", StringComparison.Ordinal);
    }
    Rectangle DotsRect(Rectangle r)
    {
        return new Rectangle(r.Right - 28, r.Y + 6, 22, 22);
    }
    Game At(Point p)
    {
        for (int i = 0; i < items.Count; i++) if (TileRect(i).Contains(p)) return items[i];
        return null;
    }
    Game DotsAt(Point p)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (IsSystemTile(items[i])) continue;
            Rectangle r = TileRect(i);
            if (DotsRect(r).Contains(p)) return items[i];
        }
        return null;
    }
    void ShowCardMenu(Game g, Point screenPt)
    {
        var menu = new ContextMenuStrip();
        menu.BackColor = Color.FromArgb(26, 26, 26);
        menu.ForeColor = Color.White;
        menu.ShowImageMargin = false;
        if (!String.IsNullOrEmpty(Root) && Root.StartsWith("mega:", StringComparison.OrdinalIgnoreCase))
        {
            var dlItem = new ToolStripMenuItem("Download from MEGA");
            dlItem.Click += delegate
            {
                if (DownloadRequested != null) DownloadRequested(g);
            };
            menu.Items.Add(dlItem);
        }
        var dlArtItem = new ToolStripMenuItem("Download box art");
        dlArtItem.Click += delegate
        {
            if (DownloadArtRequested != null) DownloadArtRequested(g);
        };
        menu.Items.Add(dlArtItem);
        var uploadItem = new ToolStripMenuItem("Manual upload of game box image");
        uploadItem.Click += delegate
        {
            if (UploadArtRequested != null) UploadArtRequested(g);
        };
        menu.Items.Add(uploadItem);
        bool fav = IsFavorite != null && IsFavorite(g);
        var favItem = new ToolStripMenuItem(fav ? "Remove from Favorites" : "Add to Favorites");
        favItem.Click += delegate
        {
            if (ToggleFavoriteRequested != null) ToggleFavoriteRequested(g);
        };
        menu.Items.Add(favItem);
        var colItem = new ToolStripMenuItem("Add to Collection...");
        colItem.Click += delegate
        {
            if (CollectionRequested != null) CollectionRequested(g);
        };
        menu.Items.Add(colItem);
        var hideItem = new ToolStripMenuItem("Hide from library");
        hideItem.Click += delegate
        {
            if (HideRequested != null) HideRequested(g);
        };
        menu.Items.Add(hideItem);
        int hiddenCount = GetHiddenCount != null ? GetHiddenCount() : 0;
        if (hiddenCount > 0)
        {
            menu.Items.Add(new ToolStripSeparator());
            var restoreItem = new ToolStripMenuItem("Restore hidden games (" + hiddenCount + ")");
            restoreItem.Click += delegate
            {
                if (RestoreHiddenRequested != null) RestoreHiddenRequested();
            };
            menu.Items.Add(restoreItem);
        }
        menu.Show(screenPt);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Game g = At(e.Location);
        Game d = DotsAt(e.Location);
        if (g != hovered || d != hoveredDots)
        {
            hovered = g;
            hoveredDots = d;
            Cursor = g != null ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hovered != null || hoveredDots != null) { hovered = null; hoveredDots = null; Cursor = Cursors.Default; Invalidate(); }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        Game d = DotsAt(e.Location);
        if (d != null && e.Button == MouseButtons.Left)
        {
            Selected = d;
            Invalidate();
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] == d)
                {
                    Rectangle dr = DotsRect(TileRect(i));
                    ShowCardMenu(d, PointToScreen(new Point(dr.Left, dr.Bottom + 2)));
                    break;
                }
            }
            return;
        }
        Game g = At(e.Location);
        if (g == null) return;
        Selected = g;
        Invalidate();
        if (e.Button == MouseButtons.Right && !IsSystemTile(g))
        {
            ShowCardMenu(g, PointToScreen(e.Location));
            return;
        }
        if (Picked != null) Picked(this, EventArgs.Empty);
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (At(e.Location) != null && Activated != null) Activated(this, EventArgs.Empty);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (bgImage != null && ClientSize.Width > 0 && ClientSize.Height > 0)
        {
            float scale = Math.Max(ClientSize.Width / (float)bgImage.Width, ClientSize.Height / (float)bgImage.Height);
            float dw = bgImage.Width * scale;
            float dh = bgImage.Height * scale;
            float dx = (ClientSize.Width - dw) / 2f;
            float dy = (ClientSize.Height - dh) / 2f;
            var cm = new System.Drawing.Imaging.ColorMatrix();
            cm.Matrix33 = 0.14f;
            using (var ia = new System.Drawing.Imaging.ImageAttributes())
            {
                ia.SetColorMatrix(cm);
                e.Graphics.InterpolationMode = InterpolationMode.Low;
                e.Graphics.DrawImage(bgImage, new Rectangle((int)dx, (int)dy, (int)dw, (int)dh), 0, 0, bgImage.Width, bgImage.Height, GraphicsUnit.Pixel, ia);
            }
        }
        if (items.Count == 0)
        {
            TextRenderer.DrawText(e.Graphics, EmptyText, Font, new Point(Gap, Gap), Color.FromArgb(179, 179, 179));
            return;
        }
        for (int i = 0; i < items.Count; i++)
        {
            Rectangle r = TileRect(i);
            if (!r.IntersectsWith(e.ClipRectangle)) continue;
            Game g = items[i];
            var prevMode = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath clipPath = CoverCache.RoundedPath(r, 8))
            {
                e.Graphics.SetClip(clipPath);
            Image cover = CoverCache.Get(Root, g, W, H, Caption);
            if (cover != null) e.Graphics.DrawImage(cover, r);
            else
            {
                CoverCache.DrawRetroFallback(e.Graphics, r, g.Platform ?? g.Name, g.Family, Caption);
            }
            if (!(g.Key != null && g.Key.StartsWith("sys:", StringComparison.Ordinal)))
            {
                string tag = (g.Platform ?? "").ToUpperInvariant();
                if (tag.Length > 14) tag = tag.Substring(0, 14);
                using (var tagFont = new Font("Consolas", 7.5f, FontStyle.Bold))
                {
                    Size ts = TextRenderer.MeasureText(tag, tagFont);
                    var pill = new Rectangle(r.X + 6, r.Y + 6, Math.Min(r.Width - 12, ts.Width + 8), 18);
                    using (var pillBg = new SolidBrush(Color.FromArgb(215, 16, 16, 20)))
                        e.Graphics.FillRectangle(pillBg, pill);
                    using (var pillPen = new Pen(CoverCache.FamilyAccent(g.Family), 1))
                        e.Graphics.DrawRectangle(pillPen, pill);
                    TextRenderer.DrawText(e.Graphics, tag, tagFont, pill, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
            var label = new Rectangle(r.X, r.Bottom - Caption, r.Width, Caption);
            using (var shade = new LinearGradientBrush(label, Color.FromArgb(175, 16, 16, 16), Color.FromArgb(245, 12, 12, 12), 90f))
                e.Graphics.FillRectangle(shade, label);
            using (var titleFont = new Font(Font.FontFamily, 9.2f, FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, g.Name, titleFont, new Rectangle(r.X + 8, label.Y + 6, r.Width - 16, 34), Color.White, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            string sub = (g.Key != null && g.Key.StartsWith("sys:", StringComparison.Ordinal))
                ? g.Platform
                : CoverCache.HumanSize(g.Bytes);
            TextRenderer.DrawText(e.Graphics, sub, Font, new Rectangle(r.X + 8, label.Bottom - 20, r.Width - 16, 16), Color.FromArgb(179, 179, 179), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (!IsSystemTile(g) && IsFavorite != null && IsFavorite(g))
            {
                using (var sf = new Font("Segoe UI", 11f, FontStyle.Bold))
                    TextRenderer.DrawText(e.Graphics, "★", sf, new Point(r.X + 6, r.Y + 24), Color.FromArgb(255, 195, 40), TextFormatFlags.NoPrefix);
            }
            if (!IsSystemTile(g))
            {
                Rectangle dr = DotsRect(r);
                bool hot = hoveredDots != null && hoveredDots.Key == g.Key;
                using (var dbg = new SolidBrush(Color.FromArgb(hot ? 235 : 175, hot ? 229 : 18, hot ? 9 : 18, hot ? 20 : 22)))
                    e.Graphics.FillRectangle(dbg, dr);
                using (var dpen = new Pen(Color.FromArgb(hot ? 255 : 90, 255, 255, 255), 1))
                    e.Graphics.DrawRectangle(dpen, dr);
                using (var df = new Font("Segoe UI", 11f, FontStyle.Bold))
                    TextRenderer.DrawText(e.Graphics, "⋮", df, dr, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            }
            e.Graphics.ResetClip();
            Rectangle br = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            using (GraphicsPath bPath = CoverCache.RoundedPath(br, 8))
            {
                if (Selected != null && Selected.Key == g.Key)
                    using (var pen = new Pen(Color.FromArgb(57, 255, 20), 2.5f)) e.Graphics.DrawPath(pen, bPath);
                else if (hovered != null && hovered.Key == g.Key)
                    using (var pen = new Pen(Color.FromArgb(220, 255, 255, 255), 2f)) e.Graphics.DrawPath(pen, bPath);
                else
                    using (var pen = new Pen(Color.FromArgb(38, 66, 44), 1f)) e.Graphics.DrawPath(pen, bPath);
            }
            e.Graphics.SmoothingMode = prevMode;
        }
    }
}

class NetflixRowPanel : Panel
{
    const int CardW = 176, CardH = 236, CardGap = 16, Caption = 62, HeaderH = 40, ArrowW = 34;
    readonly string category;
    readonly string headingTarget;
    readonly List<Game> items;
    readonly Func<string> getRoot;
    readonly Func<Game> getSelected;
    int scrollX = 0;
    Game hoveredGame;
    bool hoverLeft, hoverRight, hoverHeader;
    Game dragCandidate;
    Point dragStart;
    bool isDragging;

    public event Action<Game> GamePicked;
    public event Action<string> HeadingClicked;
    public event Action OrderChanged;
    public event Action<string> BannerChangeRequested;

    public NetflixRowPanel(string category, string headingTarget, List<Game> items, Func<string> getRoot, Func<Game> getSelected)
    {
        this.category = category;
        this.headingTarget = headingTarget;
        this.items = items;
        this.getRoot = getRoot;
        this.getSelected = getSelected;
        Height = HeaderH + CardH + 20;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(20, 20, 20);
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    int ContentWidth { get { return Math.Max(0, items.Count * (CardW + CardGap) - CardGap); } }
    int MaxScroll { get { return Math.Max(0, ContentWidth - Math.Max(1, ClientSize.Width - 48)); } }
    Rectangle HeaderRect { get { return new Rectangle(24, 4, Math.Max(200, ClientSize.Width - 48), 28); } }
    Rectangle LeftArrowRect { get { return new Rectangle(0, HeaderH, ArrowW, CardH); } }
    Rectangle RightArrowRect { get { return new Rectangle(ClientSize.Width - ArrowW, HeaderH, ArrowW, CardH); } }

    Rectangle CardRect(int i)
    {
        return new Rectangle(24 + i * (CardW + CardGap) - scrollX, HeaderH, CardW, CardH);
    }

    Game CardAt(Point p)
    {
        if (p.Y < HeaderH || p.Y > HeaderH + CardH) return null;
        if (scrollX > 0 && LeftArrowRect.Contains(p)) return null;
        if (scrollX < MaxScroll && RightArrowRect.Contains(p)) return null;
        for (int i = 0; i < items.Count; i++)
        {
            if (CardRect(i).Contains(p)) return items[i];
        }
        return null;
    }

    void ScrollBy(int delta)
    {
        int next = Math.Max(0, Math.Min(MaxScroll, scrollX + delta));
        if (next != scrollX) { scrollX = next; Invalidate(); }
    }

    public Game MoveSelection(int dx, Game current)
    {
        if (items == null || items.Count == 0) return null;
        int idx = current != null ? items.IndexOf(current) : -1;
        if (idx < 0) idx = 0;
        else idx = Math.Max(0, Math.Min(items.Count - 1, idx + dx));
        Game picked = items[idx];
        Rectangle r = CardRect(idx);
        if (r.Left < 24) ScrollBy(r.Left - 24);
        else if (r.Right > ClientSize.Width - 24) ScrollBy(r.Right - (ClientSize.Width - 24));
        Invalidate();
        return picked;
    }

    public void ActivateItem(Game g)
    {
        if (g != null && GamePicked != null) GamePicked(g);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (scrollX > MaxScroll) scrollX = MaxScroll;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragCandidate != null && (e.Button & MouseButtons.Left) != 0)
        {
            if (!isDragging && (Math.Abs(e.X - dragStart.X) > 6 || Math.Abs(e.Y - dragStart.Y) > 6))
            {
                isDragging = true;
                Cursor = Cursors.SizeAll;
            }
            if (isDragging)
            {
                int curIdx = items.IndexOf(dragCandidate);
                int targetIdx = (e.X - 24 + scrollX) / (CardW + CardGap);
                targetIdx = Math.Max(0, Math.Min(items.Count - 1, targetIdx));
                if (curIdx >= 0 && targetIdx != curIdx)
                {
                    items.RemoveAt(curIdx);
                    items.Insert(targetIdx, dragCandidate);
                    Invalidate();
                }
                return;
            }
        }

        bool l = scrollX > 0 && LeftArrowRect.Contains(e.Location);
        bool r = scrollX < MaxScroll && RightArrowRect.Contains(e.Location);
        bool h = HeaderRect.Contains(e.Location);
        Game g = (l || r || h) ? null : CardAt(e.Location);
        if (l != hoverLeft || r != hoverRight || h != hoverHeader || g != hoveredGame)
        {
            hoverLeft = l; hoverRight = r; hoverHeader = h; hoveredGame = g;
            Cursor = (l || r || h || g != null) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!isDragging && (hoverLeft || hoverRight || hoverHeader || hoveredGame != null))
        {
            hoverLeft = hoverRight = hoverHeader = false;
            hoveredGame = null;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right)
        {
            Game rg = CardAt(e.Location);
            if (rg != null && rg.Key != null && rg.Key.StartsWith("plat:", StringComparison.Ordinal))
            {
                var cm = new ContextMenuStrip { BackColor = Color.FromArgb(18, 24, 20), ForeColor = Color.White, ShowImageMargin = false };
                var setBan = new ToolStripMenuItem("Set System Banner...");
                setBan.Click += delegate { if (BannerChangeRequested != null) BannerChangeRequested(rg.Name); };
                cm.Items.Add(setBan);
                cm.Show(this, e.Location);
            }
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (scrollX > 0 && LeftArrowRect.Contains(e.Location))
        {
            ScrollBy(-Math.Max(CardW * 3, ClientSize.Width - 120));
            return;
        }
        if (scrollX < MaxScroll && RightArrowRect.Contains(e.Location))
        {
            ScrollBy(Math.Max(CardW * 3, ClientSize.Width - 120));
            return;
        }
        if (HeaderRect.Contains(e.Location))
        {
            if (HeadingClicked != null) HeadingClicked(headingTarget);
            return;
        }
        Game g = CardAt(e.Location);
        if (g != null)
        {
            dragCandidate = g;
            dragStart = e.Location;
            isDragging = false;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragCandidate == null) return;
        Game clicked = dragCandidate;
        bool wasDragging = isDragging;
        dragCandidate = null;
        isDragging = false;
        Cursor = Cursors.Default;
        if (wasDragging)
        {
            Invalidate();
            if (OrderChanged != null) OrderChanged();
        }
        else if (CardAt(e.Location) == clicked && GamePicked != null)
        {
            GamePicked(clicked);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        string root = getRoot();
        Game sel = getSelected();

        Action repaint = delegate { if (IsHandleCreated) BeginInvoke((Action)Invalidate); };
        SystemIcons.DrawIcon(e.Graphics, new Rectangle(24, 6, 24, 24), headingTarget, headingTarget, repaint);
        Color headCol = hoverHeader ? Color.FromArgb(255, 190, 40) : Color.White;
        using (var headFont = new Font("Consolas", 13.5f, FontStyle.Bold))
            TextRenderer.DrawText(e.Graphics, category.ToUpperInvariant() + "  ›", headFont, new Point(54, 7), headCol, TextFormatFlags.NoPrefix);

        using (var seeFont = new Font("Segoe UI", 9f, FontStyle.Bold))
        {
            Color seeCol = hoverHeader ? Color.FromArgb(229, 9, 20) : Color.FromArgb(165, 165, 165);
            TextRenderer.DrawText(e.Graphics, "Open library  ›", seeFont, HeaderRect, seeCol, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        for (int i = 0; i < items.Count; i++)
        {
            Rectangle r = CardRect(i);
            if (r.Right < 0 || r.Left > ClientSize.Width) continue;
            Game g = items[i];
            var prevMode = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath clipPath = CoverCache.RoundedPath(r, 8))
            {
                e.Graphics.SetClip(clipPath);
            Image customBanner = (g.Key != null && g.Key.StartsWith("plat:", StringComparison.Ordinal))
                ? SystemIcons.GetCustomBanner(g.Name)
                : null;
            if (customBanner != null)
            {
                using (var bg = new SolidBrush(Color.FromArgb(16, 18, 16)))
                    e.Graphics.FillRectangle(bg, r);
                int imgH = CardH - 30;
                float scale = Math.Min(r.Width / (float)customBanner.Width, imgH / (float)customBanner.Height);
                float dw = customBanner.Width * scale;
                float dh = customBanner.Height * scale;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(customBanner, r.X + (r.Width - dw) / 2f, r.Y + (imgH - dh) / 2f, dw, dh);
                using (var barBrush = new SolidBrush(CoverCache.FamilyAccent(g.Family)))
                    e.Graphics.FillRectangle(barBrush, r.X, r.Y, r.Width, 3);
                var subBar = new Rectangle(r.X, r.Bottom - 28, r.Width, 28);
                using (var shade = new SolidBrush(Color.FromArgb(235, 12, 14, 12)))
                    e.Graphics.FillRectangle(shade, subBar);
                using (var subFont = new Font("Consolas", 8.5f, FontStyle.Bold))
                    TextRenderer.DrawText(e.Graphics, g.Platform ?? "", subFont, new Rectangle(r.X + 8, subBar.Y + 5, r.Width - 16, 18), Color.FromArgb(255, 195, 60), TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                Image cover = CoverCache.Get(root, g, CardW, CardH, Caption);
                if (cover != null) e.Graphics.DrawImage(cover, r);
                else
                {
                    CoverCache.DrawRetroFallback(e.Graphics, r, g.Name ?? "", g.Family, Caption);
                }
                using (var barBrush = new SolidBrush(CoverCache.FamilyAccent(g.Family)))
                    e.Graphics.FillRectangle(barBrush, r.X, r.Y, r.Width, 3);

                var label = new Rectangle(r.X, r.Bottom - Caption, r.Width, Caption);
                using (var shade = new LinearGradientBrush(label, Color.FromArgb(185, 14, 14, 14), Color.FromArgb(248, 10, 10, 10), 90f))
                    e.Graphics.FillRectangle(shade, label);
                SystemIcons.DrawIcon(e.Graphics, new Rectangle(r.X + 8, label.Y + 7, 22, 22), g.Name, g.Family, repaint);
                using (var titleFont = new Font("Consolas", 10f, FontStyle.Bold))
                    TextRenderer.DrawText(e.Graphics, g.Name, titleFont, new Rectangle(r.X + 34, label.Y + 8, r.Width - 42, 24), Color.White, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                using (var subFont = new Font("Consolas", 8f))
                    TextRenderer.DrawText(e.Graphics, g.Platform ?? "", subFont, new Rectangle(r.X + 8, label.Bottom - 21, r.Width - 16, 16), Color.FromArgb(255, 195, 60), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            }
            e.Graphics.ResetClip();
            Rectangle br = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            using (GraphicsPath bPath = CoverCache.RoundedPath(br, 8))
            {
                if (sel != null && sel.Key == g.Key)
                    using (var pen = new Pen(Color.FromArgb(57, 255, 20), 2.5f)) e.Graphics.DrawPath(pen, bPath);
                else if (hoveredGame != null && hoveredGame.Key == g.Key)
                    using (var pen = new Pen(Color.White, 2f)) e.Graphics.DrawPath(pen, bPath);
                else
                    using (var pen = new Pen(Color.FromArgb(38, 66, 44), 1f)) e.Graphics.DrawPath(pen, bPath);
            }
            e.Graphics.SmoothingMode = prevMode;
        }

        if (scrollX > 0)
        {
            using (var b = new SolidBrush(Color.FromArgb(hoverLeft ? 215 : 150, 12, 12, 12)))
                e.Graphics.FillRectangle(b, LeftArrowRect);
            using (var af = new Font("Segoe UI", 20f, FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, "‹", af, LeftArrowRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        if (scrollX < MaxScroll)
        {
            using (var b = new SolidBrush(Color.FromArgb(hoverRight ? 215 : 150, 12, 12, 12)))
                e.Graphics.FillRectangle(b, RightArrowRect);
            using (var af = new Font("Segoe UI", 20f, FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, "›", af, RightArrowRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}

class NetflixHeroPanel : Panel
{
    public Game Featured;
    public List<Game> FeaturedSamples = new List<Game>();
    public string Root = "";
    public int TotalGames = 0;
    public int TotalSystems = 0;
    public int CarouselIndex = 0;
    public int CarouselCount = 0;
    public event EventHandler OpenClicked;
    public event EventHandler PrevClicked;
    public event EventHandler RandomClicked;

    readonly Button openBtn = new Button();
    readonly Button prevBtn = new Button();
    readonly Button randomBtn = new Button();

    public NetflixHeroPanel()
    {
        Height = 296;
        Dock = DockStyle.Top;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(11, 14, 12);
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

        openBtn.Text = "▶  OPEN LIBRARY";
        openBtn.Width = 152;
        openBtn.Height = 36;
        openBtn.FlatStyle = FlatStyle.Flat;
        openBtn.FlatAppearance.BorderColor = Color.FromArgb(140, 255, 90);
        openBtn.FlatAppearance.BorderSize = 1;
        openBtn.BackColor = Color.FromArgb(32, 165, 20);
        openBtn.ForeColor = Color.White;
        openBtn.Font = new Font("Consolas", 10f, FontStyle.Bold);
        openBtn.Cursor = Cursors.Hand;
        openBtn.Click += delegate { if (OpenClicked != null) OpenClicked(this, EventArgs.Empty); };

        prevBtn.Text = "‹";
        prevBtn.Width = 34;
        prevBtn.Height = 36;
        prevBtn.FlatStyle = FlatStyle.Flat;
        prevBtn.FlatAppearance.BorderColor = Color.FromArgb(52, 84, 58);
        prevBtn.BackColor = Color.FromArgb(20, 28, 22);
        prevBtn.ForeColor = Color.White;
        prevBtn.Font = new Font("Consolas", 13f, FontStyle.Bold);
        prevBtn.Cursor = Cursors.Hand;
        prevBtn.Click += delegate { if (PrevClicked != null) PrevClicked(this, EventArgs.Empty); };

        randomBtn.Text = "›";
        randomBtn.Width = 34;
        randomBtn.Height = 36;
        randomBtn.FlatStyle = FlatStyle.Flat;
        randomBtn.FlatAppearance.BorderColor = Color.FromArgb(52, 84, 58);
        randomBtn.BackColor = Color.FromArgb(20, 28, 22);
        randomBtn.ForeColor = Color.White;
        randomBtn.Font = new Font("Consolas", 13f, FontStyle.Bold);
        randomBtn.Cursor = Cursors.Hand;
        randomBtn.Click += delegate { if (RandomClicked != null) RandomClicked(this, EventArgs.Empty); };

        Controls.Add(openBtn);
        Controls.Add(prevBtn);
        Controls.Add(randomBtn);
        RepositionButtons();
    }

    void RepositionButtons()
    {
        int rightX = Math.Max(340, (int)(ClientSize.Width * 0.60f) + 16);
        int btnY = Math.Max(180, Height - 58);
        openBtn.Left = rightX;
        openBtn.Top = btnY;
        prevBtn.Left = rightX + 160;
        prevBtn.Top = btnY;
        randomBtn.Left = rightX + 200;
        randomBtn.Top = btnY;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RepositionButtons();
        Invalidate();
    }

    public void SetFeatured(Game g, List<Game> samples, int idx, int totalCount)
    {
        Featured = g;
        FeaturedSamples = samples ?? new List<Game>();
        CarouselIndex = idx;
        CarouselCount = totalCount;
        openBtn.Visible = g != null;
        prevBtn.Visible = totalCount > 1;
        randomBtn.Visible = totalCount > 1;
        RepositionButtons();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (var bg = new SolidBrush(Color.FromArgb(11, 14, 12)))
            e.Graphics.FillRectangle(bg, ClientRectangle);

        using (var secFont = new Font("Consolas", 10.5f, FontStyle.Bold))
            TextRenderer.DrawText(e.Graphics, "FEATURED & RECOMMENDED", secFont, new Point(24, 10), Color.FromArgb(217, 239, 224), TextFormatFlags.NoPrefix);

        string kpiText = TotalGames + " GAMES  •  " + TotalSystems + " SYSTEMS  •  PLAYED: " + PlayStats.FormatMinutes(PlayStats.TotalMinutes());
        using (var kpiFont = new Font("Consolas", 8.5f, FontStyle.Bold))
            TextRenderer.DrawText(e.Graphics, kpiText, kpiFont, new Rectangle(24, 10, Math.Max(200, ClientSize.Width - 48), 20), Color.FromArgb(57, 255, 20), TextFormatFlags.Right | TextFormatFlags.NoPrefix);

        if (Featured == null)
        {
            using (var f = new Font("Consolas", 16f, FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, "Welcome to SWB Store & Arcade", f, new Point(24, 70), Color.White, TextFormatFlags.NoPrefix);
            using (var sub = new Font("Segoe UI", 10f))
                TextRenderer.DrawText(e.Graphics, "Press Scan library to load your platforms and games.", sub, new Point(24, 108), Color.FromArgb(134, 179, 146), TextFormatFlags.NoPrefix);
            return;
        }

        int boxX = 24;
        int boxY = 34;
        int boxW = Math.Max(520, ClientSize.Width - 48);
        int boxH = Math.Max(180, Height - 52);
        int leftW = (int)(boxW * 0.58f);
        int rightW = boxW - leftW;

        var leftRect = new Rectangle(boxX, boxY, leftW, boxH);
        var rightRect = new Rectangle(boxX + leftW, boxY, rightW, boxH);

        using (var lbg = new SolidBrush(Color.FromArgb(15, 20, 17)))
            e.Graphics.FillRectangle(lbg, leftRect);

        Image heroImg = SystemIcons.GetCustomBanner(Featured.Name) ?? CoverCache.Get(Root, Featured, leftW, boxH, 0);
        if (heroImg != null)
        {
            float scale = Math.Min(leftW / (float)heroImg.Width, boxH / (float)heroImg.Height);
            float dw = heroImg.Width * scale, dh = heroImg.Height * scale;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(heroImg, leftRect.X + (leftW - dw) / 2f, leftRect.Y + (boxH - dh) / 2f, dw, dh);
        }
        else
        {
            CoverCache.DrawRetroFallback(e.Graphics, leftRect, Featured.Name, Featured.Family, 0);
        }

        using (var rbg = new LinearGradientBrush(rightRect, Color.FromArgb(18, 25, 20), Color.FromArgb(12, 16, 13), 90f))
            e.Graphics.FillRectangle(rbg, rightRect);

        int rx = rightRect.X + 16;
        int rw = Math.Max(140, rightRect.Width - 32);

        using (var titleFont = new Font("Consolas", 16f, FontStyle.Bold))
            TextRenderer.DrawText(e.Graphics, Featured.Name, titleFont, new Rectangle(rx, rightRect.Y + 12, rw, 34), Color.White, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        int thumbW = Math.Max(60, (rw - 10) / 2);
        int thumbH = 54;
        for (int i = 0; i < 4; i++)
        {
            int tx = rx + (i % 2) * (thumbW + 8);
            int ty = rightRect.Y + 52 + (i / 2) * (thumbH + 6);
            var tr = new Rectangle(tx, ty, thumbW, thumbH);
            using (var tb = new SolidBrush(Color.FromArgb(12, 16, 13)))
                e.Graphics.FillRectangle(tb, tr);
            if (i < FeaturedSamples.Count)
            {
                Image thumb = CoverCache.Get(Root, FeaturedSamples[i], thumbW, thumbH, 0);
                if (thumb != null)
                    e.Graphics.DrawImage(thumb, tr);
                else
                    using (var tf = new Font("Consolas", 7.5f))
                        TextRenderer.DrawText(e.Graphics, FeaturedSamples[i].Name, tf, tr, Color.FromArgb(170, 210, 180), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            using (var tp = new Pen(Color.FromArgb(38, 66, 44), 1))
                e.Graphics.DrawRectangle(tp, tr);
        }

        string meta = (Featured.Family ?? "SYSTEM").ToUpperInvariant() + "  •  " + Featured.Platform;
        using (var metaFont = new Font("Consolas", 9f, FontStyle.Bold))
            TextRenderer.DrawText(e.Graphics, meta, metaFont, new Rectangle(rx, rightRect.Y + 172, rw, 22), Color.FromArgb(255, 184, 0), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        using (var outer = new Pen(Color.FromArgb(44, 78, 52), 1))
            e.Graphics.DrawRectangle(outer, boxX, boxY, boxW - 1, boxH - 1);

        if (CarouselCount > 1)
        {
            int dots = Math.Min(12, CarouselCount);
            int dotW = 14, dotGap = 5;
            int startX = boxX + (boxW - (dots * (dotW + dotGap) - dotGap)) / 2;
            int dotY = boxY + boxH + 7;
            for (int d = 0; d < dots; d++)
            {
                bool active = d == (CarouselIndex % dots);
                using (var db = new SolidBrush(active ? Color.FromArgb(57, 255, 20) : Color.FromArgb(42, 62, 46)))
                    e.Graphics.FillRectangle(db, startX + d * (dotW + dotGap), dotY, dotW, 4);
            }
        }
    }
}

class NetflixHomePanel : Panel
{
    public Func<Dictionary<string, List<Game>>> GetCollections;
    public Action<string> OnSetSystemBanner;
    readonly NetflixHeroPanel hero = new NetflixHeroPanel();
    readonly Splitter heroSplitter = new Splitter();
    readonly Panel rowsHost = new Panel();
    readonly Dictionary<string, List<string>> customOrder = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    List<Game> platformCards = new List<Game>();
    List<Game> allLibraryGames = new List<Game>();
    int heroIndex = 0;
    public string Root = "";
    public Game Selected;
    public event Action<string> PlatformSelected;

    static string OrderPath
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher", "platform_order.txt"); }
    }

    void LoadOrder()
    {
        customOrder.Clear();
        try
        {
            if (!File.Exists(OrderPath)) return;
            foreach (string line in File.ReadAllLines(OrderPath, Encoding.UTF8))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string fam = line.Substring(0, eq).Trim();
                var list = line.Substring(eq + 1).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
                customOrder[fam] = list;
            }
        }
        catch { }
    }

    void SaveOrder()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OrderPath));
            var lines = new List<string>();
            foreach (var kv in customOrder)
                lines.Add(kv.Key + "=" + String.Join("|", kv.Value.ToArray()));
            File.WriteAllLines(OrderPath, lines, Encoding.UTF8);
        }
        catch { }
    }

    public NetflixHomePanel()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(20, 20, 20);
        DoubleBuffered = true;
        LoadOrder();

        heroSplitter.Dock = DockStyle.Top;
        heroSplitter.Height = 6;
        heroSplitter.MinSize = 240;
        heroSplitter.MinExtra = 180;
        heroSplitter.BackColor = Color.FromArgb(34, 34, 34);
        heroSplitter.Cursor = Cursors.HSplit;

        rowsHost.Dock = DockStyle.Fill;
        rowsHost.AutoScroll = true;
        rowsHost.BackColor = Color.FromArgb(20, 20, 20);

        hero.Visible = false;
        heroSplitter.Visible = false;
        Controls.Add(rowsHost);

        hero.OpenClicked += delegate
        {
            if (hero.Featured != null && PlatformSelected != null)
                PlatformSelected(hero.Featured.Name);
        };
        hero.PrevClicked += delegate
        {
            if (platformCards.Count == 0) return;
            heroIndex = (heroIndex - 1 + platformCards.Count) % platformCards.Count;
            Selected = platformCards[heroIndex];
            UpdateHero();
            RefreshRows();
        };
        hero.RandomClicked += delegate
        {
            if (platformCards.Count == 0) return;
            heroIndex = (heroIndex + 1) % platformCards.Count;
            Selected = platformCards[heroIndex];
            UpdateHero();
            RefreshRows();
        };
    }

    void UpdateHero()
    {
        var samples = new List<Game>();
        if (Selected != null)
        {
            samples = allLibraryGames
                .Where(g => String.Equals(g.Platform, Selected.Name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(g => !String.IsNullOrEmpty(g.Art) ? 1 : 0)
                .ThenBy(g => g.Name)
                .Take(4)
                .ToList();
        }
        hero.SetFeatured(Selected, samples, heroIndex, platformCards.Count);
    }

    int activeRowIdx = 0;

    List<NetflixRowPanel> GetRowsTopToBottom()
    {
        var list = new List<NetflixRowPanel>();
        for (int i = rowsHost.Controls.Count - 1; i >= 0; i--)
        {
            var r = rowsHost.Controls[i] as NetflixRowPanel;
            if (r != null) list.Add(r);
        }
        return list;
    }

    public void MoveSelection(int dx, int dy)
    {
        var rows = GetRowsTopToBottom();
        if (rows.Count == 0) return;
        activeRowIdx = Math.Max(0, Math.Min(rows.Count - 1, activeRowIdx + dy));
        NetflixRowPanel row = rows[activeRowIdx];
        Game next = row.MoveSelection(dx, Selected);
        if (next != null) Selected = next;
        rowsHost.ScrollControlIntoView(row);
        RefreshRows();
    }

    public void ActivateSelection()
    {
        var rows = GetRowsTopToBottom();
        if (rows.Count == 0 || Selected == null) return;
        activeRowIdx = Math.Max(0, Math.Min(rows.Count - 1, activeRowIdx));
        rows[activeRowIdx].ActivateItem(Selected);
    }

    public void RefreshRows()
    {
        foreach (Control c in rowsHost.Controls) c.Invalidate();
    }

    public event Action<Game> RecentGameClicked;
    public event Action OpenFeedsClicked;

    public Func<Game, bool> IsFavorite;

    public void ShowLibrary(List<Game> games)
    {
        var all = games ?? new List<Game>();
        allLibraryGames = all;
        hero.Root = Root;
        hero.TotalGames = all.Count;

        platformCards = all
            .GroupBy(g => g.Platform ?? "Other")
            .Select(grp =>
            {
                long total = 0;
                string art = null;
                int count = 0;
                foreach (var g in grp)
                {
                    total += g.Bytes;
                    count++;
                    if (art == null && !String.IsNullOrEmpty(g.Art)) art = g.Art;
                }
                string fam = grp.First().Family ?? Library.FamilyOf(grp.Key);
                return new Game
                {
                    Key = "plat:" + grp.Key,
                    Name = grp.Key,
                    Family = fam,
                    Platform = count + (count == 1 ? " game" : " games") + " · " + CoverCache.HumanSize(total),
                    Bytes = total,
                    Art = art
                };
            })
            .OrderByDescending(p => p.Bytes)
            .ThenBy(p => p.Name)
            .ToList();

        if (Selected == null || !platformCards.Any(p => p.Key == Selected.Key))
        {
            Selected = platformCards.FirstOrDefault(p => p.Art != null) ?? platformCards.FirstOrDefault();
            heroIndex = Selected != null ? platformCards.IndexOf(Selected) : 0;
        }
        hero.TotalSystems = platformCards.Count;
        UpdateHero();

        rowsHost.SuspendLayout();
        while (rowsHost.Controls.Count > 0)
        {
            Control c = rowsHost.Controls[0];
            rowsHost.Controls.RemoveAt(0);
            c.Dispose();
        }

        // 2. Family platform cabinet rows
        if (platformCards.Count > 0)
        {
            var familyOrder = new[] { "Nintendo", "Super Nintendo", "Sega", "Sony", "Xbox", "PC", "Atari", "NEC", "SNK", "Other" };
            var familyGroups = platformCards
                .GroupBy(p => p.Family ?? "Other")
                .OrderBy(grp =>
                {
                    int idx = Array.IndexOf(familyOrder, grp.Key);
                    return idx >= 0 ? idx : 999;
                })
                .ThenBy(grp => grp.Key)
                .ToList();

            for (int i = familyGroups.Count - 1; i >= 0; i--)
            {
                var grp = familyGroups[i];
                string famKey = grp.Key;
                List<string> savedList;
                customOrder.TryGetValue(famKey, out savedList);
                var rowItems = grp.OrderBy(p =>
                {
                    if (savedList != null)
                    {
                        int pos = savedList.FindIndex(n => String.Equals(n, p.Name, StringComparison.OrdinalIgnoreCase));
                        if (pos >= 0) return pos;
                    }
                    return 9999;
                }).ThenBy(p => p.Name).ToList();
                int totalGames = all.Count(g => String.Equals(g.Family ?? "Other", famKey, StringComparison.OrdinalIgnoreCase));
                string heading = famKey + "  (" + totalGames + (totalGames == 1 ? " game)" : " games)");
                var row = new NetflixRowPanel(heading, famKey, rowItems, delegate { return Root; }, delegate { return Selected; });
                row.Dock = DockStyle.Top;
                row.GamePicked += delegate(Game p)
                {
                    Selected = p;
                    heroIndex = Math.Max(0, platformCards.IndexOf(p));
                    UpdateHero();
                    RefreshRows();
                    if (PlatformSelected != null) PlatformSelected(p.Name);
                };
                row.HeadingClicked += delegate(string famName)
                {
                    if (PlatformSelected != null) PlatformSelected(famName);
                };
                row.OrderChanged += delegate
                {
                    customOrder[famKey] = rowItems.Select(p => p.Name).ToList();
                    SaveOrder();
                };
                row.BannerChangeRequested += delegate(string platName)
                {
                    if (OnSetSystemBanner != null) OnSetSystemBanner(platName);
                };
                rowsHost.Controls.Add(row);
            }
        }

        // 3. RECOMMENDED FOR YOU row (unplayed games from your library, prioritizing games with box art)
        var recGames = all
            .Where(g => String.IsNullOrEmpty(PlayStats.Get(g).LastPlayed))
            .OrderByDescending(g => !String.IsNullOrEmpty(g.Art) ? 1 : 0)
            .ThenBy(g => (g.Name ?? "").GetHashCode() ^ DateTime.Now.DayOfYear)
            .Take(12)
            .ToList();
        if (recGames.Count > 0)
        {
            var recRow = new NetflixRowPanel("RECOMMENDED FOR YOU  (" + recGames.Count + " picks)", "All games", recGames, delegate { return Root; }, delegate { return Selected; });
            recRow.Dock = DockStyle.Top;
            recRow.GamePicked += delegate(Game g)
            {
                if (RecentGameClicked != null) RecentGameClicked(g);
            };
            recRow.HeadingClicked += delegate
            {
                if (PlatformSelected != null) PlatformSelected("All games");
            };
            rowsHost.Controls.Add(recRow);
        }

        // 3a. Custom Collections rows
        if (GetCollections != null)
        {
            var cols = GetCollections();
            foreach (var kv in cols)
            {
                if (kv.Value == null || kv.Value.Count == 0) continue;
                string colName = kv.Key;
                var cRow = new NetflixRowPanel("📁 " + colName.ToUpperInvariant() + "  (" + kv.Value.Count + ")", "col:" + colName, kv.Value, delegate { return Root; }, delegate { return Selected; });
                cRow.Dock = DockStyle.Top;
                cRow.GamePicked += delegate(Game g) { if (RecentGameClicked != null) RecentGameClicked(g); };
                cRow.HeadingClicked += delegate { if (PlatformSelected != null) PlatformSelected("col:" + colName); };
                rowsHost.Controls.Add(cRow);
            }
        }

        // 3b. FAVORITES row
        var favGames = IsFavorite != null ? all.Where(g => IsFavorite(g)).OrderBy(g => g.Name).ToList() : new List<Game>();
        if (favGames.Count > 0)
        {
            var favRow = new NetflixRowPanel("★ FAVORITES  (" + favGames.Count + ")", "All games", favGames, delegate { return Root; }, delegate { return Selected; });
            favRow.Dock = DockStyle.Top;
            favRow.GamePicked += delegate(Game g)
            {
                if (RecentGameClicked != null) RecentGameClicked(g);
            };
            favRow.HeadingClicked += delegate
            {
                if (PlatformSelected != null) PlatformSelected("All games");
            };
            rowsHost.Controls.Add(favRow);
        }

        // 4. Top of Home: CONTINUE PLAYING row
        var recentGames = all
            .Select(g => new { Game = g, Stats = PlayStats.Get(g) })
            .Where(x => !String.IsNullOrEmpty(x.Stats.LastPlayed))
            .OrderByDescending(x => x.Stats.LastPlayed)
            .ThenByDescending(x => x.Stats.Minutes)
            .Take(12)
            .Select(x => x.Game)
            .ToList();
        if (recentGames.Count > 0)
        {
            var recentRow = new NetflixRowPanel("CONTINUE PLAYING  (" + recentGames.Count + ")", "All games", recentGames, delegate { return Root; }, delegate { return Selected; });
            recentRow.Dock = DockStyle.Top;
            recentRow.GamePicked += delegate(Game g)
            {
                if (RecentGameClicked != null) RecentGameClicked(g);
            };
            recentRow.HeadingClicked += delegate
            {
                if (PlatformSelected != null) PlatformSelected("All games");
            };
            rowsHost.Controls.Add(recentRow);
        }
        // 5. Very Top of Home: Modern horizontal LATEST GAME FEEDS strip
        var homeFeedsHost = new Panel
        {
            Dock = DockStyle.Top,
            Height = 250,
            BackColor = Color.FromArgb(11, 14, 12),
            Padding = new Padding(24, 10, 24, 8)
        };
        var feedsHead = new Label
        {
            Text = "Latest Game Feeds",
            Left = 24, Top = 10, Width = 200, Height = 26,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        feedsHead.Click += delegate { if (OpenFeedsClicked != null) OpenFeedsClicked(); };

        var liveBadge = new Label
        {
            Text = "● LIVE",
            Left = 228, Top = 14, Width = 62, Height = 20,
            Font = new Font("Consolas", 8.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(57, 255, 20),
            BackColor = Color.FromArgb(18, 36, 22),
            TextAlign = ContentAlignment.MiddleCenter,
            Cursor = Cursors.Hand
        };
        liveBadge.Click += delegate { if (OpenFeedsClicked != null) OpenFeedsClicked(); };

        var viewAllFeeds = new Label
        {
            Text = "View all  ›",
            Width = 100, Height = 24,
            Left = 300,
            Top = 12,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(134, 179, 146),
            TextAlign = ContentAlignment.MiddleRight,
            Cursor = Cursors.Hand
        };
        viewAllFeeds.Click += delegate { if (OpenFeedsClicked != null) OpenFeedsClicked(); };

        int feedOffset = 0;
        var feedPrevBtn = new Button
        {
            Text = "‹",
            Left = 24, Top = 44, Width = 32, Height = 188,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(18, 25, 20),
            ForeColor = Color.FromArgb(57, 255, 20),
            Font = new Font("Consolas", 14f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Visible = false
        };
        feedPrevBtn.FlatAppearance.BorderColor = Color.FromArgb(38, 66, 44);

        var feedNextBtn = new Button
        {
            Text = "›",
            Left = 400, Top = 44, Width = 32, Height = 188,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(18, 25, 20),
            ForeColor = Color.FromArgb(57, 255, 20),
            Font = new Font("Consolas", 14f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Visible = false
        };
        feedNextBtn.FlatAppearance.BorderColor = Color.FromArgb(38, 66, 44);

        var feedsStrip = new Panel
        {
            Left = 64, Top = 44,
            Width = 340,
            Height = 192,
            BackColor = Color.FromArgb(11, 14, 12)
        };
        Action positionFeedControls = delegate
        {
            int w = homeFeedsHost.ClientSize.Width;
            viewAllFeeds.Left = Math.Max(300, w - 124);
            feedPrevBtn.Left = 24;
            feedNextBtn.Left = Math.Max(260, w - 56);
            feedsStrip.Left = 64;
            feedsStrip.Width = Math.Max(200, w - 128);
            feedPrevBtn.BringToFront();
            feedNextBtn.BringToFront();
        };
        homeFeedsHost.Resize += delegate { positionFeedControls(); };
        var feedsLoadingLbl = new Label
        {
            Text = "Loading latest Steam releases & gaming news...",
            Left = 0, Top = 14, Width = 500, Height = 24,
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = Color.FromArgb(134, 179, 146)
        };
        feedsStrip.Controls.Add(feedsLoadingLbl);
        homeFeedsHost.Controls.AddRange(new Control[] { feedsHead, liveBadge, viewAllFeeds, feedPrevBtn, feedsStrip, feedNextBtn });
        positionFeedControls();
        rowsHost.Controls.Add(homeFeedsHost);

        Action<List<FeedItem>> layoutFeedCards = null;
        List<FeedItem> loadedFeedItems = new List<FeedItem>();
        feedPrevBtn.Click += delegate
        {
            if (loadedFeedItems.Count == 0) return;
            feedOffset = Math.Max(0, feedOffset - 1);
            layoutFeedCards(loadedFeedItems);
        };
        feedNextBtn.Click += delegate
        {
            if (loadedFeedItems.Count == 0) return;
            int cols = Math.Max(2, Math.Min(3, feedsStrip.ClientSize.Width / 300));
            if (feedOffset + cols < loadedFeedItems.Count)
            {
                feedOffset++;
                layoutFeedCards(loadedFeedItems);
            }
        };

        layoutFeedCards = delegate(List<FeedItem> items)
        {
            if (feedsStrip.IsDisposed) return;
            feedsStrip.SuspendLayout();
            while (feedsStrip.Controls.Count > 0)
            {
                Control c = feedsStrip.Controls[0];
                feedsStrip.Controls.RemoveAt(0);
                c.Dispose();
            }
            if (items == null || items.Count == 0)
            {
                feedPrevBtn.Visible = false;
                feedNextBtn.Visible = false;
                feedsStrip.Controls.Add(new Label
                {
                    Text = "No feed items available right now. Click View all to refresh.",
                    Left = 0, Top = 14, Width = 540, Height = 24,
                    Font = new Font("Segoe UI", 9.5f),
                    ForeColor = Color.FromArgb(134, 179, 146)
                });
                feedsStrip.ResumeLayout(true);
                return;
            }
            int cols = Math.Max(2, Math.Min(3, feedsStrip.ClientSize.Width / 300));
            if (feedOffset > Math.Max(0, items.Count - cols)) feedOffset = Math.Max(0, items.Count - cols);
            feedPrevBtn.Visible = feedOffset > 0;
            feedNextBtn.Visible = feedOffset + cols < items.Count;

            int gap = 12;
            int cardW = Math.Max(170, (feedsStrip.ClientSize.Width - gap * (cols - 1)) / cols);
            int count = Math.Min(cols, items.Count - feedOffset);
            for (int fi = 0; fi < count; fi++)
            {
                FeedItem fItem = items[feedOffset + fi];
                bool isHover = false;
                bool isSteam = fItem.Source.Contains("STEAM");
                Color accentCol = isSteam ? Color.FromArgb(57, 255, 20) : Color.FromArgb(255, 184, 0);

                var fc = new Panel
                {
                    Left = fi * (cardW + gap), Top = 0, Width = cardW, Height = 186,
                    BackColor = Color.FromArgb(18, 25, 20),
                    Cursor = Cursors.Hand
                };
                fc.Region = new Region(CoverCache.RoundedPath(new Rectangle(0, 0, fc.Width, fc.Height), 8));
                fc.Paint += delegate(object ps, PaintEventArgs pe)
                {
                    pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var topBar = new SolidBrush(accentCol))
                        pe.Graphics.FillRectangle(topBar, 0, 0, fc.Width, 3);
                    using (var bPath = CoverCache.RoundedPath(new Rectangle(0, 0, fc.Width - 1, fc.Height - 1), 8))
                    using (var pen = new Pen(isHover ? accentCol : Color.FromArgb(38, 66, 44), isHover ? 1.5f : 1f))
                        pe.Graphics.DrawPath(pen, bPath);
                };

                bool hasImg = !String.IsNullOrEmpty(fItem.ImageUrl);
                int txW = Math.Max(120, cardW - 24);
                PictureBox fPic = null;
                if (hasImg)
                {
                    fPic = new PictureBox
                    {
                        Left = 10, Top = 10, Width = cardW - 20, Height = 88,
                        BackColor = Color.FromArgb(11, 14, 12),
                        SizeMode = PictureBoxSizeMode.Zoom,
                        Cursor = Cursors.Hand
                    };
                    FeedsPanel.LoadImageAsync(fItem.ImageUrl, fPic);
                    fc.Controls.Add(fPic);
                }

                int textTop = hasImg ? 104 : 16;
                var sLbl = new Label
                {
                    Left = 12, Top = textTop, Width = txW, Height = 16,
                    Font = new Font("Consolas", 8f, FontStyle.Bold),
                    ForeColor = accentCol,
                    Text = fItem.Source,
                    Cursor = Cursors.Hand
                };
                var tLbl = new Label
                {
                    Left = 12, Top = textTop + 20, Width = txW, Height = 40,
                    Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
                    ForeColor = Color.White,
                    Text = fItem.Title,
                    Cursor = Cursors.Hand
                };
                var dLbl = new Label
                {
                    Left = 12, Top = 162, Width = txW, Height = 18,
                    Font = new Font("Segoe UI", 8.5f),
                    ForeColor = Color.FromArgb(134, 179, 146),
                    Text = (String.IsNullOrEmpty(fItem.Date) ? "Latest" : fItem.Date) + "  •  Read more ›",
                    Cursor = Cursors.Hand
                };

                EventHandler enter = delegate { isHover = true; fc.BackColor = Color.FromArgb(24, 34, 27); fc.Invalidate(); };
                EventHandler leave = delegate { isHover = false; fc.BackColor = Color.FromArgb(18, 25, 20); fc.Invalidate(); };
                EventHandler openFeed = delegate
                {
                    try { Process.Start(new ProcessStartInfo { FileName = fItem.Url, UseShellExecute = true }); }
                    catch { }
                };
                var ctrls = fPic != null ? new Control[] { fc, fPic, sLbl, tLbl, dLbl } : new Control[] { fc, sLbl, tLbl, dLbl };
                foreach (Control c in ctrls)
                {
                    c.MouseEnter += enter;
                    c.MouseLeave += leave;
                    c.Click += openFeed;
                }
                fc.Controls.AddRange(new Control[] { sLbl, tLbl, dLbl });
                feedsStrip.Controls.Add(fc);
            }
            feedsStrip.ResumeLayout(true);
        };

        feedsStrip.Resize += delegate
        {
            if (loadedFeedItems.Count > 0) layoutFeedCards(loadedFeedItems);
        };

        FeedsPanel.GetHomeFeedsAsync(delegate(List<FeedItem> feedItems)
        {
            loadedFeedItems = feedItems ?? new List<FeedItem>();
            layoutFeedCards(loadedFeedItems);
        });

        rowsHost.ResumeLayout(true);
    }
}

// Maps systems → emulator executable + args. Prefers RetroArch cores when configured.
static class Emulators
{
    static string ConfigPath
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher", "emulators.txt"); }
    }

    static readonly Dictionary<string, string> CoreNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        {"nes", "nestopia_libretro.dll"},
        {"snes", "snes9x_libretro.dll"},
        {"mega drive", "genesis_plus_gx_libretro.dll"},
        {"genesis", "genesis_plus_gx_libretro.dll"},
        {"master system", "genesis_plus_gx_libretro.dll"},
        {"game gear", "genesis_plus_gx_libretro.dll"},
        {"game boy", "gambatte_libretro.dll"},
        {"game boy color", "gambatte_libretro.dll"},
        {"game boy advance", "mgba_libretro.dll"},
        {"nintendo 64", "mupen64plus_next_libretro.dll"},
        {"nintendo ds", "melonds_libretro.dll"},
        {"playstation", "mednafen_psx_hw_libretro.dll"},
        {"psp", "ppsspp_libretro.dll"},
        {"dreamcast", "flycast_libretro.dll"},
        {"pc engine", "mednafen_pce_fast_libretro.dll"},
        {"atari 2600", "stella_libretro.dll"},
        {"wii", "dolphin_libretro.dll"},
        {"gamecube", "dolphin_libretro.dll"},
        {"gamecube / wii", "dolphin_libretro.dll"}
    };

    public static string RetroArchPath = "";
    public static string CoresPath = "";
    public static bool MesenInitDone = false;
    public static bool EmuPackInitDone = false;
    public static string MesenVersion = "";
    // Optional per-platform override: platform → full exe path (standalone)
    public static readonly Dictionary<string, string> Standalone = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static string MesenDir
    {
        get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "Mesen"); }
    }

    public static string MesenExePath
    {
        get { return Path.Combine(MesenDir, "Mesen.exe"); }
    }

    public static void Load()
    {
        try
        {
            string path = ConfigPath;
            if (!File.Exists(path)) { AutoDetect(); return; }
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.StartsWith("retroarch=", StringComparison.OrdinalIgnoreCase))
                    RetroArchPath = line.Substring(10).Trim();
                else if (line.StartsWith("cores=", StringComparison.OrdinalIgnoreCase))
                    CoresPath = line.Substring(6).Trim();
                else if (line.StartsWith("mesen_ver=", StringComparison.OrdinalIgnoreCase))
                    MesenVersion = line.Substring(10).Trim();
                else if (line.StartsWith("emupack_init=", StringComparison.OrdinalIgnoreCase))
                    EmuPackInitDone = line.Substring(13).Trim() == "1";
                else if (line.StartsWith("mesen_init=", StringComparison.OrdinalIgnoreCase))
                    MesenInitDone = line.Substring(11).Trim() == "1";
                else if (line.StartsWith("standalone:", StringComparison.OrdinalIgnoreCase))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 11)
                        Standalone[line.Substring(11, eq - 11).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            if (String.IsNullOrEmpty(RetroArchPath)) AutoDetect();
        }
        catch { AutoDetect(); }
    }

    public static void Save()
    {
        string dir = Path.GetDirectoryName(ConfigPath);
        Directory.CreateDirectory(dir);
        var lines = new List<string>();
        lines.Add("retroarch=" + (RetroArchPath ?? ""));
        lines.Add("cores=" + (CoresPath ?? ""));
        lines.Add("mesen_init=" + (MesenInitDone ? "1" : "0"));
        lines.Add("emupack_init=" + (EmuPackInitDone ? "1" : "0"));
        lines.Add("mesen_ver=" + (MesenVersion ?? ""));
        foreach (var kv in Standalone)
            if (!String.IsNullOrEmpty(kv.Value))
                lines.Add("standalone:" + kv.Key + "=" + kv.Value);
        File.WriteAllLines(ConfigPath, lines, Encoding.UTF8);
    }

    public static void AutoDetect()
    {
        string[] candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RetroArch", "retroarch.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "RetroArch", "retroarch.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "RetroArch", "retroarch.exe"),
            @"C:\RetroArch\retroarch.exe",
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RetroArch", "retroarch.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "retroarch.exe")
        };
        foreach (string c in candidates)
        {
            if (File.Exists(c))
            {
                RetroArchPath = c;
                string cores = Path.Combine(Path.GetDirectoryName(c), "cores");
                if (Directory.Exists(cores)) CoresPath = cores;
                break;
            }
        }

        // Bundled standalone emulators next to the launcher
        string emuRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators");
        string mesen = Path.Combine(emuRoot, "Mesen", "Mesen.exe");
        if (File.Exists(mesen))
        {
            foreach (string sys in new[] { "NES", "Game Boy", "Game Boy Color", "Game Boy Advance", "PC Engine" })
            {
                Standalone[sys] = mesen;
                Standalone[sys.ToLowerInvariant()] = mesen;
            }
        }
        RegisterBundled(emuRoot, "RMG", "RMG.exe", new[] { "Nintendo 64" });
        RegisterBundled(emuRoot, "melonDS", "melonDS.exe", new[] { "Nintendo DS" });
        RegisterBundled(emuRoot, "DuckStation", "duckstation-qt-x64-ReleaseLTCG.exe", new[] { "PlayStation", "PS1", "PSX" });
        RegisterBundled(emuRoot, "Flycast", "flycast.exe", new[] { "Dreamcast" });
        RegisterBundled(emuRoot, "Stella", "Stella.exe", new[] { "Atari 2600" });
        RegisterBundled(emuRoot, "PCSX2", "pcsx2-qt.exe", new[] { "PlayStation 2", "PS2" });
        string snes9x = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "Snes9x", "snes9x-x64.exe");
        if (!File.Exists(snes9x))
            snes9x = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "Snes9x", "snes9x.exe");
        if (File.Exists(snes9x))
        {
            Standalone["SNES"] = snes9x;
            Standalone["snes"] = snes9x;
        }
        string blastem = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "BlastEm", "blastem.exe");
        if (File.Exists(blastem))
        {
            foreach (string sys in new[] { "Mega Drive", "Genesis", "Master System", "Game Gear", "32X" })
            {
                Standalone[sys] = blastem;
                Standalone[sys.ToLowerInvariant()] = blastem;
            }
        }
    }

    const string MesenFallbackUrl = "https://github.com/nesdev-org/MesenCE/releases/download/2.2.1/Mesen_2.2.1_Windows.zip";
    const string MesenLatestApi = "https://api.github.com/repos/nesdev-org/MesenCE/releases/latest";

    public static string GetLatestGitHubTag(string repo, out string downloadUrl, string assetSuffix)
    {
        downloadUrl = null;
        try
        {
            var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + repo + "/releases/latest");
            req.UserAgent = "SWBLauncher/1.0";
            req.Accept = "application/vnd.github.v3+json";
            req.Timeout = 15000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                string tag = data != null && data.ContainsKey("tag_name") ? Convert.ToString(data["tag_name"]) : "";
                object assetsObj;
                if (data != null && !String.IsNullOrEmpty(assetSuffix) && data.TryGetValue("assets", out assetsObj) && assetsObj is System.Collections.IEnumerable)
                {
                    foreach (object entry in (System.Collections.IEnumerable)assetsObj)
                    {
                        var asset = entry as Dictionary<string, object>;
                        if (asset == null) continue;
                        string name = asset.ContainsKey("name") ? Convert.ToString(asset["name"]) : "";
                        string url = asset.ContainsKey("browser_download_url") ? Convert.ToString(asset["browser_download_url"]) : "";
                        if (name.EndsWith(assetSuffix, StringComparison.OrdinalIgnoreCase) &&
                            name.IndexOf("Windows_7", StringComparison.OrdinalIgnoreCase) < 0 &&
                            !String.IsNullOrEmpty(url))
                        {
                            downloadUrl = url;
                            break;
                        }
                    }
                }
                return tag;
            }
        }
        catch { return ""; }
    }

    static string GetLatestMesenDownloadUrl()
    {
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(MesenLatestApi);
            req.UserAgent = "SWBLauncher/1.0";
            req.Accept = "application/vnd.github.v3+json";
            req.Timeout = 20000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                string json = reader.ReadToEnd();
                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                object assetsObj;
                if (data != null && data.TryGetValue("assets", out assetsObj) && assetsObj is System.Collections.IEnumerable)
                {
                    foreach (object entry in (System.Collections.IEnumerable)assetsObj)
                    {
                        var asset = entry as Dictionary<string, object>;
                        if (asset == null) continue;
                        string name = asset.ContainsKey("name") ? Convert.ToString(asset["name"]) : "";
                        string url = asset.ContainsKey("browser_download_url") ? Convert.ToString(asset["browser_download_url"]) : "";
                        if (name.StartsWith("Mesen_", StringComparison.OrdinalIgnoreCase) &&
                            name.EndsWith("_Windows.zip", StringComparison.OrdinalIgnoreCase) &&
                            name.IndexOf("Windows_7", StringComparison.OrdinalIgnoreCase) < 0 &&
                            !String.IsNullOrEmpty(url))
                        {
                            return url;
                        }
                    }
                }
            }
        }
        catch { }
        return MesenFallbackUrl;
    }

    static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            string dest = Path.Combine(targetDir, Path.GetFileName(file));
            File.Copy(file, dest, true);
        }
        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            string dest = Path.Combine(targetDir, Path.GetFileName(dir));
            CopyDirectory(dir, dest);
        }
    }

    public static void ExtractZip(string zipPath, string extractDir)
    {
        Directory.CreateDirectory(extractDir);
        string psCommand =
            "$zip='" + zipPath.Replace("'", "''") + "'; " +
            "$dst='" + extractDir.Replace("'", "''") + "'; " +
            "if (Get-Command Expand-Archive -ErrorAction SilentlyContinue) { " +
            "  Expand-Archive -LiteralPath $zip -DestinationPath $dst -Force " +
            "} else { " +
            "  Add-Type -AssemblyName System.IO.Compression.FileSystem; " +
            "  [System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $dst) " +
            "}";

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + psCommand + "\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using (var p = Process.Start(psi))
        {
            string err = p.StandardError.ReadToEnd();
            p.WaitForExit(120000);
            if (p.ExitCode != 0)
                throw new IOException("Could not extract archive: " + (String.IsNullOrWhiteSpace(err) ? ("exit code " + p.ExitCode) : err.Trim()));
        }
    }

    public static bool TryExtractAnyArchive(string archivePath, string extractDir)
    {
        string ext = Path.GetExtension(archivePath).TrimStart('.').ToLowerInvariant();
        if (ext == "zip")
        {
            ExtractZip(archivePath, extractDir);
            return true;
        }
        string[] sevenZPaths = new[]
        {
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "7z", "7za.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "7-Zip", "7z.exe")
        };
        string sevenZ = sevenZPaths.FirstOrDefault(p => !String.IsNullOrEmpty(p) && File.Exists(p));
        if (sevenZ == null)
        {
            try
            {
                string local7z = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "7z", "7za.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(local7z));
                var req = (HttpWebRequest)WebRequest.Create("https://www.7-zip.org/a/7zr.exe");
                req.UserAgent = "SWBLauncher/1.0";
                req.Timeout = 20000;
                using (var resp = req.GetResponse())
                using (var s = resp.GetResponseStream())
                using (var fs = new FileStream(local7z, FileMode.Create, FileAccess.Write))
                    s.CopyTo(fs);
                if (File.Exists(local7z)) sevenZ = local7z;
            }
            catch { }
        }
        if (sevenZ == null) return false;
        Directory.CreateDirectory(extractDir);
        var psi = new ProcessStartInfo
        {
            FileName = sevenZ,
            Arguments = "x -y -o\"" + extractDir + "\" \"" + archivePath + "\"",
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using (var p = Process.Start(psi))
        {
            p.WaitForExit(180000);
            return p.ExitCode == 0;
        }
    }

    public static void DownloadAndInstallMesen(Action<int, string> progress, Func<bool> isCancelled)
    {
        if (progress != null) progress(0, "Checking latest Mesen release...");
        string url = GetLatestMesenDownloadUrl();

        string tempZip = Path.Combine(Path.GetTempPath(), "swb_mesen_" + Guid.NewGuid().ToString("N") + ".zip");
        string tempExtract = Path.Combine(Path.GetTempPath(), "swb_mesen_ext_" + Guid.NewGuid().ToString("N"));
        try
        {
            if (progress != null) progress(5, "Downloading Mesen...");
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "SWBLauncher/1.0";
            req.AllowAutoRedirect = true;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var input = resp.GetResponseStream())
            using (var output = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                long total = resp.ContentLength;
                byte[] buffer = new byte[65536];
                long downloaded = 0;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (isCancelled != null && isCancelled())
                        throw new OperationCanceledException("Download canceled.");
                    output.Write(buffer, 0, read);
                    downloaded += read;
                    if (progress != null)
                    {
                        if (total > 0)
                        {
                            int pct = 5 + (int)((downloaded * 80L) / total);
                            if (pct > 85) pct = 85;
                            progress(pct, String.Format("Downloading Mesen... {0:0.0} / {1:0.0} MB", downloaded / 1048576.0, total / 1048576.0));
                        }
                        else
                        {
                            progress(40, String.Format("Downloading Mesen... {0:0.0} MB", downloaded / 1048576.0));
                        }
                    }
                }
            }

            if (isCancelled != null && isCancelled())
                throw new OperationCanceledException("Download canceled.");

            if (progress != null) progress(88, "Extracting Mesen...");
            ExtractZip(tempZip, tempExtract);

            string[] exes = Directory.GetFiles(tempExtract, "Mesen.exe", SearchOption.AllDirectories);
            if (exes.Length == 0)
                throw new IOException("Mesen.exe was not found in the downloaded archive.");

            string sourceRoot = Path.GetDirectoryName(exes[0]);
            if (progress != null) progress(95, "Installing Mesen...");
            CopyDirectory(sourceRoot, MesenDir);

            if (!File.Exists(MesenExePath))
                throw new IOException("Mesen.exe could not be installed to " + MesenDir);

            Standalone["NES"] = MesenExePath;
            Standalone["nes"] = MesenExePath;
            string dummyUrl;
            string tag = GetLatestGitHubTag("nesdev-org/MesenCE", out dummyUrl, "_Windows.zip");
            if (!String.IsNullOrEmpty(tag)) MesenVersion = tag;
            MesenInitDone = true;
            Save();
            if (progress != null) progress(100, "Mesen ready.");
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true); } catch { }
        }
    }

    public static bool IsPc(string platform)
    {
        return String.Equals(platform, "PC", StringComparison.OrdinalIgnoreCase);
    }

    static void RegisterBundled(string emuRoot, string folder, string exeName, string[] platforms)
    {
        string dir = Path.Combine(emuRoot, folder);
        if (!Directory.Exists(dir)) return;
        string exe = Path.Combine(dir, exeName);
        if (!File.Exists(exe))
        {
            string[] found = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
            if (found.Length > 0) exe = found[0];
        }
        if (!File.Exists(exe)) return;
        foreach (string sys in platforms)
        {
            Standalone[sys] = exe;
            Standalone[sys.ToLowerInvariant()] = exe;
        }
    }

    public static void DownloadGitHubEmulatorPack(Action<int, string> progress, Func<bool> isCancelled)
    {
        var specs = new[]
        {
            new[] { "Mesen (NES/GB/GBA/PCE)", "nesdev-org/MesenCE", "_Windows.zip", "Mesen", "Mesen.exe", "NES|Game Boy|Game Boy Color|Game Boy Advance|PC Engine" },
            new[] { "RMG (Nintendo 64)", "Rosalie241/RMG", "Windows64", "RMG", "RMG.exe", "Nintendo 64" },
            new[] { "melonDS (Nintendo DS)", "melonDS-emu/melonDS", "windows-x86_64.zip", "melonDS", "melonDS.exe", "Nintendo DS" },
            new[] { "DuckStation (PlayStation)", "stenzek/duckstation", "windows-x64-release.zip", "DuckStation", "duckstation-qt-x64-ReleaseLTCG.exe", "PlayStation|PS1|PSX" },
            new[] { "Flycast (Dreamcast)", "flyinghead/flycast", "win64", "Flycast", "flycast.exe", "Dreamcast" },
            new[] { "Stella (Atari 2600)", "stella-emu/stella", "windows", "Stella", "Stella.exe", "Atari 2600" },
            new[] { "PCSX2 (PlayStation 2)", "PCSX2/pcsx2", "windows-x64-Qt.7z", "PCSX2", "pcsx2-qt.exe", "PlayStation 2|PS2" }
        };

        string emuRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators");
        for (int i = 0; i < specs.Length; i++)
        {
            if (isCancelled != null && isCancelled()) throw new OperationCanceledException("Setup canceled.");
            string label = specs[i][0];
            string repo = specs[i][1];
            string assetMatch = specs[i][2];
            string folderName = specs[i][3];
            string exeName = specs[i][4];
            string[] plats = specs[i][5].Split('|');

            string destDir = Path.Combine(emuRoot, folderName);
            string destExe = Path.Combine(destDir, exeName);
            int basePct = (i * 100) / specs.Length;
            if (File.Exists(destExe))
            {
                RegisterBundled(emuRoot, folderName, exeName, plats);
                continue;
            }

            if (progress != null) progress(basePct, "Checking " + label + "...");
            string dlUrl = null;
            try
            {
                string reqUrl = "https://api.github.com/repos/" + repo + "/releases/latest";
                var req = (HttpWebRequest)WebRequest.Create(reqUrl);
                req.UserAgent = "SWBLauncher/1.0";
                req.Accept = "application/vnd.github.v3+json";
                req.Timeout = 15000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                    object assetsObj;
                    if (data != null && data.TryGetValue("assets", out assetsObj) && assetsObj is System.Collections.IEnumerable)
                    {
                        foreach (object entry in (System.Collections.IEnumerable)assetsObj)
                        {
                            var asset = entry as Dictionary<string, object>;
                            if (asset == null) continue;
                            string name = asset.ContainsKey("name") ? Convert.ToString(asset["name"]) : "";
                            string u = asset.ContainsKey("browser_download_url") ? Convert.ToString(asset["browser_download_url"]) : "";
                            if ((name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)) &&
                                name.IndexOf(assetMatch, StringComparison.OrdinalIgnoreCase) >= 0 &&
                                name.IndexOf("Windows_7", StringComparison.OrdinalIgnoreCase) < 0 &&
                                !String.IsNullOrEmpty(u))
                            {
                                dlUrl = u;
                                break;
                            }
                        }
                    }
                }
            }
            catch { }

            if (String.IsNullOrEmpty(dlUrl))
            {
                if (folderName == "Mesen") dlUrl = MesenFallbackUrl;
                else continue;
            }

            string dlExt = dlUrl.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ? ".7z" : ".zip";
            string tempZip = Path.Combine(Path.GetTempPath(), "swb_emu_" + folderName + "_" + Guid.NewGuid().ToString("N") + dlExt);
            string tempExt = Path.Combine(Path.GetTempPath(), "swb_emu_ext_" + folderName + "_" + Guid.NewGuid().ToString("N"));
            try
            {
                if (progress != null) progress(basePct + 3, "Downloading " + label + "...");
                var req = (HttpWebRequest)WebRequest.Create(dlUrl);
                req.UserAgent = "SWBLauncher/1.0";
                req.AllowAutoRedirect = true;
                req.Timeout = 30000;
                req.ReadWriteTimeout = 60000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var input = resp.GetResponseStream())
                using (var output = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[65536];
                    int read;
                    while ((read = input.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (isCancelled != null && isCancelled()) throw new OperationCanceledException("Setup canceled.");
                        output.Write(buf, 0, read);
                    }
                }
                if (progress != null) progress(basePct + 10, "Installing " + label + "...");
                TryExtractAnyArchive(tempZip, tempExt);

                string[] exes = Directory.GetFiles(tempExt, exeName, SearchOption.AllDirectories);
                if (exes.Length == 0) exes = Directory.GetFiles(tempExt, "*.exe", SearchOption.AllDirectories);
                if (exes.Length > 0)
                {
                    CopyDirectory(Path.GetDirectoryName(exes[0]), destDir);
                    RegisterBundled(emuRoot, folderName, exeName, plats);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            finally
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                try { if (Directory.Exists(tempExt)) Directory.Delete(tempExt, true); } catch { }
            }
        }
        MesenInitDone = true;
        EmuPackInitDone = true;
        Save();
        if (progress != null) progress(100, "All emulators ready.");
    }

    static bool IsBlastEmPlatform(string platform)
    {
        if (String.IsNullOrEmpty(platform)) return false;
        string p = platform.ToLowerInvariant();
        return p == "mega drive" || p == "genesis" || p == "master system" || p == "game gear" || p == "32x"
            || p.Contains("mega drive") || p.Contains("genesis");
    }

    public static bool TryLaunch(string platform, string romPath, out Process launched, out string error)
    {
        launched = null;
        error = null;
        if (String.IsNullOrEmpty(romPath) || !File.Exists(romPath))
        {
            error = "ROM file not found:\n" + romPath;
            return false;
        }

        // Standalone override (e.g. bundled Mesen for NES)
        string standalone = null;
        if (!Standalone.TryGetValue(platform, out standalone) || String.IsNullOrEmpty(standalone) || !File.Exists(standalone))
        {
            // Also try bundled paths even if not in config yet
            bool isNesRom = String.Equals(platform, "NES", StringComparison.OrdinalIgnoreCase) ||
                            String.Equals(Path.GetExtension(romPath), ".nes", StringComparison.OrdinalIgnoreCase) ||
                            String.Equals(Path.GetExtension(romPath), ".fds", StringComparison.OrdinalIgnoreCase);
            if (isNesRom)
            {
                string mesen = MesenExePath;
                if (!File.Exists(mesen))
                {
                    try
                    {
                        DownloadAndInstallMesen(null, null);
                    }
                    catch { }
                }
                if (File.Exists(mesen))
                {
                    standalone = mesen;
                    Standalone["NES"] = mesen;
                    Standalone["nes"] = mesen;
                }
            }
            else if (String.Equals(platform, "SNES", StringComparison.OrdinalIgnoreCase))
            {
                string snes9x = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "Snes9x", "snes9x-x64.exe");
                if (!File.Exists(snes9x))
                    snes9x = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "Snes9x", "snes9x.exe");
                if (File.Exists(snes9x)) standalone = snes9x;
            }
            else if (IsBlastEmPlatform(platform))
            {
                string blastem = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "BlastEm", "blastem.exe");
                if (File.Exists(blastem)) standalone = blastem;
            }
        }
        if (!String.IsNullOrEmpty(standalone) && File.Exists(standalone))
        {
            try
            {
                string exeBase = Path.GetFileName(standalone).ToLowerInvariant();
                string args = "\"" + romPath + "\"";
                if (exeBase.Contains("mesen")) args = "--fullscreen " + args;
                else if (exeBase == "rmg.exe") args = "-f " + args;
                else if (exeBase.Contains("snes9x")) args = "-fullscreen " + args;
                else if (exeBase.Contains("duckstation")) args = "-fullscreen " + args;
                launched = Process.Start(new ProcessStartInfo
                {
                    FileName = standalone,
                    Arguments = args,
                    WorkingDirectory = Path.GetDirectoryName(standalone),
                    UseShellExecute = true
                });
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        // RetroArch + core
        if (String.IsNullOrEmpty(RetroArchPath) || !File.Exists(RetroArchPath))
        {
            error = "No emulator configured for " + platform + ".\n\nInstall RetroArch (https://www.retroarch.com) or set paths under Emulators.";
            return false;
        }

        string coreFile;
        if (!CoreNames.TryGetValue(platform, out coreFile))
        {
            // fuzzy
            string key = platform.ToLowerInvariant();
            coreFile = null;
            foreach (var kv in CoreNames)
                if (key.Contains(kv.Key) || kv.Key.Contains(key)) { coreFile = kv.Value; break; }
        }
        if (coreFile == null)
        {
            error = "No RetroArch core mapped for " + platform + ".\nSet a standalone emulator under Emulators.";
            return false;
        }

        string corePath = String.IsNullOrEmpty(CoresPath)
            ? Path.Combine(Path.GetDirectoryName(RetroArchPath), "cores", coreFile)
            : Path.Combine(CoresPath, coreFile);

        if (!File.Exists(corePath))
        {
            error = "RetroArch core not found:\n" + corePath +
                    "\n\nIn RetroArch: Online Updater → Core Downloader, install the core for " + platform + ".";
            return false;
        }

        try
        {
            launched = Process.Start(new ProcessStartInfo
            {
                FileName = RetroArchPath,
                Arguments = "-f -L \"" + corePath + "\" \"" + romPath + "\"",
                WorkingDirectory = Path.GetDirectoryName(RetroArchPath),
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }
}

class FeedItem
{
    public string Source = "";
    public string Title = "";
    public string Summary = "";
    public string Date = "";
    public string Url = "";
    public string ImageUrl = "";
}

class FeedsPanel : Panel
{
    static readonly Dictionary<string, Image> FeedImgCache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);

    static string FeedCachePath(string url)
    {
        using (MD5 md5 = MD5.Create())
        {
            string h = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(url))).Replace("-", "");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher", "feed_cache", h + ".img");
        }
    }

    public static void LoadImageAsync(string url, PictureBox target)
    {
        if (String.IsNullOrEmpty(url) || target == null) return;
        Image cached;
        lock (FeedImgCache)
        {
            if (FeedImgCache.TryGetValue(url, out cached))
            {
                if (cached != null && !target.IsDisposed) target.Image = cached;
                return;
            }
        }
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                string disk = FeedCachePath(url);
                byte[] bytes = null;
                if (File.Exists(disk))
                {
                    bytes = File.ReadAllBytes(disk);
                }
                else
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
                    req.Timeout = 12000;
                    req.AllowAutoRedirect = true;
                    using (var resp = req.GetResponse())
                    using (var s = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        bytes = ms.ToArray();
                    }
                    if (bytes != null && bytes.Length >= 100)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(disk));
                        File.WriteAllBytes(disk, bytes);
                    }
                }
                if (bytes == null || bytes.Length < 100) return;
                using (var imgStream = new MemoryStream(bytes))
                {
                    Image loaded = Image.FromStream(imgStream);
                    Image copy = new Bitmap(loaded);
                    lock (FeedImgCache) { FeedImgCache[url] = copy; }
                    if (!target.IsDisposed && target.IsHandleCreated)
                        target.BeginInvoke((Action)delegate { if (!target.IsDisposed) target.Image = copy; });
                }
            }
            catch { }
        });
    }

    readonly Panel header = new Panel();
    readonly Panel listHost = new Panel();
    readonly Button refreshBtn = new Button();
    readonly Label statusLbl = new Label();
    bool loadedOnce = false;
    bool loading = false;
    public Func<List<Game>> GetPcGames;
    public Action OnCheckEmulatorUpdates;

    public FeedsPanel()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(11, 14, 12);
        DoubleBuffered = true;

        header.Dock = DockStyle.Top;
        header.Height = 52;
        header.BackColor = Color.FromArgb(14, 19, 16);

        var title = new Label
        {
            Text = "FEEDS & UPDATES",
            Left = 24, Top = 14, Width = 190, Height = 24,
            Font = new Font("Consolas", 13f, FontStyle.Bold),
            ForeColor = Color.FromArgb(57, 255, 20)
        };

        refreshBtn.Text = "↻  Game News";
        refreshBtn.Width = 130;
        refreshBtn.Height = 32;
        refreshBtn.Left = 220;
        refreshBtn.Top = 10;
        refreshBtn.FlatStyle = FlatStyle.Flat;
        refreshBtn.FlatAppearance.BorderColor = Color.FromArgb(57, 255, 20);
        refreshBtn.BackColor = Color.FromArgb(22, 32, 24);
        refreshBtn.ForeColor = Color.White;
        refreshBtn.Font = new Font("Consolas", 9.5f, FontStyle.Bold);
        refreshBtn.Cursor = Cursors.Hand;
        refreshBtn.Click += delegate { LoadFeeds(true); };

        var pcUpdBtn = new Button
        {
            Text = "⚡ Check PC Updates",
            Width = 164, Height = 32, Left = 360, Top = 10,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(22, 32, 24),
            ForeColor = Color.FromArgb(255, 184, 0),
            Font = new Font("Consolas", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        pcUpdBtn.FlatAppearance.BorderColor = Color.FromArgb(255, 184, 0);
        pcUpdBtn.Click += delegate { CheckPcUpdates(); };

        var emuUpdBtn = new Button
        {
            Text = "⚙ Emulator Updates",
            Width = 164, Height = 32, Left = 534, Top = 10,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(22, 32, 24),
            ForeColor = Color.FromArgb(130, 220, 255),
            Font = new Font("Consolas", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        emuUpdBtn.FlatAppearance.BorderColor = Color.FromArgb(90, 170, 220);
        emuUpdBtn.Click += delegate { if (OnCheckEmulatorUpdates != null) OnCheckEmulatorUpdates(); };

        statusLbl.Left = 710;
        statusLbl.Top = 16;
        statusLbl.Width = 300;
        statusLbl.Height = 20;
        statusLbl.Font = new Font("Consolas", 9f);
        statusLbl.ForeColor = Color.FromArgb(134, 179, 146);

        header.Controls.AddRange(new Control[] { title, refreshBtn, pcUpdBtn, emuUpdBtn, statusLbl });

        listHost.Dock = DockStyle.Fill;
        listHost.AutoScroll = true;
        listHost.BackColor = Color.FromArgb(11, 14, 12);
        listHost.Padding = new Padding(24, 12, 24, 16);

        Controls.Add(listHost);
        Controls.Add(header);
    }

    static string HttpGet(string url)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "SWBLauncher/1.0";
        req.Timeout = 15000;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (var resp = req.GetResponse())
        using (var s = resp.GetResponseStream())
        using (var r = new StreamReader(s, Encoding.UTF8))
            return r.ReadToEnd();
    }

    static string CleanXmlText(string raw)
    {
        if (String.IsNullOrEmpty(raw)) return "";
        string t = Regex.Replace(raw, @"^<!\[CDATA\[|\]\]>$", "", RegexOptions.Singleline);
        t = Regex.Replace(t, "<[^>]+>", " ");
        t = WebUtility.HtmlDecode(t);
        t = Regex.Replace(t, @"\s+", " ").Trim();
        if (t.Length > 220) t = t.Substring(0, 220).TrimEnd() + "...";
        return t;
    }

    static List<FeedItem> FetchRss(string url, string sourceName, int maxItems)
    {
        var list = new List<FeedItem>();
        try
        {
            string xml = HttpGet(url);
            foreach (Match m in Regex.Matches(xml, @"<item>(.*?)</item>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                if (list.Count >= maxItems) break;
                string block = m.Groups[1].Value;
                string title = CleanXmlText(Regex.Match(block, @"<title>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Groups[1].Value);
                string link = CleanXmlText(Regex.Match(block, @"<link>(.*?)</link>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Groups[1].Value);
                string desc = CleanXmlText(Regex.Match(block, @"<description>(.*?)</description>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Groups[1].Value);
                string pub = CleanXmlText(Regex.Match(block, @"<pubDate>(.*?)</pubDate>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Groups[1].Value);
                string imgUrl = "";
                Match im = Regex.Match(block, @"(?:url|src)\s*=\s*[""'](https?://[^""']+\.(?:jpg|jpeg|png|webp)(?:\?[^""']*)?)[""']", RegexOptions.IgnoreCase);
                if (im.Success) imgUrl = WebUtility.HtmlDecode(im.Groups[1].Value);
                if (!String.IsNullOrEmpty(title) && !String.IsNullOrEmpty(link))
                    list.Add(new FeedItem { Source = sourceName, Title = title, Summary = desc, Date = pub, Url = link, ImageUrl = imgUrl });
            }
        }
        catch { }
        return list;
    }

    static List<FeedItem> FetchSteamFeatured()
    {
        var list = new List<FeedItem>();
        try
        {
            string json = HttpGet("https://store.steampowered.com/api/featured/");
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            if (data == null) return list;
            foreach (string section in new[] { "featured_win", "large_capsules" })
            {
                object arrObj;
                if (!data.TryGetValue(section, out arrObj) || !(arrObj is System.Collections.IEnumerable)) continue;
                foreach (object entry in (System.Collections.IEnumerable)arrObj)
                {
                    if (list.Count >= 10) break;
                    var item = entry as Dictionary<string, object>;
                    if (item == null) continue;
                    string id = item.ContainsKey("id") ? Convert.ToString(item["id"]) : "";
                    string name = item.ContainsKey("name") ? Convert.ToString(item["name"]) : "";
                    if (String.IsNullOrEmpty(id) || String.IsNullOrEmpty(name)) continue;
                    if (list.Any(x => x.Title == name)) continue;
                    int disc = item.ContainsKey("discount_percent") ? Convert.ToInt32(item["discount_percent"]) : 0;
                    long finalPrice = item.ContainsKey("final_price") ? Convert.ToInt64(item["final_price"]) : 0;
                    string priceText = finalPrice == 0 ? "Free / Coming Soon" : String.Format("${0:0.00}", finalPrice / 100.0);
                    if (disc > 0) priceText += " (-" + disc + "%)";
                    string img = item.ContainsKey("header_image") ? Convert.ToString(item["header_image"]) : "";
                    if (String.IsNullOrEmpty(img))
                        img = "https://cdn.cloudflare.steamstatic.com/steam/apps/" + id + "/header.jpg";
                    list.Add(new FeedItem
                    {
                        Source = "STEAM FEATURED",
                        Title = name,
                        Summary = "Featured on Steam Store  •  " + priceText,
                        Date = "Featured",
                        Url = "https://store.steampowered.com/app/" + id + "/",
                        ImageUrl = img
                    });
                }
            }
        }
        catch { }
        return list;
    }

    static FeedItem FetchSteamPatchForGame(Game g)
    {
        try
        {
            string cleanTitle = BoxArt.Title(g.Name);
            string searchJson = HttpGet("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(cleanTitle));
            var ser = new JavaScriptSerializer();
            var data = ser.Deserialize<Dictionary<string, object>>(searchJson);
            object itemsObj;
            if (data == null || !data.TryGetValue("items", out itemsObj) || !(itemsObj is System.Collections.IEnumerable)) return null;

            string appId = null;
            string cleanWanted = Regex.Replace(cleanTitle.ToLowerInvariant(), "[^a-z0-9]", "");
            foreach (object entry in (System.Collections.IEnumerable)itemsObj)
            {
                var item = entry as Dictionary<string, object>;
                if (item == null) continue;
                string itemName = Convert.ToString(item.ContainsKey("name") ? item["name"] : "");
                string cleanItem = Regex.Replace(itemName.ToLowerInvariant(), "[^a-z0-9]", "");
                if (cleanItem == cleanWanted) { appId = Convert.ToString(item["id"]); break; }
            }
            if (String.IsNullOrEmpty(appId)) return null;

            string newsJson = HttpGet("https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid=" + appId + "&count=3&maxlength=260");
            var newsRoot = ser.Deserialize<Dictionary<string, object>>(newsJson);
            var appNews = newsRoot != null && newsRoot.ContainsKey("appnews") ? newsRoot["appnews"] as Dictionary<string, object> : null;
            var newsItems = appNews != null && appNews.ContainsKey("newsitems") ? appNews["newsitems"] as System.Collections.IEnumerable : null;
            if (newsItems == null) return null;

            foreach (object nObj in newsItems)
            {
                var n = nObj as Dictionary<string, object>;
                if (n == null) continue;
                string nTitle = n.ContainsKey("title") ? Convert.ToString(n["title"]) : "";
                string nUrl = n.ContainsKey("url") ? Convert.ToString(n["url"]) : "";
                string nDesc = n.ContainsKey("contents") ? CleanXmlText(Convert.ToString(n["contents"])) : "";
                long unix = n.ContainsKey("date") ? Convert.ToInt64(n["date"]) : 0;
                DateTime dt = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unix).ToLocalTime();
                return new FeedItem
                {
                    Source = "PC UPDATE  •  " + g.Name.ToUpperInvariant(),
                    Title = nTitle,
                    Summary = String.IsNullOrEmpty(nDesc) ? "View patch notes on Steam." : nDesc,
                    Date = dt.ToString("yyyy-MM-dd"),
                    Url = String.IsNullOrEmpty(nUrl) ? ("https://store.steampowered.com/news/app/" + appId) : nUrl,
                    ImageUrl = "https://cdn.cloudflare.steamstatic.com/steam/apps/" + appId + "/header.jpg"
                };
            }
        }
        catch { }
        return null;
    }

    public void CheckPcUpdates()
    {
        if (loading) return;
        var pcGames = GetPcGames != null ? GetPcGames() : new List<Game>();
        if (pcGames.Count == 0)
        {
            statusLbl.Text = "No PC games in library to check.";
            return;
        }
        loading = true;
        refreshBtn.Enabled = false;
        statusLbl.Text = "Checking Steam updates for up to 20 PC games...";

        var worker = new BackgroundWorker { WorkerReportsProgress = true };
        worker.DoWork += delegate
        {
            var results = new List<FeedItem>();
            int limit = Math.Min(20, pcGames.Count);
            for (int i = 0; i < limit; i++)
            {
                worker.ReportProgress(i + 1, pcGames[i].Name);
                FeedItem fi = FetchSteamPatchForGame(pcGames[i]);
                if (fi != null) results.Add(fi);
            }
            worker.ReportProgress(0, results);
        };
        worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
        {
            if (e.ProgressPercentage > 0)
                statusLbl.Text = "Checking PC (" + e.ProgressPercentage + "): " + Convert.ToString(e.UserState);
            else if (e.UserState is List<FeedItem>)
                RenderItems((List<FeedItem>)e.UserState, "Found patch notes for {0} PC games.");
        };
        worker.RunWorkerCompleted += delegate
        {
            loading = false;
            refreshBtn.Enabled = true;
        };
        worker.RunWorkerAsync();
    }

    void RenderItems(List<FeedItem> items, string statusFmt)
    {
        statusLbl.Text = items.Count == 0
            ? "No items found (check internet connection)."
            : String.Format(statusFmt, items.Count);

        listHost.SuspendLayout();
        while (listHost.Controls.Count > 0)
        {
            Control c = listHost.Controls[0];
            listHost.Controls.RemoveAt(0);
            c.Dispose();
        }

        for (int i = items.Count - 1; i >= 0; i--)
        {
            FeedItem item = items[i];
            var card = new Panel
            {
                Dock = DockStyle.Top,
                Height = 132,
                BackColor = Color.FromArgb(18, 24, 20),
                Padding = new Padding(12),
                Cursor = Cursors.Hand
            };
            var spacer = new Panel { Dock = DockStyle.Top, Height = 14, BackColor = Color.FromArgb(11, 14, 12) };

            card.Paint += delegate(object ps, PaintEventArgs pe)
            {
                using (var pen = new Pen(Color.FromArgb(38, 66, 44), 1))
                    pe.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
                using (var bar = new SolidBrush(item.Source.Contains("STEAM") || item.Source.Contains("PC UPDATE") ? Color.FromArgb(57, 255, 20) : Color.FromArgb(255, 184, 0)))
                    pe.Graphics.FillRectangle(bar, 0, 0, 4, card.Height);
            };

            bool hasImg = !String.IsNullOrEmpty(item.ImageUrl);
            int textLeft = hasImg ? 242 : 18;
            PictureBox pic = null;
            if (hasImg)
            {
                pic = new PictureBox
                {
                    Left = 14, Top = 10, Width = 212, Height = 112,
                    BackColor = Color.FromArgb(11, 14, 12),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    Cursor = Cursors.Hand
                };
                LoadImageAsync(item.ImageUrl, pic);
            }

            var srcLbl = new Label
            {
                Left = textLeft, Top = 12, Width = 620, Height = 18,
                Font = new Font("Consolas", 8.5f, FontStyle.Bold),
                ForeColor = item.Source.Contains("STEAM") || item.Source.Contains("PC UPDATE") ? Color.FromArgb(57, 255, 20) : Color.FromArgb(255, 184, 0),
                Text = item.Source + (String.IsNullOrEmpty(item.Date) ? "" : ("   •   " + item.Date)),
                Cursor = Cursors.Hand
            };
            var titleLbl = new Label
            {
                Left = textLeft, Top = 34, Width = Math.Max(300, listHost.ClientSize.Width - textLeft - 48), Height = 28,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Text = item.Title,
                Cursor = Cursors.Hand
            };
            var sumLbl = new Label
            {
                Left = textLeft, Top = 66, Width = Math.Max(300, listHost.ClientSize.Width - textLeft - 48), Height = 54,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9.8f),
                ForeColor = Color.FromArgb(175, 205, 185),
                Text = item.Summary,
                Cursor = Cursors.Hand
            };

            EventHandler openUrl = delegate
            {
                try { Process.Start(new ProcessStartInfo { FileName = item.Url, UseShellExecute = true }); }
                catch { }
            };
            card.Click += openUrl;
            srcLbl.Click += openUrl;
            titleLbl.Click += openUrl;
            sumLbl.Click += openUrl;
            if (pic != null)
            {
                pic.Click += openUrl;
                card.Controls.Add(pic);
            }

            card.Controls.AddRange(new Control[] { srcLbl, titleLbl, sumLbl });
            listHost.Controls.Add(spacer);
            listHost.Controls.Add(card);
        }
        listHost.ResumeLayout(true);
    }

    static List<FeedItem> CachedHomeFeeds = null;
    static bool homeFeedLoading = false;

    public static void GetHomeFeedsAsync(Action<List<FeedItem>> onReady)
    {
        if (CachedHomeFeeds != null)
        {
            if (onReady != null) onReady(CachedHomeFeeds);
            return;
        }
        if (homeFeedLoading) return;
        homeFeedLoading = true;
        var w = new BackgroundWorker();
        w.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            var all = new List<FeedItem>();
            all.AddRange(FetchSteamFeatured().Take(6));
            all.AddRange(FetchRss("https://www.nintendolife.com/feeds/latest", "NINTENDO LIFE", 4));
            all.AddRange(FetchRss("https://www.gematsu.com/feed", "GEMATSU", 4));
            e.Result = all;
        };
        w.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            homeFeedLoading = false;
            CachedHomeFeeds = e.Error == null ? (List<FeedItem>)e.Result : new List<FeedItem>();
            if (onReady != null) onReady(CachedHomeFeeds);
        };
        w.RunWorkerAsync();
    }

    public void EnsureLoaded()
    {
        if (!loadedOnce && !loading) LoadFeeds(false);
    }

    public void LoadFeeds(bool force)
    {
        if (loading) return;
        loading = true;
        refreshBtn.Enabled = false;
        statusLbl.Text = "Pulling latest game news & releases...";

        var worker = new BackgroundWorker();
        worker.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            var all = new List<FeedItem>();
            all.AddRange(FetchSteamFeatured());
            all.AddRange(FetchRss("https://www.nintendolife.com/feeds/latest", "NINTENDO LIFE", 8));
            all.AddRange(FetchRss("https://www.gematsu.com/feed", "GEMATSU", 8));
            e.Result = all;
        };
        worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            loading = false;
            refreshBtn.Enabled = true;
            loadedOnce = true;

            var items = e.Error == null ? (List<FeedItem>)e.Result : new List<FeedItem>();
            RenderItems(items, "Loaded {0} feed items.");
        };
        worker.RunWorkerAsync();
    }
}

static class XboxController
{
    [StructLayout(LayoutKind.Sequential)]
    public struct XInputGamepad
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XInputState
    {
        public uint dwPacketNumber;
        public XInputGamepad Gamepad;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    static extern int XInputGetState14(int dwUserIndex, ref XInputState pState);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
    static extern int XInputGetState910(int dwUserIndex, ref XInputState pState);

    static int useDll = 0; // 0 = auto, 1 = 1_4, 2 = 9_1_0, -1 = unavailable

    public static bool TryGetState(out XInputState state)
    {
        state = new XInputState();
        if (useDll == -1) return false;
        if (useDll == 0 || useDll == 1)
        {
            try
            {
                int res = XInputGetState14(0, ref state);
                useDll = 1;
                return res == 0;
            }
            catch { if (useDll == 1) { useDll = -1; return false; } }
        }
        try
        {
            int res = XInputGetState910(0, ref state);
            useDll = 2;
            return res == 0;
        }
        catch
        {
            useDll = -1;
            return false;
        }
    }

    public const ushort DPAD_UP = 0x0001;
    public const ushort DPAD_DOWN = 0x0002;
    public const ushort DPAD_LEFT = 0x0004;
    public const ushort DPAD_RIGHT = 0x0008;
    public const ushort START = 0x0010;
    public const ushort BACK = 0x0020;
    public const ushort LB = 0x0100;
    public const ushort RB = 0x0200;
    public const ushort BTN_A = 0x1000;
    public const ushort BTN_B = 0x2000;
    public const ushort BTN_X = 0x4000;
    public const ushort BTN_Y = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    struct XInputVibration
    {
        public ushort wLeftMotorSpeed;
        public ushort wRightMotorSpeed;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
    static extern int XInputSetState14(int dwUserIndex, ref XInputVibration pVibration);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputSetState")]
    static extern int XInputSetState910(int dwUserIndex, ref XInputVibration pVibration);

    public static void RumblePulse(int leftSpeed, int rightSpeed, int durationMs)
    {
        if (useDll == -1) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                var vib = new XInputVibration { wLeftMotorSpeed = (ushort)leftSpeed, wRightMotorSpeed = (ushort)rightSpeed };
                var zero = new XInputVibration { wLeftMotorSpeed = 0, wRightMotorSpeed = 0 };
                if (useDll == 1) XInputSetState14(0, ref vib);
                else XInputSetState910(0, ref vib);
                Thread.Sleep(durationMs);
                if (useDll == 1) XInputSetState14(0, ref zero);
                else XInputSetState910(0, ref zero);
            }
            catch { }
        });
    }
}

static class ArcadeAudio
{
    public static bool Muted = false;

    public static void PlayTone(int freqHz, int durationMs)
    {
        if (Muted) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                int sampleRate = 22050;
                int samples = (sampleRate * durationMs) / 1000;
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + samples * 2);
                    bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                    bw.Write(Encoding.ASCII.GetBytes("fmt "));
                    bw.Write(16);
                    bw.Write((short)1);
                    bw.Write((short)1);
                    bw.Write(sampleRate);
                    bw.Write(sampleRate * 2);
                    bw.Write((short)2);
                    bw.Write((short)16);
                    bw.Write(Encoding.ASCII.GetBytes("data"));
                    bw.Write(samples * 2);
                    for (int i = 0; i < samples; i++)
                    {
                        double t = i / (double)sampleRate;
                        double env = 1.0 - (i / (double)samples);
                        short val = (short)(Math.Sin(2 * Math.PI * freqHz * t) * 4200 * env);
                        bw.Write(val);
                    }
                    bw.Flush();
                    ms.Position = 0;
                    using (var sp = new System.Media.SoundPlayer(ms))
                        sp.PlaySync();
                }
            }
            catch { }
        });
    }

    public static void PlayStartChime()
    {
        PlayTone(880, 90);
    }
}

class MainForm : Form
{
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern IntPtr LoadCursorFromFile(string lpFileName);

    static readonly Color Back = Color.FromArgb(11, 14, 12), Side = Color.FromArgb(8, 10, 9), Raised = Color.FromArgb(22, 30, 24), Fore = Color.FromArgb(217, 239, 224), Accent = Color.FromArgb(57, 255, 20);
    readonly string store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SWBLauncher");
    string root = "", scannedAt = "", lastDownloadDir = "";
    List<FileEntry> files = new List<FileEntry>();
    List<Game> installedPcGames = new List<Game>();
    List<Game> games = new List<Game>();
    readonly List<string> views = new List<string>();
    string view = "All games";
    bool filling;
    bool systemsHome = false;
    bool netflixHome = true; // open on arcade home rows first
    bool feedsView = false;

    readonly NetflixHomePanel homePanel = new NetflixHomePanel();
    readonly FeedsPanel feedsPanel = new FeedsPanel();
    readonly TileGrid grid = new TileGrid();
    readonly ListBox side = new ListBox();
    readonly ToolTip sideTip = new ToolTip();
    readonly Dictionary<string, string> platformFamilyOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> hiddenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> favoriteKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, HashSet<string>> collections = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
    bool isFullscreen = false;
    int hoveredSideIndex = -1;
    int dragSideIdx = -1;
    int dropSideIdx = -1;
    Point dragSideStart;
    bool isDraggingSide;
    readonly TextBox search = new TextBox();
    readonly ComboBox sort = new ComboBox();
    readonly Button hamburgerBtn;
    readonly ContextMenuStrip navMenu = new ContextMenuStrip();
    readonly ToolStripMenuItem miHome = new ToolStripMenuItem("Home");
    readonly ToolStripMenuItem miAll = new ToolStripMenuItem("Browse All");
    readonly ToolStripMenuItem miSystems = new ToolStripMenuItem("Systems");
    readonly ToolStripMenuItem miFeeds = new ToolStripMenuItem("Feeds & Updates");
    readonly ToolStripMenuItem miScan = new ToolStripMenuItem("Scan library");
    readonly ToolStripMenuItem miScanPc = new ToolStripMenuItem("Scan Installed PC Games");
    readonly ToolStripMenuItem miAddPcGame = new ToolStripMenuItem("Add Installed Game...");
    readonly ToolStripMenuItem miFolder = new ToolStripMenuItem("Change folder");
    readonly ToolStripMenuItem miArt = new ToolStripMenuItem("Get box art");
    readonly ToolStripMenuItem miEmu = new ToolStripMenuItem("Emulators & API Keys");
    readonly ToolStripMenuItem miRandom = new ToolStripMenuItem("🎲 Surprise Me (Random Game)");
    readonly ToolStripMenuItem miFullscreen = new ToolStripMenuItem("Toggle Fullscreen (F11)");
    readonly ToolStripMenuItem miSyncBackup = new ToolStripMenuItem("☁ Backup Saves & Profile to MEGA");
    readonly ToolStripMenuItem miSyncRestore = new ToolStripMenuItem("☁ Restore Saves & Profile from MEGA");
    readonly ToolStripMenuItem miUpdate = new ToolStripMenuItem("Update App (GitHub)");
    readonly Button updateReadyPill;
    readonly Label status = new Label();

    Button MakeButton(string text, int width)
    {
        var b = new Button { Text = text, Width = width, Height = 30, FlatStyle = FlatStyle.Flat, BackColor = Raised, ForeColor = Fore, Margin = new Padding(4, 6, 4, 4), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = Color.FromArgb(42, 74, 48);
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(34, 52, 38);
        return b;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11)
        {
            ToggleFullscreen();
            return true;
        }
        if (keyData == (Keys.Control | Keys.F))
        {
            search.Focus();
            search.SelectAll();
            return true;
        }
        if (keyData == Keys.Escape && !String.IsNullOrEmpty(search.Text))
        {
            search.Text = "";
            ShowNetflixHome();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    public MainForm()
    {
        Text = "SWB Launcher";
        try
        {
            string icoFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "swb.ico");
            if (File.Exists(icoFile)) Icon = new Icon(icoFile);
            else Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch { }
        try
        {
            string curFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "nuclear.cur");
            if (File.Exists(curFile))
            {
                IntPtr hCur = LoadCursorFromFile(curFile);
                if (hCur != IntPtr.Zero) Cursor = new Cursor(hCur);
            }
        }
        catch { }
        Size = new Size(1200, 760);
        MinimumSize = new Size(900, 500);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Back;
        ForeColor = Fore;

        Emulators.Load();

        var bar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Side, Padding = new Padding(10, 8, 12, 8) };
        hamburgerBtn = MakeButton("☰", 42);
        hamburgerBtn.Left = 10;
        hamburgerBtn.Top = 8;
        hamburgerBtn.Height = 32;
        hamburgerBtn.Font = new Font("Segoe UI", 12f, FontStyle.Bold);

        var brand = new Label
        {
            Text = "SWB ARCADE",
            AutoSize = true,
            ForeColor = Accent,
            Font = new Font("Consolas", 14.5f, FontStyle.Bold),
            Left = 62,
            Top = 12
        };

        var searchLbl = new Label
        {
            Text = "Search",
            AutoSize = true,
            ForeColor = Color.FromArgb(150, 185, 160),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Top = 15,
            Left = bar.Width - 385
        };
        search.Width = 220;
        search.Top = 11;
        search.Left = bar.Width - 335;
        search.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        search.BackColor = Raised;
        search.ForeColor = Fore;
        search.BorderStyle = BorderStyle.FixedSingle;

        sort.DropDownStyle = ComboBoxStyle.DropDownList;
        sort.Width = 98;
        sort.Top = 11;
        sort.Left = bar.Width - 108;
        sort.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        sort.BackColor = Raised;
        sort.ForeColor = Fore;
        sort.Items.AddRange(new object[] { "Name", "Size" });
        sort.SelectedIndex = 0;

        updateReadyPill = MakeButton("Up to Date", 118);
        updateReadyPill.BackColor = Raised;
        updateReadyPill.ForeColor = Color.FromArgb(110, 140, 118);
        updateReadyPill.Font = new Font("Consolas", 9f, FontStyle.Bold);
        updateReadyPill.Top = 9;
        updateReadyPill.Left = bar.Width - 512;
        updateReadyPill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        updateReadyPill.Visible = true;
        updateReadyPill.Click += delegate { CheckForAppUpdate(); };

        bar.Controls.AddRange(new Control[] { hamburgerBtn, brand, updateReadyPill, searchLbl, search, sort });

        navMenu.BackColor = Color.FromArgb(18, 24, 20);
        navMenu.ForeColor = Fore;
        navMenu.ShowImageMargin = false;
        navMenu.Font = new Font("Consolas", 10f, FontStyle.Bold);
        navMenu.Items.AddRange(new ToolStripItem[]
        {
            miHome, miAll, miSystems, miFeeds,
            new ToolStripSeparator(),
            miRandom, miScan, miScanPc, miAddPcGame, miFolder, miArt, miEmu, miSyncBackup, miSyncRestore, miFullscreen,
            new ToolStripSeparator(),
            miUpdate
        });
        hamburgerBtn.Click += delegate
        {
            navMenu.Show(hamburgerBtn, new Point(0, hamburgerBtn.Height + 2));
        };

        side.Dock = DockStyle.Left; side.Width = 228; side.BackColor = Side; side.ForeColor = Fore; side.BorderStyle = BorderStyle.None; side.IntegralHeight = false;
        side.DrawMode = DrawMode.OwnerDrawFixed;
        side.ItemHeight = 34;
        side.DrawItem += delegate(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= side.Items.Count) return;
            string itemText = Convert.ToString(side.Items[e.Index]);
            string viewKey = e.Index < views.Count ? views[e.Index] : "";
            bool isSep = viewKey == "__sep__";
            bool isDropTarget = isDraggingSide && e.Index == dropSideIdx && viewKey.StartsWith("family:", StringComparison.Ordinal);
            bool isHovered = !isSep && e.Index == hoveredSideIndex;
            bool selected = !isSep && (e.State & DrawItemState.Selected) != 0;

            Color bgCol = Side;
            if (isDropTarget) bgCol = Color.FromArgb(110, 229, 9, 20);
            else if (selected) bgCol = Color.FromArgb(38, 38, 38);
            else if (isHovered) bgCol = Color.FromArgb(28, 28, 28);

            using (var bg = new SolidBrush(bgCol))
                e.Graphics.FillRectangle(bg, e.Bounds);
            if (selected)
                using (var barBrush = new SolidBrush(Accent))
                    e.Graphics.FillRectangle(barBrush, e.Bounds.X, e.Bounds.Y + 4, 3, e.Bounds.Height - 8);
            if (isDropTarget)
                using (var pen = new Pen(Accent, 1))
                    e.Graphics.DrawRectangle(pen, e.Bounds.X + 1, e.Bounds.Y + 1, e.Bounds.Width - 3, e.Bounds.Height - 3);

            string iconName = viewKey.StartsWith("family:", StringComparison.Ordinal) ? viewKey.Substring(7) : (viewKey == "__home__" ? "Home" : "All games");
            if (!isSep)
            {
                Action sideRepaint = delegate { if (side.IsHandleCreated) side.BeginInvoke((Action)delegate { side.Invalidate(); }); };
                SystemIcons.DrawIcon(e.Graphics, new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 6, 22, 22), iconName, iconName, sideRepaint);
            }
            Color fg = isSep ? Color.FromArgb(115, 115, 115) : ((selected || isHovered || isDropTarget) ? Color.White : Color.FromArgb(217, 239, 224));
            using (var f = new Font("Consolas", isSep ? 9f : 11f, (selected || isSep || isDropTarget) ? FontStyle.Bold : FontStyle.Regular))
                TextRenderer.DrawText(e.Graphics, itemText.TrimStart(' ', '▸'), f, new Rectangle(e.Bounds.X + 38, e.Bounds.Y, e.Bounds.Width - 42, e.Bounds.Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        side.MouseDown += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int idx = side.IndexFromPoint(e.Location);
            int sepIdx = views.IndexOf("__sep__");
            if (sepIdx >= 0 && idx > sepIdx && idx < views.Count)
            {
                dragSideIdx = idx;
                dragSideStart = e.Location;
                isDraggingSide = false;
                dropSideIdx = -1;
            }
            else
            {
                dragSideIdx = -1;
            }
        };
        side.MouseMove += delegate(object s, MouseEventArgs e)
        {
            int idx = side.IndexFromPoint(e.Location);
            if (dragSideIdx >= 0 && (e.Button & MouseButtons.Left) != 0)
            {
                if (!isDraggingSide && (Math.Abs(e.X - dragSideStart.X) > 6 || Math.Abs(e.Y - dragSideStart.Y) > 6))
                    isDraggingSide = true;
                if (isDraggingSide)
                {
                    if (idx != dropSideIdx)
                    {
                        dropSideIdx = idx;
                        side.Invalidate();
                    }
                    bool validTarget = idx >= 0 && idx < views.Count && views[idx].StartsWith("family:", StringComparison.Ordinal);
                    side.Cursor = validTarget ? Cursors.Hand : Cursors.No;
                    return;
                }
            }

            if (idx != hoveredSideIndex)
            {
                hoveredSideIndex = idx;
                side.Invalidate();
                if (idx >= 0 && idx < views.Count && views[idx] != "__sep__")
                {
                    side.Cursor = Cursors.Hand;
                    string tip = Convert.ToString(side.Items[idx]).Trim();
                    int sepIdx = views.IndexOf("__sep__");
                    if (sepIdx >= 0 && idx > sepIdx)
                        tip += "  (drag onto a family heading above to move)";
                    sideTip.SetToolTip(side, tip);
                }
                else
                {
                    side.Cursor = Cursors.Default;
                    sideTip.SetToolTip(side, "");
                }
            }
        };
        side.MouseLeave += delegate
        {
            if (!isDraggingSide && hoveredSideIndex != -1)
            {
                hoveredSideIndex = -1;
                side.Cursor = Cursors.Default;
                sideTip.SetToolTip(side, "");
                side.Invalidate();
            }
        };
        side.MouseUp += delegate(object s, MouseEventArgs e)
        {
            int clickedIdx = dragSideIdx;
            bool wasDrag = isDraggingSide;
            if (wasDrag && clickedIdx >= 0 && clickedIdx < views.Count &&
                dropSideIdx >= 0 && dropSideIdx < views.Count &&
                views[dropSideIdx].StartsWith("family:", StringComparison.Ordinal))
            {
                string plat = views[clickedIdx];
                string targetFamily = views[dropSideIdx].Substring(7);
                dragSideIdx = -1;
                dropSideIdx = -1;
                isDraggingSide = false;
                AssignPlatformFamily(plat, targetFamily);
            }
            else if (!wasDrag && clickedIdx >= 0 && clickedIdx < views.Count)
            {
                dragSideIdx = -1;
                dropSideIdx = -1;
                isDraggingSide = false;
                string next = views[clickedIdx];
                if (next != "__sep__")
                {
                    netflixHome = false;
                    systemsHome = false;
                    view = next;
                    Filter();
                }
            }
            else
            {
                dragSideIdx = -1;
                dropSideIdx = -1;
                isDraggingSide = false;
            }
            side.Cursor = Cursors.Default;
            side.Invalidate();
        };

        status.Dock = DockStyle.Bottom; status.Height = 26; status.BackColor = Side; status.ForeColor = Color.FromArgb(165, 165, 165); status.TextAlign = ContentAlignment.MiddleLeft; status.UseMnemonic = false; status.Padding = new Padding(10, 0, 0, 0);
        grid.Dock = DockStyle.Fill; grid.BackColor = Back; grid.ForeColor = Fore; grid.Font = Font; grid.Visible = false;
        homePanel.Dock = DockStyle.Fill; homePanel.Font = Font;
        feedsPanel.Dock = DockStyle.Fill; feedsPanel.Font = Font; feedsPanel.Visible = false;
        feedsPanel.GetPcGames = delegate { return games.Where(g => Emulators.IsPc(g.Platform)).ToList(); };
        feedsPanel.OnCheckEmulatorUpdates = delegate { CheckEmulatorUpdates(); };

        Controls.Add(feedsPanel); Controls.Add(homePanel); Controls.Add(grid); Controls.Add(side); Controls.Add(status); Controls.Add(bar);

        miHome.Click += delegate { ShowNetflixHome(); };
        miAll.Click += delegate { ShowAllGames(); };
        miSystems.Click += delegate { ShowSystemsHome(); };
        miFeeds.Click += delegate { ShowFeeds(); };
        miScan.Click += delegate { ChooseFolder(); };
        miScanPc.Click += delegate { StartScanInstalledPc(); };
        miAddPcGame.Click += delegate { AddManualPcGameDialog(); };
        miFolder.Click += delegate { ChooseFolder(); };
        miArt.Click += delegate { StartArt(); };
        miEmu.Click += delegate { EditEmulators(); };
        miRandom.Click += delegate { PickRandomGame(); };
        miSyncBackup.Click += delegate { BackupProfileToMega(); };
        miSyncRestore.Click += delegate { RestoreProfileFromMega(); };
        miFullscreen.Click += delegate { ToggleFullscreen(); };
        miUpdate.Click += delegate { CheckForAppUpdate(); };
        search.TextChanged += delegate
        {
            if (!String.IsNullOrEmpty(search.Text)) { feedsView = false; netflixHome = false; }
            Filter();
        };
        sort.SelectedIndexChanged += delegate { Filter(); };
        side.SelectedIndexChanged += delegate
        {
            if (filling || dragSideIdx >= 0 || isDraggingSide) return;
            if (side.SelectedIndex < 0 || side.SelectedIndex >= views.Count) return;
            string next = views[side.SelectedIndex];
            if (next == "__sep__") return;
            if (next == "__home__") { ShowNetflixHome(); return; }
            netflixHome = false;
            systemsHome = false;
            view = next;
            Filter();
        };
        homePanel.PlatformSelected += delegate(string target)
        {
            if (target == "All games") ShowAllGames();
            else OpenSystem(target);
        };
        homePanel.RecentGameClicked += delegate(Game g)
        {
            ShowGameDetails(g);
        };
        homePanel.OnSetSystemBanner = delegate(string platName) { SetSystemBanner(platName); };
        homePanel.OpenFeedsClicked += delegate
        {
            ShowFeeds();
        };
        // Single click: open a system tile; Double click: play a game
        grid.Picked += delegate
        {
            if (grid.Selected == null) return;
            if (systemsHome && grid.Selected.Key != null && grid.Selected.Key.StartsWith("sys:", StringComparison.Ordinal))
                OpenSystem(grid.Selected.Key.Substring(4));
            else if (!systemsHome && !(grid.Selected.Key != null && grid.Selected.Key.StartsWith("sys:", StringComparison.Ordinal)))
                ShowGameDetails(grid.Selected);
        };
        grid.Activated += delegate
        {
            if (systemsHome && grid.Selected != null && grid.Selected.Key != null && grid.Selected.Key.StartsWith("sys:", StringComparison.Ordinal))
                OpenSystem(grid.Selected.Key.Substring(4));
            else
                Play();
        };
        grid.GetHiddenCount = delegate { return hiddenKeys.Count; };
        grid.IsFavorite = delegate(Game g) { return g != null && favoriteKeys.Contains(HiddenKeyOf(g)); };
        grid.ToggleFavoriteRequested += delegate(Game g) { ToggleFavorite(g); };
        grid.CollectionRequested += delegate(Game g) { AddToCollectionDialog(g); };
        homePanel.GetCollections = delegate
        {
            var res = new Dictionary<string, List<Game>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in collections)
                res[kv.Key] = games.Where(g => kv.Value.Contains(HiddenKeyOf(g))).OrderBy(g => g.Name).ToList();
            return res;
        };
        homePanel.IsFavorite = delegate(Game g) { return g != null && favoriteKeys.Contains(HiddenKeyOf(g)); };
        grid.DownloadRequested += delegate(Game g) { StartMegaDownload(g); };
        grid.DownloadArtRequested += delegate(Game g) { DownloadBoxArtFromGoogle(g); };
        grid.UploadArtRequested += delegate(Game g) { UploadGameArt(g); };
        grid.HideRequested += delegate(Game g) { HideGame(g); };
        grid.RestoreHiddenRequested += delegate { RestoreHiddenGames(); };

        try { Load_(); }
        catch (Exception ex) { MessageBox.Show("Could not read the saved library: " + ex.Message, Text); }
        Refill();
        StartXboxControllerPolling();
        Shown += delegate
        {
            EnsureEmulatorPackOnFirstRun();
            EnsureSgdbKey();
            AutoStartMegaAndScan();
            if (!File.Exists(Stored("installed_pc.txt"))) StartScanInstalledPc();
            SilentUpdateCheck();
        };
    }

    void ShowNetflixHome()
    {
        feedsView = false;
        netflixHome = true;
        systemsHome = false;
        view = "__home__";
        search.Text = "";
        Sidebar();
        Filter();
        status.Text = games.Count == 0
            ? "Press Scan library to find games."
            : "Home  |  " + games.Count + " games across " + games.Select(g => g.Platform).Distinct().Count() + " systems";
    }

    void ShowAllGames()
    {
        feedsView = false;
        netflixHome = false;
        systemsHome = false;
        view = "All games";
        Sidebar();
        Filter();
        status.Text = "All games  |  " + games.Count + " games";
    }

    void ShowFeeds()
    {
        feedsView = true;
        netflixHome = false;
        systemsHome = false;
        UpdateNavHighlights();
        homePanel.Visible = false;
        grid.Visible = false;
        feedsPanel.Visible = true;
        feedsPanel.EnsureLoaded();
        status.Text = "Feeds  |  New Steam releases & retro/gaming news";
    }

    void ShowSystemsHome()
    {
        feedsView = false;
        netflixHome = false;
        systemsHome = true;
        view = "All games";
        search.Text = "";
        Sidebar();
        Filter();
        status.Text = games.Count == 0
            ? "Press Scan library to find games."
            : "Choose a system  |  " + games.Count + " games total";
    }

    void OpenSystem(string platformOrFamily)
    {
        feedsView = false;
        netflixHome = false;
        systemsHome = false;
        // Prefer exact platform match; if it's a family name, use family: filter
        if (platformOrFamily.StartsWith("col:", StringComparison.Ordinal))
            view = platformOrFamily;
        else if (games.Any(g => String.Equals(g.Platform, platformOrFamily, StringComparison.OrdinalIgnoreCase)))
            view = platformOrFamily;
        else
            view = "family:" + platformOrFamily;
        Sidebar();
        Filter();
        status.Text = view.StartsWith("family:")
            ? (view.Substring(7) + "  |  " + games.Count(g => InView(g, view)) + " games")
            : (view + "  |  " + games.Count(g => InView(g, view)) + " games");
    }


    string FindMegaExecutable()
    {
        string[] candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MEGA", "MEGAsync.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MEGA", "MEGAsync.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MEGAsync", "MEGAsync.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MEGA", "MEGAsync.exe")
        };

        foreach (string candidate in candidates)
            if (!String.IsNullOrEmpty(candidate) && File.Exists(candidate)) return candidate;

        try
        {
            object registered = Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\MEGAsync.exe", null, null);
            string path = registered as string;
            if (!String.IsNullOrEmpty(path) && File.Exists(path)) return path;
        }
        catch { }

        try
        {
            object registered = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\MEGAsync.exe", null, null);
            string path = registered as string;
            if (!String.IsNullOrEmpty(path) && File.Exists(path)) return path;
        }
        catch { }

        return null;
    }

    string GuessMegaLocalRoot()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string[] candidates = new[]
        {
            Path.Combine(docs, "MEGA"),
            Path.Combine(docs, "MEGAsync"),
            Path.Combine(userProfile, "MEGA"),
            Path.Combine(userProfile, "MEGAsync"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MEGAsync"),
            Path.Combine(userProfile, "OneDrive", "MEGA")
        };
        foreach (string path in candidates)
            if (!String.IsNullOrEmpty(path) && Directory.Exists(path)) return path;
        return null;
    }

    // Ask: scan MEGA cloud (no download) or a local folder on the PC.
    // Returns either a normal path, or "mega:/MEGA/games/more-games" for cloud mode.
    string AskFolderToScan(bool isStartup)
    {
        var choice = MessageBox.Show(this,
            "Scan your MEGA cloud folder (no download of the 5 TB)?\n\n" +
            "Yes = list games from MEGA via MEGAcmd (path /MEGA/games/more-games)\n" +
            "No  = pick a local folder already on this PC",
            "Scan source",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);

        if (choice == DialogResult.Cancel)
        {
            if (isStartup)
                status.Text = "Startup scan canceled. Use Scan library when ready.";
            else
                status.Text = "Scan canceled.";
            return null;
        }

        if (choice == DialogResult.Yes)
        {
            string remote = "/MEGA/games/more-games";
            // Allow override if they already have a mega: root saved
            if (!String.IsNullOrEmpty(root) && root.StartsWith("mega:", StringComparison.OrdinalIgnoreCase))
                remote = root.Substring(5);
            using (var input = new Form())
            {
                input.Text = "MEGA cloud path";
                input.FormBorderStyle = FormBorderStyle.FixedDialog;
                input.StartPosition = FormStartPosition.CenterParent;
                input.ClientSize = new Size(480, 120);
                input.MaximizeBox = false;
                input.MinimizeBox = false;
                var label = new Label { Left = 12, Top = 12, Width = 450, Text = "Cloud path to scan (from MEGAcmdShell):" };
                var box = new TextBox { Left = 12, Top = 40, Width = 450, Text = remote };
                var ok = new Button { Text = "Scan cloud", DialogResult = DialogResult.OK, Left = 280, Top = 78, Width = 90 };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 376, Top = 78, Width = 90 };
                input.Controls.AddRange(new Control[] { label, box, ok, cancel });
                input.AcceptButton = ok;
                input.CancelButton = cancel;
                if (input.ShowDialog(this) != DialogResult.OK) return null;
                remote = box.Text.Trim().Replace('\\', '/');
                if (remote.Length == 0) return null;
                if (!remote.StartsWith("/")) remote = "/" + remote;
                return "mega:" + remote;
            }
        }

        // Local folder on the PC
        try
        {
            string megaExe = FindMegaExecutable();
            if (megaExe != null)
                Process.Start(new ProcessStartInfo { FileName = megaExe, UseShellExecute = true });
        }
        catch { }

        using (var dialog = new FolderBrowserDialog())
        {
            dialog.Description = "Select a games folder already on this PC";
            dialog.ShowNewFolderButton = false;
            if (!String.IsNullOrEmpty(root) && !root.StartsWith("mega:") && Directory.Exists(root))
                dialog.SelectedPath = root;
            else
            {
                string guess = GuessMegaLocalRoot();
                if (guess != null) dialog.SelectedPath = guess;
            }
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                if (isStartup)
                    status.Text = "Startup scan canceled. Use Scan library when ready.";
                else
                    status.Text = "Folder selection canceled.";
                return null;
            }
            return dialog.SelectedPath;
        }
    }

    ushort prevPadButtons = 0;
    DateTime lastPadMove = DateTime.MinValue;
    bool padConnectedShown = false;

    void StartXboxControllerPolling()
    {
        var padTimer = new System.Windows.Forms.Timer { Interval = 65 };
        padTimer.Tick += delegate
        {
            if (Form.ActiveForm != this) return;
            XboxController.XInputState st;
            if (!XboxController.TryGetState(out st)) return;
            if (!padConnectedShown)
            {
                padConnectedShown = true;
                if (status.Text.IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) < 0)
                    status.Text = "🎮 Xbox One controller connected  |  D-Pad/Stick: Move  •  A: Details/Open  •  X: Play  •  B: Home";
            }

            ushort btns = st.Gamepad.wButtons;
            ushort pressed = (ushort)(btns & ~prevPadButtons);
            prevPadButtons = btns;

            bool up = (btns & XboxController.DPAD_UP) != 0 || st.Gamepad.sThumbLY > 16000;
            bool down = (btns & XboxController.DPAD_DOWN) != 0 || st.Gamepad.sThumbLY < -16000;
            bool left = (btns & XboxController.DPAD_LEFT) != 0 || st.Gamepad.sThumbLX < -16000;
            bool right = (btns & XboxController.DPAD_RIGHT) != 0 || st.Gamepad.sThumbLX > 16000;

            if ((up || down || left || right) && (DateTime.UtcNow - lastPadMove).TotalMilliseconds > 170)
            {
                lastPadMove = DateTime.UtcNow;
                int dx = left ? -1 : (right ? 1 : 0);
                int dy = up ? -1 : (down ? 1 : 0);
                if (grid.Visible)
                    grid.MoveSelection(dx, dy);
                else if (homePanel.Visible)
                    homePanel.MoveSelection(dx, dy);
            }

            if ((pressed & XboxController.LB) != 0) ShowNetflixHome();
            else if ((pressed & XboxController.RB) != 0) ShowAllGames();
            else if ((pressed & XboxController.BTN_Y) != 0) ShowFeeds();
            else if ((pressed & XboxController.BACK) != 0) PickRandomGame();
            else if ((pressed & XboxController.START) != 0) navMenu.Show(hamburgerBtn, new Point(0, hamburgerBtn.Height + 2));
            else if ((pressed & XboxController.BTN_B) != 0) ShowNetflixHome();
            else if ((pressed & XboxController.BTN_A) != 0)
            {
                if (homePanel.Visible)
                    homePanel.ActivateSelection();
                else if (grid.Visible && grid.Selected != null)
                {
                    if (systemsHome && grid.Selected.Key != null && grid.Selected.Key.StartsWith("sys:", StringComparison.Ordinal))
                        OpenSystem(grid.Selected.Key.Substring(4));
                    else
                        ShowGameDetails(grid.Selected);
                }
            }
            else if ((pressed & XboxController.BTN_X) != 0 && grid.Visible && grid.Selected != null)
            {
                if (!(systemsHome && grid.Selected.Key != null && grid.Selected.Key.StartsWith("sys:", StringComparison.Ordinal)))
                    Play();
            }
        };
        padTimer.Start();
    }

    void EnsureEmulatorPackOnFirstRun()
    {
        if (Emulators.EmuPackInitDone) return;
        bool canceled = false;
        Exception error = null;

        using (var dlg = new Form())
        {
            dlg.Text = "First-Time Emulator Setup — SWB ARCADE";
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.ClientSize = new Size(460, 140);
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.ControlBox = false;
            dlg.BackColor = Back;
            dlg.ForeColor = Fore;
            dlg.Font = Font;

            var title = new Label
            {
                Left = 16, Top = 14, Width = 428, Height = 22,
                Font = new Font("Consolas", 10f, FontStyle.Bold),
                ForeColor = Accent,
                Text = "Installing emulators for one-click play..."
            };
            var bar = new ProgressBar
            {
                Left = 16, Top = 44, Width = 428, Height = 20,
                Minimum = 0, Maximum = 100, Style = ProgressBarStyle.Continuous
            };
            var detail = new Label
            {
                Left = 16, Top = 74, Width = 320, Height = 20,
                ForeColor = Color.FromArgb(150, 185, 160),
                Text = "Preparing emulator pack..."
            };
            var cancelBtn = MakeButton("Skip", 90);
            cancelBtn.Left = 354;
            cancelBtn.Top = 94;
            cancelBtn.Click += delegate
            {
                canceled = true;
                cancelBtn.Enabled = false;
                detail.Text = "Skipping...";
            };

            dlg.Controls.AddRange(new Control[] { title, bar, detail, cancelBtn });

            var worker = new BackgroundWorker { WorkerReportsProgress = true };
            worker.DoWork += delegate
            {
                Emulators.DownloadGitHubEmulatorPack(
                    delegate(int pct, string msg) { worker.ReportProgress(pct, msg); },
                    delegate { return canceled; });
            };
            worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
            {
                bar.Value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
                if (e.UserState is string) detail.Text = (string)e.UserState;
            };
            worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                if (e.Error != null) error = e.Error.GetBaseException();
                dlg.Close();
            };
            dlg.Shown += delegate { worker.RunWorkerAsync(); };
            dlg.ShowDialog(this);
        }

        if (canceled || error is OperationCanceledException)
        {
            Emulators.EmuPackInitDone = true;
            try { Emulators.Save(); } catch { }
            status.Text = "Emulator pack setup skipped.";
        }
        else if (error == null)
        {
            status.Text = "All portable emulators installed and ready for one-click play.";
        }
    }

    void EnsureMesenOnFirstRun()
    {
        if (Emulators.MesenInitDone) return;
        if (File.Exists(Emulators.MesenExePath))
        {
            Emulators.Standalone["NES"] = Emulators.MesenExePath;
            Emulators.Standalone["nes"] = Emulators.MesenExePath;
            Emulators.MesenInitDone = true;
            try { Emulators.Save(); } catch { }
            return;
        }

        while (true)
        {
            bool canceled = false;
            Exception error = null;

            using (var dlg = new Form())
            {
                dlg.Text = "First-Time Setup — SWB Launcher";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.ClientSize = new Size(440, 130);
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ControlBox = false;
                dlg.BackColor = Back;
                dlg.ForeColor = Fore;
                dlg.Font = Font;

                var title = new Label
                {
                    Left = 16, Top = 14, Width = 408, Height = 22,
                    Text = "Downloading Mesen (NES emulator) for first-time setup..."
                };
                var bar = new ProgressBar
                {
                    Left = 16, Top = 44, Width = 408, Height = 20,
                    Minimum = 0, Maximum = 100, Style = ProgressBarStyle.Continuous
                };
                var detail = new Label
                {
                    Left = 16, Top = 72, Width = 300, Height = 20,
                    ForeColor = Color.FromArgb(150, 175, 200),
                    Text = "Preparing download..."
                };
                var cancelBtn = MakeButton("Skip", 90);
                cancelBtn.Left = 334;
                cancelBtn.Top = 86;
                cancelBtn.Click += delegate
                {
                    canceled = true;
                    cancelBtn.Enabled = false;
                    detail.Text = "Canceling...";
                };

                dlg.Controls.AddRange(new Control[] { title, bar, detail, cancelBtn });

                var worker = new BackgroundWorker { WorkerReportsProgress = true };
                worker.DoWork += delegate
                {
                    Emulators.DownloadAndInstallMesen(
                        delegate(int pct, string msg)
                        {
                            worker.ReportProgress(pct, msg);
                        },
                        delegate { return canceled; });
                };
                worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
                {
                    int val = Math.Max(0, Math.Min(100, e.ProgressPercentage));
                    bar.Value = val;
                    if (e.UserState is string) detail.Text = (string)e.UserState;
                };
                worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
                {
                    if (e.Error != null) error = e.Error.GetBaseException();
                    dlg.Close();
                };

                dlg.Shown += delegate { worker.RunWorkerAsync(); };
                dlg.ShowDialog(this);
            }

            if (error == null && !canceled)
            {
                status.Text = "Mesen (NES emulator) downloaded and ready.";
                return;
            }

            if (canceled || error is OperationCanceledException)
            {
                Emulators.MesenInitDone = true;
                try { Emulators.Save(); } catch { }
                status.Text = "Mesen setup skipped.";
                return;
            }

            var retry = MessageBox.Show(this,
                "Could not download Mesen for NES ROMs:\n" + error.Message + "\n\nRetry download?",
                "First-Time Setup",
                MessageBoxButtons.RetryCancel,
                MessageBoxIcon.Warning);

            if (retry != DialogResult.Retry)
            {
                Emulators.MesenInitDone = true;
                try { Emulators.Save(); } catch { }
                status.Text = "Mesen setup skipped.";
                return;
            }
        }
    }

    void AutoStartMegaAndScan()
    {
        if (games.Count > 0)
        {
            status.Text = games.Count + " games ready  |  " + root;
            return;
        }
        string target = AskFolderToScan(true);
        if (target == null) return;
        StartScan(target);
    }

    string Stored(string name) { return Path.Combine(store, name); }

    void LoadPlatformFamilies()
    {
        platformFamilyOverrides.Clear();
        try
        {
            string p = Stored("platform_families.txt");
            if (!File.Exists(p)) return;
            foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string plat = line.Substring(0, eq).Trim();
                string fam = line.Substring(eq + 1).Trim();
                if (plat.Length > 0 && fam.Length > 0) platformFamilyOverrides[plat] = fam;
            }
        }
        catch { }
    }

    void SavePlatformFamilies()
    {
        try
        {
            Directory.CreateDirectory(store);
            var lines = new List<string>();
            foreach (var kv in platformFamilyOverrides)
                lines.Add(kv.Key + "=" + kv.Value);
            File.WriteAllLines(Stored("platform_families.txt"), lines, Encoding.UTF8);
        }
        catch { }
    }

    void AssignPlatformFamily(string platform, string family)
    {
        platformFamilyOverrides[platform] = family;
        SavePlatformFamilies();
        foreach (Game g in games)
        {
            if (String.Equals(g.Platform, platform, StringComparison.OrdinalIgnoreCase))
                g.Family = family;
        }
        Sidebar();
        Filter();
        status.Text = "Moved " + platform + " into " + family + ".";
    }

    static string HiddenKeyOf(Game g)
    {
        return (g.Platform ?? "") + "|" + (g.Key ?? "");
    }

    void LoadHidden()
    {
        hiddenKeys.Clear();
        try
        {
            string p = Stored("hidden.txt");
            if (!File.Exists(p)) return;
            foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
            {
                string k = line.Trim();
                if (k.Length > 0) hiddenKeys.Add(k);
            }
        }
        catch { }
    }

    void SaveHidden()
    {
        try
        {
            Directory.CreateDirectory(store);
            File.WriteAllLines(Stored("hidden.txt"), hiddenKeys.ToArray(), Encoding.UTF8);
        }
        catch { }
    }

    void StartMegaDownload(Game g)
    {
        if (g == null || g.Launch == null || g.Launch.Count == 0) return;
        if (!root.StartsWith("mega:", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "This library is already local.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string defaultDir = String.IsNullOrEmpty(lastDownloadDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "SWBLauncher")
            : lastDownloadDir;

        string destDir;
        using (var d = new FolderBrowserDialog())
        {
            d.Description = "Choose where to download " + g.Name + " from MEGA";
            if (Directory.Exists(defaultDir)) d.SelectedPath = defaultDir;
            if (d.ShowDialog(this) != DialogResult.OK) return;
            destDir = d.SelectedPath;
        }
        lastDownloadDir = destDir;

        string baseRemote = root.Substring(5).TrimEnd('/');
        string rel = g.Launch[0].Rel.Replace('\\', '/').TrimStart('/');
        int lastSlash = rel.LastIndexOf('/');
        bool folderDownload = lastSlash >= 0 && (g.Launch.Count > 1 || Emulators.IsPc(g.Platform));
        string remoteTarget = folderDownload
            ? (baseRemote + "/" + rel.Substring(0, lastSlash))
            : (baseRemote + "/" + rel);

        status.Text = "Downloading " + g.Name + " from MEGA...";
        Exception dlErr = null;
        bool canceled = false;
        using (var dlg = new Form())
        {
            dlg.Text = "MEGA Download — " + g.Name;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.ClientSize = new Size(490, 138);
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.ControlBox = false;
            dlg.BackColor = Back;
            dlg.ForeColor = Fore;
            dlg.Font = Font;

            var lbl = new Label { Left = 16, Top = 14, Width = 458, Height = 22, Font = new Font("Consolas", 10f, FontStyle.Bold), ForeColor = Accent, Text = "Downloading " + g.Name + " from MEGA..." };
            var bar = new ProgressBar { Left = 16, Top = 44, Width = 458, Height = 20, Minimum = 0, Maximum = 100, Style = g.Bytes > 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee };
            var detail = new Label { Left = 16, Top = 72, Width = 350, Height = 22, ForeColor = Color.FromArgb(150, 185, 160), Text = "Connecting to MEGA..." };
            var cancelBtn = MakeButton("Cancel", 94);
            cancelBtn.Left = 380; cancelBtn.Top = 92;
            cancelBtn.Click += delegate
            {
                canceled = true;
                cancelBtn.Enabled = false;
                detail.Text = "Canceling transfer...";
            };
            dlg.Controls.AddRange(new Control[] { lbl, bar, detail, cancelBtn });

            var worker = new BackgroundWorker { WorkerReportsProgress = true };
            worker.DoWork += delegate
            {
                Library.DownloadFromMega(remoteTarget, destDir, g.Bytes,
                    delegate(int pct, string txt) { worker.ReportProgress(pct, txt); },
                    delegate { return canceled; });
            };
            worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
            {
                if (g.Bytes > 0 || e.ProgressPercentage > 0)
                {
                    bar.Style = ProgressBarStyle.Continuous;
                    bar.Value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
                }
                if (e.UserState is string) detail.Text = (string)e.UserState;
            };
            worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                if (e.Error != null) dlErr = e.Error.GetBaseException();
                if (!dlg.IsDisposed) dlg.Close();
            };
            dlg.Shown += delegate { worker.RunWorkerAsync(); };
            dlg.ShowDialog(this);
        }

        if (canceled || dlErr is OperationCanceledException)
        {
            status.Text = "MEGA download canceled.";
        }
        else if (dlErr != null)
        {
            status.Text = "MEGA download failed for " + g.Name + ".";
            MessageBox.Show(this, "Could not download " + g.Name + " from MEGA:\n\n" + dlErr.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else
        {
            status.Text = "Downloaded " + g.Name + " to " + destDir;
            string setupExe = null;
            try
            {
                var exes = Directory.GetFiles(destDir, "*.exe", SearchOption.AllDirectories);
                setupExe = exes.FirstOrDefault(x => Path.GetFileName(x).StartsWith("setup", StringComparison.OrdinalIgnoreCase));
                if (setupExe == null && Emulators.IsPc(g.Platform))
                    setupExe = exes.FirstOrDefault(x => !Regex.IsMatch(Path.GetFileNameWithoutExtension(x), "unins|redist|dxweb|dotnet|vc_?red|crash", RegexOptions.IgnoreCase));
            }
            catch { }

            if (!String.IsNullOrEmpty(setupExe) && File.Exists(setupExe))
            {
                var run = MessageBox.Show(this,
                    g.Name + " finished downloading to:\n" + destDir + "\n\nLaunch " + Path.GetFileName(setupExe) + " now?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (run == DialogResult.Yes)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = setupExe,
                            WorkingDirectory = Path.GetDirectoryName(setupExe),
                            UseShellExecute = true
                        });
                        status.Text = "Launched " + Path.GetFileName(setupExe) + " for " + g.Name + ".";
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Could not launch " + setupExe + ":\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
            else
            {
                MessageBox.Show(this, g.Name + " finished downloading to:\n" + destDir, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    void DownloadBoxArtFromGoogle(Game g)
    {
        if (g == null) return;
        string query = BoxArt.Title(g.Name);
        if (!String.IsNullOrEmpty(g.Platform) && g.Platform != "PC" && g.Platform != "Disc image" && g.Platform != "Archive")
            query += " " + g.Platform;
        query += " box art";
        string searchUrl = "https://www.google.com/search?tbm=isch&q=" + Uri.EscapeDataString(query);

        try { Process.Start(new ProcessStartInfo { FileName = searchUrl, UseShellExecute = true }); }
        catch { }

        using (var dlg = new Form())
        {
            dlg.Text = "Download Box Art — " + g.Name;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.ClientSize = new Size(540, 175);
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.BackColor = Back;
            dlg.ForeColor = Fore;
            dlg.Font = Font;

            var info = new Label
            {
                Left = 14, Top = 12, Width = 512, Height = 42,
                Text = "Google Images opened in your browser. Click an image, then right-click it and choose 'Copy image address' (or 'Copy image'), and paste/apply it below:"
            };
            var urlBox = new TextBox
            {
                Left = 14, Top = 62, Width = 512,
                BackColor = Raised, ForeColor = Fore
            };
            var pasteBtn = MakeButton("Paste from Clipboard", 160);
            pasteBtn.Left = 14; pasteBtn.Top = 100;
            var applyBtn = MakeButton("Download & Apply", 150);
            applyBtn.Left = 276; applyBtn.Top = 100;
            applyBtn.BackColor = Accent;
            applyBtn.ForeColor = Color.FromArgb(8, 12, 9);
            var cancelBtn = MakeButton("Cancel", 90);
            cancelBtn.Left = 436; cancelBtn.Top = 100;
            cancelBtn.DialogResult = DialogResult.Cancel;

            var hint = new Label
            {
                Left = 14, Top = 140, Width = 512, Height = 22,
                ForeColor = Color.FromArgb(150, 175, 155),
                Text = "Tip: Copying the image directly (Copy image) also works when you click Paste / Apply."
            };

            Action applyAction = delegate
            {
                string target = BoxArt.CachePath(Stored("covers"), g);
                string u = urlBox.Text.Trim();
                try
                {
                    if (!String.IsNullOrEmpty(u) && (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                    {
                        var req = (HttpWebRequest)WebRequest.Create(u);
                        req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
                        req.Timeout = 20000;
                        req.AllowAutoRedirect = true;
                        using (var resp = req.GetResponse())
                        using (var s = resp.GetResponseStream())
                        using (var ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            byte[] bytes = ms.ToArray();
                            if (bytes.Length < 24) throw new IOException("Downloaded file is not a valid image.");
                            Directory.CreateDirectory(Path.GetDirectoryName(target));
                            File.WriteAllBytes(target, bytes);
                        }
                    }
                    else if (Clipboard.ContainsImage())
                    {
                        using (Image img = Clipboard.GetImage())
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(target));
                            img.Save(target, System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    else
                    {
                        MessageBox.Show(dlg, "Paste a valid image URL (http/https) or copy an image to your clipboard first.", dlg.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    g.Art = target;
                    CoverCache.Clear();
                    grid.Invalidate();
                    homePanel.RefreshRows();
                    status.Text = "Downloaded and applied box art for " + g.Name + ".";
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(dlg, "Could not apply box art:\n" + ex.Message, dlg.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            pasteBtn.Click += delegate
            {
                if (Clipboard.ContainsText())
                {
                    string clip = Clipboard.GetText().Trim();
                    if (clip.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || clip.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        urlBox.Text = clip;
                        return;
                    }
                }
                if (Clipboard.ContainsImage())
                {
                    applyAction();
                }
                else
                {
                    MessageBox.Show(dlg, "Clipboard does not contain an image or image URL yet.", dlg.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            applyBtn.Click += delegate { applyAction(); };

            dlg.Controls.AddRange(new Control[] { info, urlBox, pasteBtn, applyBtn, cancelBtn, hint });
            dlg.AcceptButton = applyBtn;
            dlg.CancelButton = cancelBtn;
            dlg.ShowDialog(this);
        }
    }

    void UploadGameArt(Game g)
    {
        if (g == null) return;
        using (var d = new OpenFileDialog())
        {
            d.Title = "Select box art for " + g.Name;
            d.Filter = "Image Files|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All Files|*.*";
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                string target = BoxArt.CachePath(Stored("covers"), g);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(d.FileName, target, true);
                g.Art = target;
                CoverCache.Clear();
                grid.Invalidate();
                homePanel.RefreshRows();
                status.Text = "Updated box art for " + g.Name + ".";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not load image:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    void LoadFavorites()
    {
        favoriteKeys.Clear();
        try
        {
            string p = Stored("favorites.txt");
            if (!File.Exists(p)) return;
            foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
            {
                string k = line.Trim();
                if (k.Length > 0) favoriteKeys.Add(k);
            }
        }
        catch { }
    }

    void SaveFavorites()
    {
        try
        {
            Directory.CreateDirectory(store);
            File.WriteAllLines(Stored("favorites.txt"), favoriteKeys.ToArray(), Encoding.UTF8);
        }
        catch { }
    }

    void ToggleFavorite(Game g)
    {
        if (g == null) return;
        string k = HiddenKeyOf(g);
        if (favoriteKeys.Contains(k))
        {
            favoriteKeys.Remove(k);
            status.Text = "Removed \"" + g.Name + "\" from Favorites.";
        }
        else
        {
            favoriteKeys.Add(k);
            status.Text = "Added \"" + g.Name + "\" to Favorites.";
        }
        SaveFavorites();
        grid.Invalidate();
        if (netflixHome) homePanel.ShowLibrary(games);
    }

    void PickRandomGame()
    {
        var pool = (!netflixHome && !systemsHome && !feedsView)
            ? games.Where(g => InView(g, view)).ToList()
            : games;
        if (pool == null || pool.Count == 0)
        {
            MessageBox.Show(this, "No games available to pick from.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var pick = pool[new Random().Next(pool.Count)];
        ShowGameDetails(pick);
    }

    void LoadCollections()
    {
        collections.Clear();
        try
        {
            string p = Stored("collections.txt");
            if (!File.Exists(p)) return;
            foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
            {
                string[] a = line.Split(new[] { '\t' }, 2);
                if (a.Length < 2) continue;
                string col = a[0].Trim(), key = a[1].Trim();
                if (col.Length == 0 || key.Length == 0) continue;
                HashSet<string> set;
                if (!collections.TryGetValue(col, out set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    collections[col] = set;
                }
                set.Add(key);
            }
        }
        catch { }
    }

    void SaveCollections()
    {
        try
        {
            Directory.CreateDirectory(store);
            var lines = new List<string>();
            foreach (var kv in collections)
                foreach (string k in kv.Value)
                    lines.Add(kv.Key + "\t" + k);
            File.WriteAllLines(Stored("collections.txt"), lines, Encoding.UTF8);
        }
        catch { }
    }

    void AddToCollectionDialog(Game g)
    {
        if (g == null) return;
        using (var d = new Form())
        {
            d.Text = "Add to Collection — " + g.Name;
            d.FormBorderStyle = FormBorderStyle.FixedDialog;
            d.StartPosition = FormStartPosition.CenterParent;
            d.ClientSize = new Size(380, 140);
            d.MaximizeBox = false;
            d.MinimizeBox = false;
            d.BackColor = Back;
            d.ForeColor = Fore;
            d.Font = Font;

            var lbl = new Label { Left = 14, Top = 14, Width = 350, Text = "Collection name (pick existing or type a new one):" };
            var box = new ComboBox { Left = 14, Top = 42, Width = 350, BackColor = Raised, ForeColor = Fore };
            foreach (var k in collections.Keys.OrderBy(x => x)) box.Items.Add(k);
            var ok = MakeButton("Add", 90); ok.Left = 180; ok.Top = 88; ok.DialogResult = DialogResult.OK;
            var cancel = MakeButton("Cancel", 90); cancel.Left = 274; cancel.Top = 88; cancel.DialogResult = DialogResult.Cancel;
            d.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
            d.AcceptButton = ok;
            d.CancelButton = cancel;
            if (d.ShowDialog(this) != DialogResult.OK) return;

            string colName = box.Text.Trim();
            if (colName.Length == 0) return;
            HashSet<string> set;
            if (!collections.TryGetValue(colName, out set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                collections[colName] = set;
            }
            set.Add(HiddenKeyOf(g));
            SaveCollections();
            Sidebar();
            if (netflixHome) homePanel.ShowLibrary(games);
            status.Text = "Added \"" + g.Name + "\" to collection \"" + colName + "\".";
        }
    }

    void SetSystemBanner(string platformName)
    {
        if (String.IsNullOrEmpty(platformName)) return;
        using (var d = new OpenFileDialog())
        {
            d.Title = "Select banner image for " + platformName;
            d.Filter = "Image Files|*.png;*.jpg;*.jpeg|All Files|*.*";
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                string sysDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "systems");
                Directory.CreateDirectory(sysDir);
                string ext = Path.GetExtension(d.FileName).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") ext = ".png";
                foreach (string oldExt in new[] { ".png", ".jpg", ".jpeg" })
                {
                    string oldFile = Path.Combine(sysDir, platformName + oldExt);
                    if (File.Exists(oldFile)) File.Delete(oldFile);
                }
                File.Copy(d.FileName, Path.Combine(sysDir, platformName + ext), true);
                SystemIcons.ClearCustomBanner(platformName);
                homePanel.ShowLibrary(games);
                status.Text = "Updated system banner for " + platformName + ".";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not set banner:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    void BackupProfileToMega()
    {
        status.Text = "Backing up saves & profile to MEGA (/MEGA/SWBLauncher_Backup)...";
        var w = new BackgroundWorker();
        w.DoWork += delegate
        {
            string remote = "/MEGA/SWBLauncher_Backup";
            foreach (string fn in new[] { "playtime.txt", "favorites.txt", "collections.txt", "platform_families.txt", "platform_order.txt" })
            {
                string p = Stored(fn);
                if (File.Exists(p)) Library.UploadToMega(p, remote);
            }
            string savesDir = Stored("saves");
            if (Directory.Exists(savesDir)) Library.UploadToMega(savesDir, remote);
        };
        w.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            if (e.Error != null)
            {
                status.Text = "MEGA backup failed.";
                MessageBox.Show(this, "Backup failed:\n" + e.Error.GetBaseException().Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                status.Text = "Saves & profile backed up to MEGA.";
                MessageBox.Show(this, "Saves, playtime, favorites, and collections backed up to /MEGA/SWBLauncher_Backup.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
        w.RunWorkerAsync();
    }

    void RestoreProfileFromMega()
    {
        var ans = MessageBox.Show(this, "Download saves & profile from /MEGA/SWBLauncher_Backup and overwrite local files?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ans != DialogResult.Yes) return;
        status.Text = "Restoring saves & profile from MEGA...";
        var w = new BackgroundWorker();
        w.DoWork += delegate
        {
            Directory.CreateDirectory(store);
            Library.DownloadFromMega("/MEGA/SWBLauncher_Backup", store);
        };
        w.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            if (e.Error != null)
            {
                status.Text = "MEGA restore failed.";
                MessageBox.Show(this, "Restore failed:\n" + e.Error.GetBaseException().Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                LoadFavorites();
                LoadCollections();
        LoadInstalledPcGames();
                LoadPlatformFamilies();
                Refill();
                status.Text = "Restored saves & profile from MEGA.";
            }
        };
        w.RunWorkerAsync();
    }

    void ToggleFullscreen()
    {
        isFullscreen = !isFullscreen;
        if (isFullscreen)
        {
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = FormWindowState.Normal;
        }
    }

    void SilentUpdateCheck()
    {
        string localCs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GameLibrary.cs");
        if (!File.Exists(localCs)) return;
        var w = new BackgroundWorker();
        w.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            string remote = DownloadTextWithFallback(
                "https://raw.githubusercontent.com/cainn8221/launch/main/gamelibrary.cs",
                "https://raw.githubusercontent.com/cainn8221/launch/main/GameLibrary.cs"
            );
            string cur = File.ReadAllText(localCs, Encoding.UTF8);
            e.Result = !String.IsNullOrWhiteSpace(remote) &&
                       remote.IndexOf("class MainForm", StringComparison.Ordinal) >= 0 &&
                       !String.Equals(cur.Replace("\r\n", "\n"), remote.Replace("\r\n", "\n"), StringComparison.Ordinal);
        };
        w.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            bool hasUpdate = (e.Error == null && e.Result is bool && (bool)e.Result);
            if (hasUpdate)
            {
                updateReadyPill.Text = "★ Update Ready";
                updateReadyPill.BackColor = Accent;
                updateReadyPill.ForeColor = Color.FromArgb(8, 12, 9);
            }
            else
            {
                updateReadyPill.Text = "Up to Date";
                updateReadyPill.BackColor = Raised;
                updateReadyPill.ForeColor = Color.FromArgb(110, 140, 118);
            }
        };
        w.RunWorkerAsync();
    }

    void HideGame(Game g)
    {
        if (g == null) return;
        hiddenKeys.Add(HiddenKeyOf(g));
        SaveHidden();
        games.Remove(g);
        if (grid.Selected == g) grid.Selected = null;
        Sidebar();
        Filter(true);
        status.Text = "Hidden \"" + g.Name + "\" from library.";
    }

    void RestoreHiddenGames()
    {
        if (hiddenKeys.Count == 0) return;
        hiddenKeys.Clear();
        SaveHidden();
        Refill();
        status.Text = "Restored hidden games to library.";
    }

    void Load_()
    {
        LoadPlatformFamilies();
        LoadHidden();
        LoadFavorites();
        LoadCollections();
        if (File.Exists(Stored("library.txt")))
        {
            string[] lines = File.ReadAllLines(Stored("library.txt"), Encoding.UTF8);
            if (lines.Length >= 2)
            {
                root = lines[0]; scannedAt = lines[1];
                foreach (string line in lines.Skip(2))
                {
                    string[] a = line.Split(new[] { '\t' }, 2);
                    files.Add(new FileEntry { Bytes = long.Parse(a[0]), Rel = a[1] });
                }
            }
        }
    }

    void SaveLibrary()
    {
        Directory.CreateDirectory(store);
        var lines = new List<string> { root, scannedAt };
        lines.AddRange(files.Select(f => f.Bytes + "\t" + f.Rel));
        File.WriteAllLines(Stored("library.txt"), lines, Encoding.UTF8);
    }

    void ChooseFolder()
    {
        string target = AskFolderToScan(false);
        if (target != null) StartScan(target);
    }

    void LoadInstalledPcGames()
    {
        installedPcGames.Clear();
        try
        {
            string p = Stored("installed_pc.txt");
            if (!File.Exists(p)) return;
            foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
            {
                string[] a = line.Split('\t');
                if (a.Length < 4) continue;
                long b = 0;
                long.TryParse(a[2], out b);
                installedPcGames.Add(new Game
                {
                    Key = a[0],
                    Name = a[1],
                    Platform = "PC",
                    Family = "PC",
                    Bytes = b,
                    DirectLaunch = a[3],
                    Launch = new List<FileEntry> { new FileEntry { Rel = a[3], Bytes = b } }
                });
            }
        }
        catch { }
    }

    void SaveInstalledPcGames()
    {
        try
        {
            Directory.CreateDirectory(store);
            var lines = installedPcGames.Select(g => g.Key + "\t" + g.Name + "\t" + g.Bytes + "\t" + (g.DirectLaunch ?? "")).ToList();
            File.WriteAllLines(Stored("installed_pc.txt"), lines, Encoding.UTF8);
        }
        catch { }
    }

    void AddManualPcGameDialog()
    {
        using (var d = new Form())
        {
            d.Text = "Add Installed PC Game";
            d.FormBorderStyle = FormBorderStyle.FixedDialog;
            d.StartPosition = FormStartPosition.CenterParent;
            d.ClientSize = new Size(520, 175);
            d.MaximizeBox = false;
            d.MinimizeBox = false;
            d.BackColor = Back;
            d.ForeColor = Fore;
            d.Font = Font;

            var l1 = new Label { Left = 14, Top = 14, Width = 490, Text = "Game Executable (.exe) or Steam/Shortcut (.url):" };
            var exeBox = new TextBox { Left = 14, Top = 36, Width = 406, BackColor = Raised, ForeColor = Fore };
            var browseBtn = MakeButton("Browse...", 82); browseBtn.Left = 426; browseBtn.Top = 34;

            var l2 = new Label { Left = 14, Top = 72, Width = 490, Text = "Game Title:" };
            var nameBox = new TextBox { Left = 14, Top = 94, Width = 492, BackColor = Raised, ForeColor = Fore };

            var addBtn = MakeButton("Add to Library", 130); addBtn.Left = 280; addBtn.Top = 132;
            addBtn.BackColor = Accent; addBtn.ForeColor = Color.FromArgb(8, 12, 9);
            addBtn.DialogResult = DialogResult.OK;
            var cancelBtn = MakeButton("Cancel", 90); cancelBtn.Left = 416; cancelBtn.Top = 132;
            cancelBtn.DialogResult = DialogResult.Cancel;

            browseBtn.Click += delegate
            {
                using (var ofd = new OpenFileDialog { Filter = "Games & Shortcuts|*.exe;*.url;*.lnk|All Files|*.*", Title = "Select Game Executable" })
                {
                    if (ofd.ShowDialog(d) != DialogResult.OK) return;
                    exeBox.Text = ofd.FileName;
                    if (String.IsNullOrWhiteSpace(nameBox.Text))
                    {
                        string guess = Path.GetFileNameWithoutExtension(ofd.FileName);
                        string parent = Path.GetFileName(Path.GetDirectoryName(ofd.FileName) ?? "");
                        if (Regex.IsMatch(guess, "^(game|launch|start|bin|win64|shipping)$", RegexOptions.IgnoreCase) && !String.IsNullOrEmpty(parent))
                            guess = parent;
                        nameBox.Text = BoxArt.Title(guess);
                    }
                }
            };

            d.Controls.AddRange(new Control[] { l1, exeBox, browseBtn, l2, nameBox, addBtn, cancelBtn });
            d.AcceptButton = addBtn;
            d.CancelButton = cancelBtn;
            if (d.ShowDialog(this) != DialogResult.OK) return;

            string targetExe = exeBox.Text.Trim();
            string title = nameBox.Text.Trim();
            if (String.IsNullOrEmpty(targetExe) || (!File.Exists(targetExe) && !targetExe.StartsWith("steam://", StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "Please select a valid game executable.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (String.IsNullOrEmpty(title)) title = BoxArt.Title(Path.GetFileNameWithoutExtension(targetExe));

            long sizeBytes = 0;
            try
            {
                string gameDir = Path.GetDirectoryName(targetExe);
                if (Directory.Exists(gameDir))
                {
                    foreach (string f in Directory.GetFiles(gameDir, "*", SearchOption.TopDirectoryOnly))
                        try { sizeBytes += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }

            installedPcGames.RemoveAll(x => String.Equals(x.Name, title, StringComparison.OrdinalIgnoreCase));
            installedPcGames.Add(new Game
            {
                Key = "pc_manual:" + title.ToLowerInvariant(),
                Name = title,
                Platform = "PC",
                Family = "PC",
                Bytes = sizeBytes,
                DirectLaunch = targetExe,
                Launch = new List<FileEntry> { new FileEntry { Rel = targetExe, Bytes = sizeBytes } }
            });
            SaveInstalledPcGames();
            Refill();
            status.Text = "Added installed PC game: " + title;
            StartArt();
        }
    }

    void StartScanInstalledPc()
    {
        SetBusy(true);
        status.Text = "Scanning PC for installed Steam, Epic, Xbox & local games...";
        var w = new BackgroundWorker();
        w.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            e.Result = Library.ScanInstalledPcGames();
        };
        w.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            SetBusy(false);
            if (e.Error != null)
            {
                status.Text = "PC game scan failed.";
                return;
            }
            installedPcGames = (List<Game>)e.Result;
            SaveInstalledPcGames();
            Refill();
            status.Text = "Found " + installedPcGames.Count + " installed PC games.";
            StartArt();
        };
        w.RunWorkerAsync();
    }

    void StartScan(string target)
    {
        bool cloud = target.StartsWith("mega:", StringComparison.OrdinalIgnoreCase);
        SetBusy(true);
        status.Text = cloud
            ? "Listing MEGA cloud " + target.Substring(5) + " (no download)..."
            : "Scanning " + target + " ...";
        var worker = new BackgroundWorker();
        worker.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            if (cloud)
                e.Result = Library.ScanMegaCloud(target.Substring(5));
            else
                e.Result = Library.Scan(target);
        };
        worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            SetBusy(false);
            if (e.Error != null) { status.Text = "Scan failed: " + e.Error.GetBaseException().Message; return; }
            root = target;
            files = (List<FileEntry>)e.Result;
            scannedAt = DateTime.Now.ToString("g");
            grid.ClearCovers();
            Refill();
            try { SaveLibrary(); }
            catch (Exception ex) { MessageBox.Show(this, "Scanned, but could not save: " + ex.Message, Text); }
            StartArt();
        };
        worker.RunWorkerAsync();
    }

    void SetBusy(bool busy) { miScan.Enabled = miFolder.Enabled = miArt.Enabled = !busy; }

    void EnsureSgdbKey()
    {
        if (!String.IsNullOrEmpty(BoxArt.LoadSgdbKey())) return;
        using (var input = new Form())
        {
            input.Text = "SteamGridDB API key";
            input.FormBorderStyle = FormBorderStyle.FixedDialog;
            input.StartPosition = FormStartPosition.CenterParent;
            input.ClientSize = new Size(520, 150);
            input.MaximizeBox = false;
            input.MinimizeBox = false;
            var label = new Label
            {
                Left = 12, Top = 12, Width = 490, Height = 50,
                Text = "Optional but recommended. Get a free key at steamgriddb.com → Preferences → API, then paste it here. Leave blank to skip (Libretro / Steam / Google only)."
            };
            var box = new TextBox { Left = 12, Top = 70, Width = 490 };
            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, Left = 320, Top = 110, Width = 90 };
            var skip = new Button { Text = "Skip", DialogResult = DialogResult.Cancel, Left = 420, Top = 110, Width = 90 };
            input.Controls.AddRange(new Control[] { label, box, ok, skip });
            input.AcceptButton = ok;
            input.CancelButton = skip;
            if (input.ShowDialog(this) == DialogResult.OK && box.Text.Trim().Length > 0)
                BoxArt.SaveSgdbKey(box.Text.Trim());
        }
    }

    void StartArt()
    {
        EnsureSgdbKey();
        var wanted = games.Where(g => g.Art == null).ToList();
        if (wanted.Count == 0) { status.Text = games.Count + " games. No box art is missing."; return; }
        SetBusy(true);
        string covers = Stored("covers"), lastError = "";
        int found = 0, errors = 0;
        var worker = new BackgroundWorker { WorkerReportsProgress = true };
        worker.DoWork += delegate
        {
            int streak = 0;
            for (int i = 0; i < wanted.Count && streak < 5; i++)
            {
                Game g = wanted[i];
                string saved = null;
                worker.ReportProgress(0, "Box art " + (i + 1) + " of " + wanted.Count + ": " + g.Name);
                try
                {
                    string target = BoxArt.CachePath(covers, g);
                    if (BoxArt.Fetch(g, target)) { saved = target; found++; }
                    streak = 0;
                }
                catch (Exception ex) { errors++; streak++; lastError = ex.Message; }
                if (saved != null) worker.ReportProgress(1, new[] { g.Key, saved });
            }
        };
        worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
        {
            if (e.ProgressPercentage == 0) { status.Text = (string)e.UserState; return; }
            var pair = (string[])e.UserState;
            Game g = games.FirstOrDefault(x => x.Key == pair[0]);
            if (g != null) { g.Art = pair[1]; grid.Invalidate(); homePanel.RefreshRows(); }
        };
        worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            SetBusy(false);
            status.Text = "Box art: added " + found + " of " + wanted.Count + " missing." + (errors > 0 ? "  " + errors + " errors, last one: " + lastError : "");
        };
        worker.RunWorkerAsync();
    }

    void Refill()
    {
        var built = Library.Build(files);
        var existingPcNames = new HashSet<string>(built.Where(g => Emulators.IsPc(g.Platform)).Select(g => g.Name), StringComparer.OrdinalIgnoreCase);
        foreach (Game pcg in installedPcGames)
        {
            if (!existingPcNames.Contains(pcg.Name))
                built.Add(pcg);
        }
        games = built.Where(g => !hiddenKeys.Contains(HiddenKeyOf(g))).ToList();
        foreach (Game g in games)
        {
            string famOverride;
            if (!String.IsNullOrEmpty(g.Platform) && platformFamilyOverrides.TryGetValue(g.Platform, out famOverride))
                g.Family = famOverride;
            string saved = BoxArt.CachePath(Stored("covers"), g);
            if (g.Art == null && File.Exists(saved)) g.Art = saved;
        }
        grid.Root = root;
        grid.ArtPool = games;
        grid.Selected = null;
        homePanel.Root = root;
        homePanel.Selected = null;
        feedsView = false;
        netflixHome = true;
        systemsHome = false;
        view = "__home__";
        status.Text = root.Length == 0
            ? "Press Scan library and choose your games folder."
            : games.Count + " games  |  " + root + "  |  last scan " + scannedAt;
        Sidebar();
        Filter();
    }

    bool InView(Game g, string v)
    {
        if (v == "All games") return true;
        if (v.StartsWith("status:", StringComparison.Ordinal))
            return String.Equals(PlayStats.Get(g).Status, v.Substring(7), StringComparison.OrdinalIgnoreCase);
        if (v.StartsWith("col:", StringComparison.Ordinal))
        {
            HashSet<string> set;
            return collections.TryGetValue(v.Substring(4), out set) && set.Contains(HiddenKeyOf(g));
        }
        if (v.StartsWith("family:", StringComparison.Ordinal))
            return String.Equals(g.Family, v.Substring(7), StringComparison.OrdinalIgnoreCase);
        return String.Equals(g.Platform, v, StringComparison.OrdinalIgnoreCase);
    }

    void Sidebar()
    {
        filling = true;
        views.Clear();
        side.Items.Clear();

        views.Add("__home__");
        side.Items.Add("  Home");
        views.Add("All games");
        side.Items.Add("  All games  (" + games.Count + ")");

        // System family icons (Nintendo, Sega, Sony, PC, ...)
        var familyOrder = new[] { "Nintendo", "Super Nintendo", "Sega", "Sony", "Xbox", "PC", "Atari", "NEC", "SNK", "Other" };
        var present = games.Select(g => g.Family ?? "Other").Distinct().ToList();
        foreach (string fam in familyOrder.Where(f => present.Contains(f)).Concat(present.Where(f => !familyOrder.Contains(f)).OrderBy(f => f)))
        {
            string key = "family:" + fam;
            views.Add(key);
            int n = games.Count(g => InView(g, key));
            side.Items.Add("  ▸ " + fam + "  (" + n + ")");
        }



        foreach (string stName in new[] { "Playing", "Completed", "100%", "Backlog" })
        {
            int stCount = games.Count(g => String.Equals(PlayStats.Get(g).Status, stName, StringComparison.OrdinalIgnoreCase));
            if (stCount == 0) continue;
            string sk = "status:" + stName;
            views.Add(sk);
            side.Items.Add("  ★ " + stName + "  (" + stCount + ")");
        }

        foreach (var kv in collections.OrderBy(k => k.Key))
        {
            int cnt = games.Count(g => kv.Value.Contains(HiddenKeyOf(g)));
            if (cnt == 0) continue;
            string ck = "col:" + kv.Key;
            views.Add(ck);
            side.Items.Add("  📁 " + kv.Key + "  (" + cnt + ")");
        }

        if (!views.Contains(view) || view == "__sep__") view = netflixHome ? "__home__" : "All games";
        int idx = views.IndexOf(view);
        side.SelectedIndex = idx >= 0 ? idx : 0;
        filling = false;
    }

    void UpdateNavHighlights()
    {
        bool isHome = !feedsView && netflixHome;
        bool isAll = !feedsView && !netflixHome && !systemsHome && view == "All games";
        bool isSys = !feedsView && !netflixHome && systemsHome;
        bool isFeeds = feedsView;
        miHome.ForeColor = isHome ? Accent : Fore;
        miAll.ForeColor = isAll ? Accent : Fore;
        miSystems.ForeColor = isSys ? Accent : Fore;
        miFeeds.ForeColor = isFeeds ? Accent : Fore;
    }

    void Filter() { Filter(false); }

    void Filter(bool keepScroll)
    {
        UpdateNavHighlights();
        if (feedsView) return;
        feedsPanel.Visible = false;
        if (netflixHome)
        {
            grid.Visible = false;
            homePanel.Visible = true;
            homePanel.Root = root;
            homePanel.ShowLibrary(games);
            return;
        }
        homePanel.Visible = false;
        grid.Visible = true;

        if (systemsHome)
        {
            // Build one tile per system (platform). Click opens that system's games.
            string q = search.Text ?? "";
            var systems = games
                .GroupBy(g => g.Platform ?? "Other")
                .Select(grp =>
                {
                    long total = 0;
                    foreach (var g in grp) total += g.Bytes;
                    return new Game
                    {
                        Key = "sys:" + grp.Key,
                        Name = grp.Key,
                        Platform = grp.First().Family ?? Library.FamilyOf(grp.Key),
                        Family = grp.First().Family ?? Library.FamilyOf(grp.Key),
                        Bytes = total,
                        // Encode game count in Launch.Count for display helpers if needed
                        Launch = grp.Take(1).SelectMany(g => g.Launch).Take(1).ToList()
                    };
                })
                .Where(s => s.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                         || s.Family.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .OrderBy(s => s.Family).ThenBy(s => s.Name)
                .ToList();

            // Stash game counts in a stable way: use negative Bytes marker? Better: store count via Name suffix in display only.
            // Put count into Key metadata — TileGrid shows Bytes as size. For systems, show count via a custom approach:
            // Encode count in Bytes high bits is bad. Instead append to Platform field as "Family|count".
            foreach (var s in systems)
            {
                int count = games.Count(g => String.Equals(g.Platform, s.Name, StringComparison.OrdinalIgnoreCase));
                s.Platform = (s.Family ?? "") + " · " + count + (count == 1 ? " game" : " games");
            }

            grid.EmptyText = games.Count == 0
                ? "Your library is empty. Press Scan library."
                : "No systems match the search.";
            grid.Show(systems);
            return;
        }

        var list = games.Where(g => InView(g, view) && g.Name.IndexOf(search.Text, StringComparison.CurrentCultureIgnoreCase) >= 0).OrderBy(g => g.Name);
        if (sort.SelectedIndex == 1) list = list.OrderByDescending(g => g.Bytes);
        grid.EmptyText = games.Count == 0 ? "Your library is empty. Press Scan library." : "Nothing here yet. Click Systems to go back.";
        grid.Show(list.ToList(), keepScroll);
    }

    static string DownloadTextWithFallback(params string[] urls)
    {
        Exception lastErr = null;
        foreach (string u in urls)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(u);
                req.UserAgent = "SWBLauncher/1.0";
                req.Timeout = 15000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (var resp = req.GetResponse())
                using (var s = resp.GetResponseStream())
                using (var r = new StreamReader(s, Encoding.UTF8))
                    return r.ReadToEnd();
            }
            catch (Exception ex) { lastErr = ex; }
        }
        throw lastErr ?? new IOException("Could not reach GitHub.");
    }

    void CheckForAppUpdate()
    {
        miUpdate.Enabled = false;
        status.Text = "Checking GitHub (cainn8221/launch) for SWB Launcher updates...";

        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string localCs = Path.Combine(baseDir, "GameLibrary.cs");

        var worker = new BackgroundWorker();
        worker.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            string remoteCode = DownloadTextWithFallback(
                "https://raw.githubusercontent.com/cainn8221/launch/main/gamelibrary.cs",
                "https://raw.githubusercontent.com/cainn8221/launch/main/GameLibrary.cs",
                "https://raw.githubusercontent.com/cainn8221/launch/master/gamelibrary.cs"
            );
            e.Result = remoteCode;
        };
        worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            miUpdate.Enabled = true;
            if (e.Error != null)
            {
                status.Text = "Update check failed.";
                MessageBox.Show(this,
                    "Could not check GitHub (cainn8221/launch) for updates:\n\n" + e.Error.GetBaseException().Message +
                    "\n\nMake sure GameLibrary.cs is uploaded to the root of your public repo.",
                    "SWB Launcher Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string remoteCode = (string)e.Result;
            if (String.IsNullOrWhiteSpace(remoteCode) || remoteCode.IndexOf("class MainForm", StringComparison.Ordinal) < 0)
            {
                MessageBox.Show(this, "Downloaded file from GitHub does not look like a valid GameLibrary.cs.", "SWB Launcher Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (File.Exists(localCs))
            {
                string current = File.ReadAllText(localCs, Encoding.UTF8);
                if (String.Equals(current.Replace("\r\n", "\n"), remoteCode.Replace("\r\n", "\n"), StringComparison.Ordinal))
                {
                    status.Text = "SWB Launcher is up to date.";
                    MessageBox.Show(this, "You already have the latest version from cainn8221/launch!", "SWB Launcher Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }

            var ans = MessageBox.Show(this,
                "A newer GameLibrary.cs is available on GitHub (cainn8221/launch).\n\nDownload, compile, and restart SWB Launcher now?",
                "Update Available", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ans != DialogResult.Yes) { status.Text = "Update canceled."; return; }

            try
            {
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string csc = Path.Combine(winDir, @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
                if (!File.Exists(csc)) csc = Path.Combine(winDir, @"Microsoft.NET\Framework\v4.0.30319\csc.exe");
                if (!File.Exists(csc)) throw new FileNotFoundException("Could not find .NET csc.exe compiler.");

                if (File.Exists(localCs)) File.Copy(localCs, localCs + ".bak", true);
                File.WriteAllText(localCs, remoteCode, Encoding.UTF8);

                string curExe = Application.ExecutablePath;
                string newExe = Path.Combine(baseDir, "SWBLauncher.new.exe");
                if (File.Exists(newExe)) File.Delete(newExe);

                var psi = new ProcessStartInfo
                {
                    FileName = csc,
                    Arguments = "/nologo /target:winexe /out:\"" + newExe + "\" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll \"" + localCs + "\"",
                    WorkingDirectory = baseDir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    string outTxt = p.StandardOutput.ReadToEnd() + "\n" + p.StandardError.ReadToEnd();
                    p.WaitForExit(60000);
                    if (p.ExitCode != 0 || !File.Exists(newExe))
                        throw new IOException("Compile failed:\n" + outTxt.Trim());
                }

                string bat = Path.Combine(Path.GetTempPath(), "swb_update_" + Guid.NewGuid().ToString("N") + ".bat");
                string script =
                    "@echo off\r\n" +
                    "timeout /t 1 /nobreak >nul\r\n" +
                    "move /y \"" + newExe + "\" \"" + curExe + "\" >nul\r\n" +
                    "start \"\" \"" + curExe + "\"\r\n" +
                    "del \"%~f0\"\r\n";
                File.WriteAllText(bat, script, Encoding.ASCII);

                Process.Start(new ProcessStartInfo { FileName = bat, UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                Application.Exit();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Update failed:\n\n" + ex.Message, "SWB Launcher Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        worker.RunWorkerAsync();
    }

    void CheckEmulatorUpdates()
    {
        status.Text = "Checking emulator updates (Mesen, Snes9x, BlastEm)...";
        var worker = new BackgroundWorker();
        worker.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            string mesenUrl;
            string mesenTag = Emulators.GetLatestGitHubTag("nesdev-org/MesenCE", out mesenUrl, "_Windows.zip");
            string snesUrl;
            string snesTag = Emulators.GetLatestGitHubTag("snes9xgit/snes9x", out snesUrl, "win32-x64.zip");
            e.Result = new[] { mesenTag ?? "", mesenUrl ?? "", snesTag ?? "", snesUrl ?? "" };
        };
        worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            if (e.Error != null)
            {
                MessageBox.Show(this, "Could not check emulator updates:\n" + e.Error.GetBaseException().Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var res = (string[])e.Result;
            string mesenTag = res[0], snesTag = res[2];
            string curMesen = String.IsNullOrEmpty(Emulators.MesenVersion) ? (File.Exists(Emulators.MesenExePath) ? "Installed" : "Not installed") : Emulators.MesenVersion;
            bool mesenUpdate = !String.IsNullOrEmpty(mesenTag) && !String.Equals(curMesen, mesenTag, StringComparison.OrdinalIgnoreCase);

            string summary =
                "Mesen (NES): " + curMesen + (String.IsNullOrEmpty(mesenTag) ? "" : ("  →  Latest: " + mesenTag)) + "\n" +
                "Snes9x (SNES): Bundled" + (String.IsNullOrEmpty(snesTag) ? "" : ("  →  Latest GitHub: " + snesTag)) + "\n" +
                "BlastEm (Genesis/MD): Bundled";

            if (mesenUpdate)
            {
                var ans = MessageBox.Show(this, summary + "\n\nDownload and install Mesen " + mesenTag + " now?", "Emulator Updates", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (ans == DialogResult.Yes)
                {
                    Emulators.MesenInitDone = false;
                    EnsureMesenOnFirstRun();
                }
            }
            else
            {
                MessageBox.Show(this, summary + "\n\nMesen is up to date.", "Emulator Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            status.Text = "Emulator update check complete.";
        };
        worker.RunWorkerAsync();
    }

    void EditEmulators()
    {
        using (var f = new Form())
        {
            f.Text = "Emulators & API Keys — SWB Launcher";
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.ClientSize = new Size(560, 278);
            f.MaximizeBox = false;
            f.MinimizeBox = false;
            f.BackColor = Back;
            f.ForeColor = Fore;
            f.Font = Font;

            var l1 = new Label { Left = 12, Top = 14, Width = 530, Text = "RetroArch.exe path (used for most ROMs):" };
            var t1 = new TextBox { Left = 12, Top = 36, Width = 440, BackColor = Raised, ForeColor = Fore, Text = Emulators.RetroArchPath ?? "" };
            var b1 = MakeButton("...", 80); b1.Left = 460; b1.Top = 34;

            var l2 = new Label { Left = 12, Top = 70, Width = 530, Text = "Cores folder (usually RetroArch\\cores):" };
            var t2 = new TextBox { Left = 12, Top = 92, Width = 440, BackColor = Raised, ForeColor = Fore, Text = Emulators.CoresPath ?? "" };
            var b2 = MakeButton("...", 80); b2.Left = 460; b2.Top = 90;

            string currentKey = BoxArt.LoadSgdbKey() ?? "";
            bool hasKey = !String.IsNullOrEmpty(currentKey);
            var l3 = new Label
            {
                Left = 12, Top = 128, Width = 530,
                ForeColor = hasKey ? Accent : Color.FromArgb(255, 184, 0),
                Text = "SteamGridDB API Key (" + (hasKey ? "Saved — ready for box art" : "Missing — get free key at steamgriddb.com → Preferences → API") + "):"
            };
            var t3 = new TextBox { Left = 12, Top = 150, Width = 528, BackColor = Raised, ForeColor = Fore, Text = currentKey };

            string biosDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators", "DuckStation", "bios");
            bool hasPs1Bios = Directory.Exists(biosDir) && Directory.GetFiles(biosDir, "*.bin").Length > 0;
            var hint = new Label
            {
                Left = 12, Top = 184, Width = 380, Height = 36,
                ForeColor = hasPs1Bios ? Accent : Color.FromArgb(255, 184, 0),
                Text = "PS1 BIOS (DuckStation): " + (hasPs1Bios ? "✓ Found" : "Missing (.bin needed for PS1)")
            };
            var biosBtn = MakeButton("Add PS1 BIOS...", 138);
            biosBtn.Left = 402; biosBtn.Top = 184;
            biosBtn.Click += delegate
            {
                using (var bd = new OpenFileDialog { Filter = "PS1 BIOS (*.bin)|*.bin|All Files|*.*", Title = "Select PlayStation BIOS (.bin)" })
                {
                    if (bd.ShowDialog(f) == DialogResult.OK)
                    {
                        Directory.CreateDirectory(biosDir);
                        File.Copy(bd.FileName, Path.Combine(biosDir, Path.GetFileName(bd.FileName)), true);
                        hint.ForeColor = Accent;
                        hint.Text = "PS1 BIOS (DuckStation): ✓ Added " + Path.GetFileName(bd.FileName);
                    }
                }
            };
            var updEmuBtn = MakeButton("Check Emulator Updates", 170); updEmuBtn.Left = 12; updEmuBtn.Top = 232;
            updEmuBtn.Click += delegate { CheckEmulatorUpdates(); };
            var dlPackBtn = MakeButton("Install / Repair Emulators", 164); dlPackBtn.Left = 188; dlPackBtn.Top = 232;
            dlPackBtn.Click += delegate
            {
                Emulators.EmuPackInitDone = false;
                EnsureEmulatorPackOnFirstRun();
            };
            var ok = MakeButton("Save", 90); ok.DialogResult = DialogResult.OK; ok.Left = 360; ok.Top = 232;
            var cancel = MakeButton("Cancel", 90); cancel.DialogResult = DialogResult.Cancel; cancel.Left = 460; cancel.Top = 232;

            b1.Click += delegate
            {
                using (var d = new OpenFileDialog { Filter = "RetroArch|retroarch.exe|Executables|*.exe", FileName = "retroarch.exe" })
                    if (d.ShowDialog(f) == DialogResult.OK)
                    {
                        t1.Text = d.FileName;
                        string cores = Path.Combine(Path.GetDirectoryName(d.FileName), "cores");
                        if (Directory.Exists(cores)) t2.Text = cores;
                    }
            };
            b2.Click += delegate
            {
                using (var d = new FolderBrowserDialog())
                    if (d.ShowDialog(f) == DialogResult.OK) t2.Text = d.SelectedPath;
            };
            f.Controls.AddRange(new Control[] { l1, t1, b1, l2, t2, b2, l3, t3, hint, biosBtn, updEmuBtn, dlPackBtn, ok, cancel });
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                Emulators.RetroArchPath = t1.Text.Trim();
                Emulators.CoresPath = t2.Text.Trim();
                Emulators.Save();
                BoxArt.SaveSgdbKey(t3.Text.Trim());
                status.Text = String.IsNullOrEmpty(t3.Text.Trim())
                    ? "Emulator settings saved (SteamGridDB API key is still empty)."
                    : "Emulator settings and SteamGridDB API key saved.";
            }
        }
    }

    void ShowGameDetails(Game g)
    {
        if (g == null) return;
        PlayRecord stats = PlayStats.Get(g);

        Color nucBg = Color.FromArgb(11, 14, 12);
        Color nucPanel = Color.FromArgb(18, 24, 20);
        Color nucGreen = Color.FromArgb(57, 255, 20);
        Color nucAmber = Color.FromArgb(255, 184, 0);
        Color nucText = Color.FromArgb(217, 239, 224);
        Color nucMuted = Color.FromArgb(134, 179, 146);

        using (var dlg = new Form())
        {
            dlg.Text = g.Name + " — SWB ARCADE";
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.ClientSize = new Size(840, 560);
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.BackColor = nucBg;
            dlg.ForeColor = nucText;
            dlg.Font = Font;

            // Left column: Cover art + Dark Nuclear metadata card
            var artBox = new PictureBox
            {
                Left = 20, Top = 20, Width = 220, Height = 310,
                BackColor = nucPanel, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle
            };
            Image cover = CoverCache.Get(root, g, 220, 310, 0);
            if (cover != null) artBox.Image = cover;

            var metaPanel = new Panel
            {
                Left = 20, Top = 342, Width = 220, Height = 198,
                BackColor = nucPanel
            };
            metaPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Color.FromArgb(40, 80, 48), 1))
                    e.Graphics.DrawRectangle(p, 0, 0, metaPanel.Width - 1, metaPanel.Height - 1);
            };
            var metaLabel = new Label
            {
                Left = 10, Top = 10, Width = 200, Height = 178,
                Font = new Font("Consolas", 8.5f),
                ForeColor = nucMuted,
                Text = "PLATFORM: " + (g.Platform ?? "Unknown") + "\n" +
                       "SIZE: " + CoverCache.HumanSize(g.Bytes) + "\n\n" +
                       "RELEASE DATE:\nLoading...\n\n" +
                       "DEVELOPER:\nLoading...\n\n" +
                       "GENRES:\nLoading..."
            };
            metaPanel.Controls.Add(metaLabel);

            // Right column: Title + Arcade Play Bar + Reviews + About This Game
            var titleLbl = new Label
            {
                Left = 260, Top = 18, Width = 560, Height = 38,
                Font = new Font("Consolas", 17.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Text = g.Name
            };

            ComboBox discPicker = null;
            if (g.Launch != null && g.Launch.Count > 1)
            {
                discPicker = new ComboBox
                {
                    Left = 260, Top = 56, Width = 560,
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    BackColor = nucPanel, ForeColor = nucText,
                    Font = new Font("Consolas", 9f)
                };
                foreach (var fe in g.Launch)
                    discPicker.Items.Add(Path.GetFileName(fe.Rel));
                discPicker.SelectedIndex = 0;
                dlg.Controls.Add(discPicker);
            }

            var playBar = new Panel
            {
                Left = 260, Top = discPicker != null ? 86 : 64, Width = 560, Height = 62,
                BackColor = nucPanel
            };
            playBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Color.FromArgb(46, 95, 52), 1))
                    e.Graphics.DrawRectangle(p, 0, 0, playBar.Width - 1, playBar.Height - 1);
            };

            // Arcade-style bevelled PRESS START button
            bool playHover = false;
            var playBtn = new Button
            {
                Text = "",
                Left = 10, Top = 10, Width = 178, Height = 42,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(24, 130, 18),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            playBtn.FlatAppearance.BorderSize = 0;
            playBtn.MouseEnter += delegate { playHover = true; playBtn.Invalidate(); };
            playBtn.MouseLeave += delegate { playHover = false; playBtn.Invalidate(); };
            playBtn.Paint += delegate(object s, PaintEventArgs e)
            {
                var r = playBtn.ClientRectangle;
                Color topC = playHover ? Color.FromArgb(80, 255, 45) : Color.FromArgb(48, 210, 28);
                Color botC = playHover ? Color.FromArgb(24, 145, 16) : Color.FromArgb(16, 98, 12);
                using (var br = new LinearGradientBrush(r, topC, botC, 90f))
                    e.Graphics.FillRectangle(br, r);
                using (var hi = new Pen(Color.FromArgb(190, 255, 180), 2))
                {
                    e.Graphics.DrawLine(hi, 1, 1, r.Width - 2, 1);
                    e.Graphics.DrawLine(hi, 1, 1, 1, r.Height - 2);
                }
                using (var sh = new Pen(Color.FromArgb(10, 50, 8), 2))
                {
                    e.Graphics.DrawLine(sh, 1, r.Height - 2, r.Width - 2, r.Height - 2);
                    e.Graphics.DrawLine(sh, r.Width - 2, 1, r.Width - 2, r.Height - 2);
                }
                using (var outer = new Pen(nucGreen, 1))
                    e.Graphics.DrawRectangle(outer, 0, 0, r.Width - 1, r.Height - 1);
                using (var bf = new Font("Consolas", 11.5f, FontStyle.Bold))
                    TextRenderer.DrawText(e.Graphics, "▶  PRESS START", bf, r, Color.FromArgb(8, 16, 8), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            playBtn.Click += delegate
            {
                if (discPicker != null && discPicker.SelectedIndex > 0 && discPicker.SelectedIndex < g.Launch.Count)
                {
                    var chosen = g.Launch[discPicker.SelectedIndex];
                    g.Launch.RemoveAt(discPicker.SelectedIndex);
                    g.Launch.Insert(0, chosen);
                }
                dlg.Close();
                grid.Selected = g;
                Play();
            };

            var playedLbl = new Label
            {
                Left = 200, Top = 11, Width = 256, Height = 40,
                Font = new Font("Consolas", 9f, FontStyle.Bold),
                ForeColor = nucAmber,
                Text = "TIME PLAYED: " + PlayStats.FormatMinutes(stats.Minutes) + "\n" +
                       "LAST PLAYED: " + (String.IsNullOrEmpty(stats.LastPlayed) ? "Never" : stats.LastPlayed)
            };

            var closeBtn = new Button
            {
                Text = "EXIT",
                Left = 468, Top = 14, Width = 80, Height = 34,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(26, 36, 28),
                ForeColor = nucText,
                Font = new Font("Consolas", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            closeBtn.FlatAppearance.BorderColor = Color.FromArgb(56, 88, 62);
            closeBtn.Click += delegate { dlg.Close(); };

            playBar.Controls.AddRange(new Control[] { playBtn, playedLbl, closeBtn });

            var revHead = new Label
            {
                Left = 260, Top = 136, Width = 560, Height = 20,
                Font = new Font("Consolas", 9.5f, FontStyle.Bold),
                ForeColor = nucGreen,
                Text = "USER REVIEWS & RECEPTION"
            };
            var revBox = new TextBox
            {
                Left = 260, Top = 158, Width = 560, Height = 70,
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                BackColor = nucPanel,
                ForeColor = nucAmber,
                Font = new Font("Consolas", 9.5f, FontStyle.Bold),
                BorderStyle = BorderStyle.FixedSingle,
                Text = "Loading reviews..."
            };

            var sumHead = new Label
            {
                Left = 260, Top = 238, Width = 560, Height = 20,
                Font = new Font("Consolas", 9.5f, FontStyle.Bold),
                ForeColor = nucGreen,
                Text = "ABOUT THIS GAME"
            };
            var sumBox = new TextBox
            {
                Left = 260, Top = 260, Width = 560, Height = 178,
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                BackColor = nucPanel,
                ForeColor = nucText,
                Font = new Font("Segoe UI", 9.5f),
                BorderStyle = BorderStyle.FixedSingle,
                Text = "Loading game description..."
            };

            var statusHead = new Label
            {
                Left = 260, Top = 446, Width = 140, Height = 20,
                Font = new Font("Consolas", 9f, FontStyle.Bold),
                ForeColor = nucGreen,
                Text = "STATUS & NOTES"
            };
            var statusDrop = new ComboBox
            {
                Left = 406, Top = 443, Width = 150,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = nucPanel, ForeColor = nucAmber,
                Font = new Font("Consolas", 9f, FontStyle.Bold)
            };
            statusDrop.Items.AddRange(new object[] { "(None)", "Playing", "Completed", "100%", "Backlog" });
            int sIdx = statusDrop.Items.IndexOf(String.IsNullOrEmpty(stats.Status) ? "(None)" : stats.Status);
            statusDrop.SelectedIndex = sIdx >= 0 ? sIdx : 0;

            var notesBox = new TextBox
            {
                Left = 260, Top = 472, Width = 560, Height = 68,
                Multiline = true, ScrollBars = ScrollBars.Vertical,
                BackColor = nucPanel, ForeColor = nucText,
                Font = new Font("Segoe UI", 9f),
                BorderStyle = BorderStyle.FixedSingle,
                Text = stats.Notes ?? ""
            };
            dlg.FormClosing += delegate
            {
                string stVal = statusDrop.SelectedIndex <= 0 ? "" : Convert.ToString(statusDrop.SelectedItem);
                PlayStats.SetStatusAndNotes(g, stVal, notesBox.Text);
            };

            dlg.Controls.AddRange(new Control[] { artBox, metaPanel, titleLbl, playBar, revHead, revBox, sumHead, sumBox, statusHead, statusDrop, notesBox });
            dlg.CancelButton = closeBtn;

            var worker = new BackgroundWorker();
            worker.DoWork += delegate(object s, DoWorkEventArgs e)
            {
                e.Result = GameInfoFetcher.Get(g);
            };
            worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                if (dlg.IsDisposed) return;
                if (e.Error != null)
                {
                    sumBox.Text = "Could not fetch summary.";
                    revBox.Text = "Could not fetch reviews.";
                    return;
                }
                var info = (GameMetadata)e.Result;
                sumBox.Text = info.Summary;
                revBox.Text = info.Reviews;
                metaLabel.Text =
                    "PLATFORM: " + (g.Platform ?? "Unknown") + "\n" +
                    "SIZE: " + CoverCache.HumanSize(g.Bytes) + "\n\n" +
                    "RELEASE DATE:\n" + (String.IsNullOrEmpty(info.ReleaseDate) ? "Unknown" : info.ReleaseDate) + "\n\n" +
                    "DEVELOPER:\n" + (String.IsNullOrEmpty(info.Developer) ? "Unknown" : info.Developer) + "\n\n" +
                    "GENRES:\n" + (String.IsNullOrEmpty(info.Genres) ? "General" : info.Genres);
            };
            ushort dlgPrevBtns = 0;
            var dlgPadTimer = new System.Windows.Forms.Timer { Interval = 70 };
            dlgPadTimer.Tick += delegate
            {
                if (Form.ActiveForm != dlg) return;
                XboxController.XInputState dst;
                if (!XboxController.TryGetState(out dst)) return;
                ushort b = dst.Gamepad.wButtons;
                ushort pr = (ushort)(b & ~dlgPrevBtns);
                dlgPrevBtns = b;
                if ((pr & XboxController.BTN_A) != 0) { dlgPadTimer.Stop(); playBtn.PerformClick(); }
                else if ((pr & XboxController.BTN_B) != 0) { dlgPadTimer.Stop(); dlg.Close(); }
            };
            dlg.FormClosed += delegate { dlgPadTimer.Stop(); dlgPadTimer.Dispose(); };
            dlg.Shown += delegate { worker.RunWorkerAsync(); dlgPadTimer.Start(); };
            dlg.ShowDialog(this);
        }
    }

    void InstallPcGameFromMega(Game g)
    {
        if (g == null || g.Launch == null || g.Launch.Count == 0) return;
        string cfgPath = Stored("pc_install_dir.txt");
        string defaultRoot = "";
        try { if (File.Exists(cfgPath)) defaultRoot = File.ReadAllText(cfgPath, Encoding.UTF8).Trim(); } catch { }
        if (String.IsNullOrEmpty(defaultRoot) || !Directory.Exists(defaultRoot))
            defaultRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games");

        string targetRoot;
        using (var d = new FolderBrowserDialog())
        {
            d.Description = "Choose target PC install folder (setup files will download here, run, and auto-clean)";
            if (Directory.Exists(defaultRoot)) d.SelectedPath = defaultRoot;
            if (d.ShowDialog(this) != DialogResult.OK) return;
            targetRoot = d.SelectedPath;
        }
        try { Directory.CreateDirectory(store); File.WriteAllText(cfgPath, targetRoot, Encoding.UTF8); } catch { }

        string safeName = Regex.Replace(g.Name ?? "PCGame", "[^A-Za-z0-9_ -]", "").Trim();
        if (safeName.Length == 0) safeName = "PCGame";
        string stagingDir = Path.Combine(targetRoot, "_setup_temp_" + safeName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));

        string baseRemote = root.Substring(5).TrimEnd('/');
        string rel = g.Launch[0].Rel.Replace('\\', '/').TrimStart('/');
        int lastSlash = rel.LastIndexOf('/');
        string remoteTarget = lastSlash >= 0 ? (baseRemote + "/" + rel.Substring(0, lastSlash)) : (baseRemote + "/" + rel);

        Exception dlError = null;
        bool canceled = false;

        using (var dlg = new Form())
        {
            dlg.Text = "Installing PC Game — " + g.Name;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.ClientSize = new Size(460, 130);
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.ControlBox = false;
            dlg.BackColor = Back;
            dlg.ForeColor = Fore;
            dlg.Font = Font;

            var lbl = new Label
            {
                Left = 16, Top = 16, Width = 428, Height = 22,
                Font = new Font("Consolas", 10f, FontStyle.Bold),
                ForeColor = Accent,
                Text = "Downloading setup files for " + g.Name + "..."
            };
            var bar = new ProgressBar { Left = 16, Top = 44, Width = 428, Height = 18, Minimum = 0, Maximum = 100, Style = g.Bytes > 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee };
            var detail = new Label { Left = 16, Top = 70, Width = 330, Height = 20, ForeColor = Color.FromArgb(150, 185, 160), Text = "Connecting to MEGA..." };
            var cancelBtn = MakeButton("Cancel", 90);
            cancelBtn.Left = 354; cancelBtn.Top = 86;
            cancelBtn.Click += delegate { canceled = true; dlg.Close(); };
            dlg.Controls.AddRange(new Control[] { lbl, bar, detail, cancelBtn });

            var worker = new BackgroundWorker { WorkerReportsProgress = true };
            worker.DoWork += delegate
            {
                Library.DownloadFromMega(remoteTarget, stagingDir, g.Bytes,
                    delegate(int pct, string txt) { worker.ReportProgress(pct, txt); },
                    delegate { return canceled; });
            };
            worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
            {
                if (g.Bytes > 0 || e.ProgressPercentage > 0)
                {
                    bar.Style = ProgressBarStyle.Continuous;
                    bar.Value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
                }
                if (e.UserState is string) detail.Text = (string)e.UserState;
            };
            worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                if (e.Error != null) dlError = e.Error.GetBaseException();
                if (!dlg.IsDisposed) dlg.Close();
            };
            dlg.Shown += delegate { worker.RunWorkerAsync(); };
            dlg.ShowDialog(this);
        }

        if (canceled || dlError != null)
        {
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
            if (dlError != null)
                MessageBox.Show(this, "Could not download setup files:\n\n" + dlError.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // Extract any archives in stagingDir
        try
        {
            foreach (string arch in Directory.GetFiles(stagingDir, "*.*", SearchOption.AllDirectories)
                .Where(f => Regex.IsMatch(Path.GetExtension(f), @"^\.(zip|7z|rar)$", RegexOptions.IgnoreCase)).ToList())
            {
                if (Emulators.TryExtractAnyArchive(arch, Path.GetDirectoryName(arch)))
                    try { File.Delete(arch); } catch { }
            }
        }
        catch { }

        var exes = Directory.GetFiles(stagingDir, "*.exe", SearchOption.AllDirectories).ToList();
        string setupExe = exes.FirstOrDefault(x => Path.GetFileName(x).StartsWith("setup", StringComparison.OrdinalIgnoreCase))
            ?? exes.FirstOrDefault(x => !Regex.IsMatch(Path.GetFileNameWithoutExtension(x), "unins|redist|dxweb|dotnet|vc_?red|crash", RegexOptions.IgnoreCase));

        if (String.IsNullOrEmpty(setupExe) || !File.Exists(setupExe))
        {
            MessageBox.Show(this, "Setup files are in:\n" + stagingDir + "\n\nNo setup.exe was found automatically.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        DateTime installStart = DateTime.Now;
        Process setupProc = null;
        try
        {
            setupProc = Process.Start(new ProcessStartInfo
            {
                FileName = setupExe,
                WorkingDirectory = Path.GetDirectoryName(setupExe),
                UseShellExecute = true
            });
            status.Text = "Running installer for " + g.Name + " — setup files will clean up on exit...";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not start installer:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (setupProc != null)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { setupProc.WaitForExit(); } catch { }
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true);
                        break;
                    }
                    catch { Thread.Sleep(600); }
                }

                // Auto-detect newly installed .exe under targetRoot (excluding any _setup_temp_)
                string foundExe = null;
                try
                {
                    var candidates = Directory.GetFiles(targetRoot, "*.exe", SearchOption.AllDirectories)
                        .Where(x => x.IndexOf("_setup_temp_", StringComparison.OrdinalIgnoreCase) < 0)
                        .Where(x => !Regex.IsMatch(Path.GetFileNameWithoutExtension(x), "unins|setup|redist|dxweb|dotnet|vc_?red|crash", RegexOptions.IgnoreCase))
                        .Select(x => new FileInfo(x))
                        .Where(fi => fi.CreationTime >= installStart.AddMinutes(-1) || fi.LastWriteTime >= installStart.AddMinutes(-1))
                        .OrderByDescending(fi => fi.Length)
                        .ToList();
                    if (candidates.Count > 0) foundExe = candidates[0].FullName;
                }
                catch { }

                if (IsHandleCreated)
                {
                    BeginInvoke((Action)delegate
                    {
                        if (!String.IsNullOrEmpty(foundExe))
                        {
                            g.DirectLaunch = foundExe;
                            installedPcGames.RemoveAll(x => String.Equals(x.Name, g.Name, StringComparison.OrdinalIgnoreCase));
                            installedPcGames.Add(new Game
                            {
                                Key = "pc_local:" + g.Name.ToLowerInvariant(),
                                Name = g.Name,
                                Platform = "PC",
                                Family = "PC",
                                Bytes = g.Bytes,
                                DirectLaunch = foundExe,
                                Launch = new List<FileEntry> { new FileEntry { Rel = foundExe, Bytes = g.Bytes } }
                            });
                            SaveInstalledPcGames();
                            status.Text = "Installed " + g.Name + " and cleaned up setup files!";
                        }
                        else
                        {
                            StartScanInstalledPc();
                            status.Text = "Cleaned up setup files for " + g.Name + ".";
                        }
                    });
                }
            });
        }
    }

    void PlayFromMega(Game g)
    {
        if (g == null || g.Launch == null || g.Launch.Count == 0) return;
        string firstFile = g.Launch[0].Rel.Replace('\\', '/');
        string firstBase = Path.GetFileName(firstFile);
        string firstExt = Path.GetExtension(firstFile).TrimStart('.').ToLowerInvariant();
        if (Emulators.IsPc(g.Platform) && (firstBase.StartsWith("setup", StringComparison.OrdinalIgnoreCase) || firstExt == "rar" || firstExt == "zip" || firstExt == "7z"))
        {
            InstallPcGameFromMega(g);
            return;
        }
        string baseRemote = root.Substring(5).TrimEnd('/');
        string rel = g.Launch[0].Rel.Replace('\\', '/').TrimStart('/');
        int lastSlash = rel.LastIndexOf('/');
        bool folderDownload = lastSlash >= 0 && (g.Launch.Count > 1 || Emulators.IsPc(g.Platform));
        string remoteTarget = folderDownload
            ? (baseRemote + "/" + rel.Substring(0, lastSlash))
            : (baseRemote + "/" + rel);

        string tempDir = Path.Combine(Path.GetTempPath(), "swb_play_" + Guid.NewGuid().ToString("N"));
        Exception dlError = null;
        bool canceled = false;

        using (var dlg = new Form())
        {
            dlg.Text = "Loading from MEGA — " + g.Name;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.ClientSize = new Size(440, 124);
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.ControlBox = false;
            dlg.BackColor = Back;
            dlg.ForeColor = Fore;
            dlg.Font = Font;

            var lbl = new Label
            {
                Left = 16, Top = 16, Width = 408, Height = 22,
                Font = new Font("Consolas", 10f, FontStyle.Bold),
                ForeColor = Accent,
                Text = "Downloading " + g.Name + " from MEGA..."
            };
            var bar = new ProgressBar
            {
                Left = 16, Top = 42, Width = 408, Height = 18,
                Minimum = 0, Maximum = 100,
                Style = g.Bytes > 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee
            };
            var detail = new Label
            {
                Left = 16, Top = 68, Width = 310, Height = 20,
                ForeColor = Color.FromArgb(150, 185, 160),
                Text = "Connecting to MEGA..."
            };
            var cancelBtn = MakeButton("Cancel", 90);
            cancelBtn.Left = 334;
            cancelBtn.Top = 82;
            cancelBtn.Click += delegate
            {
                canceled = true;
                dlg.Close();
            };

            dlg.Controls.AddRange(new Control[] { lbl, bar, detail, cancelBtn });

            var worker = new BackgroundWorker { WorkerReportsProgress = true };
            worker.DoWork += delegate
            {
                Library.DownloadFromMega(remoteTarget, tempDir, g.Bytes,
                    delegate(int pct, string txt) { worker.ReportProgress(pct, txt); },
                    delegate { return canceled; });
            };
            worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
            {
                if (g.Bytes > 0 || e.ProgressPercentage > 0)
                {
                    bar.Style = ProgressBarStyle.Continuous;
                    bar.Value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
                }
                if (e.UserState is string) detail.Text = (string)e.UserState;
            };
            worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                if (e.Error != null) dlError = e.Error.GetBaseException();
                if (!dlg.IsDisposed) dlg.Close();
            };
            dlg.Shown += delegate { worker.RunWorkerAsync(); };
            dlg.ShowDialog(this);
        }

        if (canceled)
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            status.Text = "Play canceled.";
            return;
        }
        if (dlError != null)
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            MessageBox.Show(this, "Could not download " + g.Name + " from MEGA:\n\n" + dlError.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string fileName = Path.GetFileName(rel);
        string localPath = Path.Combine(tempDir, fileName);
        if (!File.Exists(localPath) && Directory.Exists(tempDir))
        {
            string[] matches = Directory.GetFiles(tempDir, fileName, SearchOption.AllDirectories);
            if (matches.Length > 0) localPath = matches[0];
        }
        if (!File.Exists(localPath))
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            MessageBox.Show(this, "Downloaded from MEGA, but could not locate playable file: " + fileName, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // Auto-extract .zip / .7z / .rar ROMs inside tempDir before launching
        string dlExt = Path.GetExtension(localPath).TrimStart('.').ToLowerInvariant();
        if (dlExt == "zip" || dlExt == "7z" || dlExt == "rar")
        {
            try
            {
                if (Emulators.TryExtractAnyArchive(localPath, tempDir))
                {
                    try { File.Delete(localPath); } catch { }
                    var extracted = Directory.GetFiles(tempDir, "*.*", SearchOption.AllDirectories)
                        .Where(f => !Regex.IsMatch(Path.GetExtension(f), @"^\.(txt|nfo|jpg|jpeg|png|url|md)$", RegexOptions.IgnoreCase))
                        .OrderByDescending(f => Regex.IsMatch(Path.GetExtension(f), @"^\.(cue|gdi|exe|nes|sfc|smc|z64|v64|n64|nds|gba|gbc|gb|md|gen|iso|chd)$", RegexOptions.IgnoreCase) ? 1 : 0)
                        .ToList();
                    if (extracted.Count > 0) localPath = extracted[0];
                }
            }
            catch { }
        }

        PlayStats.RestoreSavesToTemp(g, Path.GetDirectoryName(localPath));

        Process proc = null;
        if (Emulators.IsPc(g.Platform))
        {
            try
            {
                proc = Process.Start(new ProcessStartInfo { FileName = localPath, WorkingDirectory = Path.GetDirectoryName(localPath), UseShellExecute = true });
                PlayStats.TrackProcess(g, proc);
                status.Text = "Playing " + g.Name + " (temp ROM will auto-delete on exit)";
            }
            catch (Exception ex)
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
                MessageBox.Show(this, "Could not open " + g.Name + ".\n" + ex.Message, Text);
                return;
            }
        }
        else
        {
            string err;
            if (!Emulators.TryLaunch(g.Platform, localPath, out proc, out err))
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
                MessageBox.Show(this, "Could not play " + g.Name + ".\n\n" + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            PlayStats.TrackProcess(g, proc);
            status.Text = "Playing " + g.Name + " (temp ROM will auto-delete on exit)";
        }

        if (proc != null)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { proc.WaitForExit(); } catch { }
                PlayStats.BackupSavesFromTemp(g, tempDir);
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                        break;
                    }
                    catch { Thread.Sleep(500); }
                }
                if (IsHandleCreated)
                    BeginInvoke((Action)delegate { status.Text = "Finished " + g.Name + " — temporary ROM deleted."; });
            });
        }
    }

    void Play()
    {
        Game g = grid.Selected;
        if (g == null) return;
        if (g.Key != null && g.Key.StartsWith("sys:", StringComparison.Ordinal)) return;
        ArcadeAudio.PlayStartChime();
        XboxController.RumblePulse(24000, 14000, 120);
        if (g.Launch == null || g.Launch.Count == 0)
        {
            MessageBox.Show(this, "No playable file for " + g.Name, Text);
            return;
        }
        if (!String.IsNullOrEmpty(g.DirectLaunch))
        {
            try
            {
                var psi = new ProcessStartInfo { FileName = g.DirectLaunch, UseShellExecute = true };
                if (File.Exists(g.DirectLaunch)) psi.WorkingDirectory = Path.GetDirectoryName(g.DirectLaunch);
                Process proc = Process.Start(psi);
                PlayStats.TrackProcess(g, proc);
                status.Text = "Launched " + g.Name;
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not launch " + g.Name + ".\n" + ex.Message, Text); }
            return;
        }

        if (root.StartsWith("mega:", StringComparison.OrdinalIgnoreCase))
        {
            PlayFromMega(g);
            return;
        }

        string path = Path.Combine(root, g.Launch[0].Rel.Replace('/', '\\'));

        // PC games: run the exe directly
        if (Emulators.IsPc(g.Platform))
        {
            try
            {
                Process proc = Process.Start(new ProcessStartInfo { FileName = path, WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = true });
                PlayStats.TrackProcess(g, proc);
                status.Text = "Launched " + g.Name;
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not open " + g.Name + ".\n" + ex.Message, Text); }
            return;
        }

        // ROMs: launch via RetroArch / configured emulator
        Process emuProc;
        string err;
        if (Emulators.TryLaunch(g.Platform, path, out emuProc, out err))
        {
            PlayStats.TrackProcess(g, emuProc);
            status.Text = "Playing " + g.Name + " (" + g.Platform + ")";
        }
        else
            MessageBox.Show(this, "Could not play " + g.Name + ".\n\n" + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}

static class Program
{
    [STAThread]
    static void Main()
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}