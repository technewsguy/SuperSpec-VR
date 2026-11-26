// SuperSpec Rallycross VR installer and uninstaller: one self-contained exe. Embedded resources: "bepinex.zip"
// (BepInEx 6 IL2CPP, laid out like the game folder) and "payload/<path inside the game folder>" (the plugin,
// openvr_api.dll, controller bindings). See build.ps1.
//
// Double-click: finds SuperSpec Rallycross in every Steam library (Windows Steam, or Linux Steam when the exe is run
// through Proton/Wine, where the Linux file system is drive Z:), installs, puts "SuperSpec-VR Uninstall.exe" (a copy of
// this exe) in the game folder, and lists the game in SteamVR's VR tab. Steam's normal entry then plays in VR.
// The game's own files are never changed.
//
// Command line (Scoop etc.): /S = silent (log in %TEMP%\ssvr-setup.log), /GAMEDIR=<folder>, /UNINSTALL.
// /VRTAG-WAIT = background helper (started by the mod): lists the game in SteamVR's VR tab after Steam closes.
// Exit codes: 0 = success, 1 = error, 2 = game not found (silent mode).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

static partial class SsvrSetup
{
    const string GameName = "SuperSpec Rallycross";
    const string ModName = "SuperSpec Rallycross VR";
    const string SteamAppId = "1501780";
    const string GameExe = "SuperSpec Rallycross.exe";
    const string DefaultInstallDir = "SuperSpec Rallycross";
    const string UninstallerName = "SuperSpec-VR Uninstall.exe";
    const string PluginRel = @"BepInEx\plugins\SuperSpecVR";
    const string ConfigRel = @"BepInEx\config\superspecvr.mod.cfg";
    // BepInEx 6 files in the game folder (removed with the mod unless other BepInEx mods use them).
    static readonly string[] LoaderFiles = { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt" };
    static readonly string[] LoaderDirs = { "BepInEx", "dotnet" };

    internal static Action<string> Log = s => { };
    static bool Silent;

    class NotFound : Exception { public NotFound(string m) : base(m) { } }

    // ---------------------------------------------------------------- entry point

    [STAThread]
    static int Main(string[] args)
    {
        string gameDir = null;
        bool uninstall = Path.GetFileName(SelfPath).IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) >= 0;
        foreach (var a in args)
        {
            if (a.Equals("/S", StringComparison.OrdinalIgnoreCase)) Silent = true;
            else if (a.Equals("/UNINSTALL", StringComparison.OrdinalIgnoreCase)) uninstall = true;
            else if (a.Equals("/VRTAG-WAIT", StringComparison.OrdinalIgnoreCase)) return SteamVRTag.WaitAndTag();
            else if (a.StartsWith("/GAMEDIR=", StringComparison.OrdinalIgnoreCase)) gameDir = a.Substring(9).Trim('"');
        }
        if (gameDir == null && File.Exists(Path.Combine(Path.GetDirectoryName(SelfPath), GameExe)))
            gameDir = Path.GetDirectoryName(SelfPath);   // the uninstaller copy in the game folder

        if (Silent) return RunSilent(gameDir, uninstall);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm(gameDir, uninstall));
        return 0;
    }

    static int RunSilent(string gameDir, bool uninstall)
    {
        string logPath = Path.Combine(Path.GetTempPath(), "ssvr-setup.log");
        var sb = new StringBuilder();
        Log = s => sb.AppendLine(s);
        int code = 0;
        try
        {
            if (gameDir == null)
            {
                var found = FindGames();
                if (found.Count == 0) throw new NotFound("Couldn't find " + GameName + ". Pass /GAMEDIR=<game folder>.");
                gameDir = found[0];
            }
            if (uninstall) Uninstall(gameDir); else Install(gameDir);
        }
        catch (NotFound e) { Log("ERROR: " + e.Message); code = 2; }
        catch (Exception e) { Log("ERROR: " + e.Message); code = 1; }
        try { File.WriteAllText(logPath, sb.ToString()); } catch { }
        Console.Write(sb.ToString());
        return code;
    }

    static string SelfPath { get { return Assembly.GetExecutingAssembly().Location; } }

    // ---------------------------------------------------------------- Wine / Proton

    [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);

    static bool? _wine;
    internal static bool IsWine
    {
        get
        {
            if (_wine == null)
            {
                try { var h = GetModuleHandle("ntdll.dll"); _wine = h != IntPtr.Zero && GetProcAddress(h, "wine_get_version") != IntPtr.Zero; }
                catch { _wine = false; }
            }
            return _wine.Value;
        }
    }

    internal const string LinuxLaunchOption = "WINEDLLOVERRIDES=\"winhttp=n,b\" %command%";

    // "/home/me/.steam" -> "Z:\home\me\.steam" (Wine maps the Linux root to Z:). Windows paths pass through.
    static string FromUnix(string p)
    {
        if (string.IsNullOrEmpty(p) || !p.StartsWith("/")) return p;
        return "Z:" + p.Replace('/', '\\');
    }

    // ---------------------------------------------------------------- finding the game

    static List<string> SteamRoots()
    {
        var roots = new List<string>();
        foreach (var key in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam" })
            foreach (var name in new[] { "SteamPath", "InstallPath" })
            {
                try { var v = Registry.GetValue(key, name, null) as string; if (!string.IsNullOrEmpty(v)) roots.Add(v.Replace('/', '\\')); } catch { }
            }
        if (IsWine)
        {
            var homes = new List<string>();
            string home = Environment.GetEnvironmentVariable("HOME");
            if (!string.IsNullOrEmpty(home) && home.StartsWith("/")) homes.Add(FromUnix(home));
            try { if (Directory.Exists(@"Z:\home")) homes.AddRange(Directory.GetDirectories(@"Z:\home")); } catch { }
            foreach (var h in homes)
                foreach (var rel in new[] { @".local\share\Steam", @".steam\steam", @".steam\root",
                                            @".var\app\com.valvesoftware.Steam\.local\share\Steam", @".var\app\com.valvesoftware.Steam\.steam\steam" })
                    roots.Add(Path.Combine(h, rel));
        }
        var result = new List<string>();
        foreach (var r in roots)
        {
            try
            {
                if (!Directory.Exists(Path.Combine(r, "steamapps"))) continue;
                string full = Path.GetFullPath(r).TrimEnd('\\');
                if (!result.Exists(x => x.Equals(full, StringComparison.OrdinalIgnoreCase))) result.Add(full);
            }
            catch { }
        }
        return result;
    }

    internal static List<string> FindGames()
    {
        var libs = new List<string>();
        foreach (var root in SteamRoots())
        {
            libs.Add(root);
            try
            {
                string vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libs.Add(FromUnix(m.Groups[1].Value.Replace("\\\\", "\\")));
            }
            catch { }
        }
        var games = new List<string>();
        foreach (var lib in libs)
        {
            try
            {
                string installDir = DefaultInstallDir;
                string acf = Path.Combine(lib, @"steamapps\appmanifest_" + SteamAppId + ".acf");
                if (File.Exists(acf))
                {
                    var m = Regex.Match(File.ReadAllText(acf), "\"installdir\"\\s+\"([^\"]+)\"");
                    if (m.Success) installDir = m.Groups[1].Value;
                }
                string dir = Path.GetFullPath(Path.Combine(lib, @"steamapps\common\" + installDir));
                if (File.Exists(Path.Combine(dir, GameExe)) && !games.Exists(g => g.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                    games.Add(dir);
            }
            catch { }
        }
        return games;
    }

    internal static bool IsInstalled(string gameDir)
    {
        return !string.IsNullOrEmpty(gameDir) && File.Exists(Path.Combine(gameDir, PluginRel + @"\SuperSpecVR.dll"));
    }

    static void CheckGameDir(string gameDir)
    {
        if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, GameExe)))
            throw new Exception("That folder doesn't contain " + GameExe + ". Pick the " + GameName + " folder (steamapps\\common\\" + DefaultInstallDir + ").");
        string full = Path.GetFullPath(gameDir).TrimEnd('\\') + "\\";
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameExe)))
        {
            string path = null;
            try { path = p.MainModule.FileName; } catch { }
            if (path == null || path.StartsWith(full, StringComparison.OrdinalIgnoreCase))
                throw new Exception(GameName + " is running. Close it first.");
        }
    }

    // ---------------------------------------------------------------- install

    internal static void Install(string gameDir)
    {
        CheckGameDir(gameDir);
        gameDir = Path.GetFullPath(gameDir).TrimEnd('\\');
        Log("Installing " + ModName + " " + ModVersion + " into " + gameDir);

        var asm = Assembly.GetExecutingAssembly();
        int n = 0;
        using (var s = asm.GetManifestResourceStream("bepinex.zip"))
        using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
        {
            foreach (var e in zip.Entries)
            {
                string dest = Path.Combine(gameDir, e.FullName.Replace('/', '\\'));
                if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(dest); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                e.ExtractToFile(dest, true);
                n++;
            }
        }
        Directory.CreateDirectory(Path.Combine(gameDir, @"BepInEx\patchers"));
        foreach (var res in asm.GetManifestResourceNames())
        {
            if (!res.StartsWith("payload/")) continue;
            string dest = Path.Combine(gameDir, res.Substring(8).Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            using (var s = asm.GetManifestResourceStream(res))
            using (var o = File.Create(dest)) s.CopyTo(o);
            n++;
        }
        Log("Copied " + n + " files (BepInEx 6 mod loader, " + ModName + ", openvr_api.dll). The game's own files are unchanged.");

        string uninst = Path.Combine(gameDir, UninstallerName);
        if (!string.Equals(Path.GetFullPath(SelfPath), Path.GetFullPath(uninst), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(SelfPath, uninst, true);
            Log("Uninstaller: " + uninst);
        }

        if (!IsWine) ListInSteamVRSection(uninst);

        Log("");
        Log("Done. Start " + GameName + " from Steam as usual: it plays in VR (SteamVR starts by itself).");
        Log("The first start takes a minute or two while BepInEx prepares the game (it needs the internet that one time).");
        if (IsWine)
        {
            Log("");
            Log("Linux / Steam Deck: two more steps. In Steam, right-click " + GameName + " > Properties:");
            Log("  1. Compatibility: tick 'Force the use of a specific Steam Play compatibility tool' and pick Proton.");
            Log("  2. Launch Options: enter");
            Log("    " + LinuxLaunchOption);
        }
    }

    // SteamVR's VR tab: see SteamVRTag.cs. Needs Steam closed; if it's running, ask to restart it, or let the
    // background helper (the uninstaller copy with /VRTAG-WAIT) do it after Steam next closes.
    static void ListInSteamVRSection(string helperExe)
    {
        bool? tagged = SteamVRTag.IsTagged();
        if (tagged == null) { Log("Couldn't read Steam's info for the game, so it isn't listed in SteamVR's VR tab (it still plays in VR)."); return; }
        if (tagged == true) { Log("Listed in SteamVR's VR tab."); return; }
        try
        {
            if (!SteamVRTag.SteamRunning()) { SteamVRTag.Apply(true); Log("Listed in SteamVR's VR tab."); return; }
            if (!Silent && MessageBox.Show("To list " + GameName + " in SteamVR's VR tab, Steam has to close and reopen once.\r\n\r\nRestart Steam now?\r\n" +
                    "(If you choose No, it's listed the next time Steam restarts.)", ModName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                if (SteamVRTag.ApplyWithSteamRestart(true, Log, Application.DoEvents)) Log("Listed in SteamVR's VR tab.");
                return;
            }
        }
        catch (Exception e) { Log("Couldn't update Steam's info for the game: " + e.Message); return; }
        SteamVRTag.StartWaiter(helperExe);
        Log("After Steam next restarts, " + GameName + " appears in SteamVR's VR tab.");
    }

    static void UnlistFromSteamVRSection()
    {
        // Stop a waiting helper first: it would list the game again, and it keeps the uninstaller file in use.
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(UninstallerName)))
            try { if (p.Id != Process.GetCurrentProcess().Id) p.Kill(); } catch { }
        if (SteamVRTag.IsTagged() != true) return;
        try
        {
            if (!SteamVRTag.SteamRunning()) { if (SteamVRTag.Apply(false)) Log("Removed from SteamVR's VR tab."); return; }
            if (!Silent && MessageBox.Show("To remove " + GameName + " from SteamVR's VR tab, Steam has to close and reopen once.\r\n\r\nRestart Steam now?",
                    ModName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                if (SteamVRTag.ApplyWithSteamRestart(false, Log, Application.DoEvents)) Log("Removed from SteamVR's VR tab.");
                return;
            }
            Log("Note: the game stays in SteamVR's VR tab until Valve next updates its store info (or run the uninstaller with Steam closed).");
        }
        catch (Exception e) { Log("Couldn't remove the game from SteamVR's VR tab: " + e.Message); }
    }

    // ---------------------------------------------------------------- uninstall

    internal static void Uninstall(string gameDir)
    {
        CheckGameDir(gameDir);
        gameDir = Path.GetFullPath(gameDir).TrimEnd('\\');
        Log("Removing " + ModName + " from " + gameDir);
        if (!IsWine) UnlistFromSteamVRSection();

        TryDeleteDir(Path.Combine(gameDir, PluginRel));
        TryDeleteFile(Path.Combine(gameDir, ConfigRel));
        TryDeleteDir(Path.Combine(gameDir, @"BepInEx\ssvr_shots"));
        string plugins = Path.Combine(gameDir, @"BepInEx\plugins");
        bool others = Directory.Exists(plugins) && Directory.GetFileSystemEntries(plugins).Length > 0;
        if (!others)
        {
            foreach (var d in LoaderDirs) TryDeleteDir(Path.Combine(gameDir, d));
            foreach (var f in LoaderFiles) TryDeleteFile(Path.Combine(gameDir, f));
            Log("Removed " + ModName + " and the BepInEx mod loader.");
        }
        else Log("Removed " + ModName + ". Kept the BepInEx mod loader: other mods use it.");

        string uninst = Path.Combine(gameDir, UninstallerName);
        if (string.Equals(Path.GetFullPath(SelfPath), Path.GetFullPath(uninst), StringComparison.OrdinalIgnoreCase))
        {
            // A running exe can't delete itself: a short-lived cmd does it a moment after we exit.
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + uninst + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
            }
            catch { }
        }
        else TryDeleteFile(uninst);
        Log("");
        Log("Done. " + GameName + " is back to the normal flat game. Your saves are untouched.");
    }

    static void TryDeleteFile(string p) { try { if (File.Exists(p)) File.Delete(p); } catch (Exception e) { Log("Couldn't delete " + p + ": " + e.Message); } }
    static void TryDeleteDir(string p) { try { if (Directory.Exists(p)) Directory.Delete(p, true); } catch (Exception e) { Log("Couldn't delete " + p + ": " + e.Message); } }
}

// ---------------------------------------------------------------- window

class SetupForm : Form
{
    readonly ComboBox _dir = new ComboBox();
    readonly TextBox _log = new TextBox();
    readonly Button _install = new Button(), _uninstall = new Button(), _close = new Button(), _browse = new Button(), _copy = new Button();

    public SetupForm(string gameDir, bool uninstallMode)
    {
        Text = "SuperSpec Rallycross VR " + SsvrSetup.ModVersion + (uninstallMode ? " - Uninstall" : " - Setup");
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(620, 400);
        MinimumSize = new Size(480, 320);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }

        var title = new Label { Text = "VR mod for SuperSpec Rallycross", Font = new Font("Segoe UI", 12f, FontStyle.Bold), AutoSize = true, Location = new Point(12, 10) };
        var lbl = new Label { Text = "Game folder:", AutoSize = true, Location = new Point(12, 48) };
        _dir.Location = new Point(12, 68); _dir.Width = 500; _dir.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _browse.Text = "Browse..."; _browse.Location = new Point(520, 67); _browse.Width = 88; _browse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _log.Multiline = true; _log.ReadOnly = true; _log.ScrollBars = ScrollBars.Vertical; _log.BackColor = SystemColors.Window;
        _log.Location = new Point(12, 104); _log.Size = new Size(596, 244); _log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _install.Text = "Install"; _uninstall.Text = "Uninstall"; _close.Text = "Close"; _copy.Text = "Copy launch option";
        foreach (var b in new[] { _install, _uninstall, _close }) { b.Width = 96; b.Height = 30; b.Anchor = AnchorStyles.Bottom | AnchorStyles.Right; }
        _close.Location = new Point(512, 358); _uninstall.Location = new Point(408, 358); _install.Location = new Point(304, 358);
        _copy.Width = 150; _copy.Height = 30; _copy.Location = new Point(12, 358); _copy.Anchor = AnchorStyles.Bottom | AnchorStyles.Left; _copy.Visible = false;
        Controls.AddRange(new Control[] { title, lbl, _dir, _browse, _log, _install, _uninstall, _close, _copy });

        SsvrSetup.Log = s => { _log.AppendText(s + "\r\n"); _log.Update(); };
        _browse.Click += (s, e) =>
        {
            using (var d = new FolderBrowserDialog { Description = "Pick the SuperSpec Rallycross folder (the one with SuperSpec Rallycross.exe)" })
                if (d.ShowDialog(this) == DialogResult.OK) { _dir.Text = d.SelectedPath; UpdateButtons(); }
        };
        _dir.TextChanged += (s, e) => UpdateButtons();
        _close.Click += (s, e) => Close();
        _copy.Click += (s, e) => { try { Clipboard.SetText(SsvrSetup.LinuxLaunchOption); } catch { } };
        _install.Click += (s, e) => Run(() => SsvrSetup.Install(_dir.Text.Trim()), true);
        _uninstall.Click += (s, e) => Run(() => SsvrSetup.Uninstall(_dir.Text.Trim()), false);

        Cursor = Cursors.WaitCursor;
        var found = SsvrSetup.FindGames();
        Cursor = Cursors.Default;
        foreach (var g in found) _dir.Items.Add(g);
        if (!string.IsNullOrEmpty(gameDir)) _dir.Text = gameDir;
        else if (found.Count > 0) _dir.SelectedIndex = 0;

        if (uninstallMode) SsvrSetup.Log("Click Uninstall to remove SuperSpec Rallycross VR from this game folder.");
        else if (found.Count == 0) SsvrSetup.Log("Couldn't find SuperSpec Rallycross. Click Browse and pick the game folder (steamapps\\common\\SuperSpec Rallycross).");
        else
        {
            SsvrSetup.Log("Found SuperSpec Rallycross" + (found.Count > 1 ? " (" + found.Count + " copies; pick one above)" : "") + ".");
            SsvrSetup.Log("Click Install. Afterwards Steam's normal SuperSpec Rallycross entry plays in VR.");
        }
        if (SsvrSetup.IsWine) SsvrSetup.Log("(Running under Proton/Wine.)");
        UpdateButtons();
        AcceptButton = uninstallMode ? _uninstall : _install;
    }

    void UpdateButtons()
    {
        string d = _dir.Text.Trim();
        bool hasGame = d.Length > 0 && File.Exists(Path.Combine(d, "SuperSpec Rallycross.exe"));
        _install.Enabled = hasGame;
        _install.Text = SsvrSetup.IsInstalled(d) ? "Reinstall" : "Install";
        _uninstall.Enabled = hasGame && SsvrSetup.IsInstalled(d);
    }

    void Run(Action action, bool installing)
    {
        _install.Enabled = _uninstall.Enabled = _browse.Enabled = _dir.Enabled = false;
        _log.Clear();
        Cursor = Cursors.WaitCursor;
        try
        {
            action();
            if (installing && SsvrSetup.IsWine) _copy.Visible = true;
        }
        catch (Exception e) { SsvrSetup.Log(""); SsvrSetup.Log("Failed: " + e.Message); }
        finally { Cursor = Cursors.Default; _browse.Enabled = _dir.Enabled = true; UpdateButtons(); }
    }
}
