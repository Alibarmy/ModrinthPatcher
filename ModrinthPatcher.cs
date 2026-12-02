using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

// Replaces the ads webview URL inside Modrinth App.exe with a same-length blank data: page.
// Rust stores string lengths separately, so the replacement must be exactly the same byte length.
static class Patcher
{
    const string AdUrl = "https://modrinth.com/wrapper/app-ads-cookie";
    static readonly byte[] From = Encoding.ASCII.GetBytes(AdUrl);
    static readonly byte[] To = Encoding.ASCII.GetBytes("data:text/html,".PadRight(AdUrl.Length));

    public static string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Modrinth App", "Modrinth App.exe");

    public static string Status(string exe)
    {
        if (!File.Exists(exe)) return "Modrinth App.exe not found";
        byte[] d = File.ReadAllBytes(exe);
        if (IndexOf(d, From, 0) >= 0) return "Not patched (ads on)";
        if (IndexOf(d, To, 0) >= 0) return "Patched (ads off)";
        return "Unknown version";
    }

    public static string Patch(string exe)
    {
        CheckClosed(exe);
        byte[] data = File.ReadAllBytes(exe);
        int hits = 0;
        for (int i = IndexOf(data, From, 0); i >= 0; i = IndexOf(data, From, i + From.Length))
        {
            Buffer.BlockCopy(To, 0, data, i, To.Length);
            hits++;
        }
        if (hits == 0)
            return IndexOf(data, To, 0) >= 0 ? "Already patched." : "Ad URL not found. This Modrinth version is not supported.";
        string backup = exe + ".bak";
        if (!File.Exists(backup)) File.Copy(exe, backup);
        File.WriteAllBytes(exe, data);
        return "Patched " + hits + " location(s). Backup saved as " + Path.GetFileName(backup) + ".";
    }

    public static string Restore(string exe)
    {
        CheckClosed(exe);
        string backup = exe + ".bak";
        if (!File.Exists(backup)) return "No backup found next to the exe.";
        File.Copy(backup, exe, true);
        File.Delete(backup);
        return "Restored original Modrinth App.exe.";
    }

    [System.Runtime.InteropServices.DllImport("winsqlite3.dll", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
    static extern int sqlite3_open(string path, out IntPtr db);
    [System.Runtime.InteropServices.DllImport("winsqlite3.dll", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
    static extern int sqlite3_exec(IntPtr db, string sql, IntPtr cb, IntPtr arg, IntPtr err);
    [System.Runtime.InteropServices.DllImport("winsqlite3.dll")]
    static extern int sqlite3_close(IntPtr db);

    // Modrinth's app.db grows to hundreds of MB of free pages; VACUUM compacts it without touching data.
    public static string Optimize(string exe)
    {
        CheckClosed(exe);
        string db = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ModrinthApp", "app.db");
        if (!File.Exists(db)) return "app.db not found at " + db;
        return CompactDb(db);
    }

    public static string CompactDb(string db)
    {
        long before = new FileInfo(db).Length + (File.Exists(db + "-wal") ? new FileInfo(db + "-wal").Length : 0);

        File.Copy(db, db + ".bak", true);
        if (File.Exists(db + "-wal")) File.Copy(db + "-wal", db + ".bak-wal", true);

        IntPtr h;
        if (sqlite3_open(db, out h) != 0) { sqlite3_close(h); throw new Exception("Could not open app.db."); }
        int rc = sqlite3_exec(h, "PRAGMA wal_checkpoint(TRUNCATE); VACUUM; PRAGMA optimize;", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        sqlite3_close(h);
        if (rc != 0) throw new Exception("SQLite error " + rc + ". Backup kept as app.db.bak.");

        long after = new FileInfo(db).Length;
        return "Database compacted: " + before / 1048576 + " MB -> " + after / 1048576 + " MB. Backup: app.db.bak";
    }

    static void CheckClosed(string exe)
    {
        if (!File.Exists(exe)) throw new Exception("Modrinth App.exe not found at " + exe);
        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0)
            throw new Exception("Close Modrinth App first.");
    }

    static int IndexOf(byte[] hay, byte[] needle, int start)
    {
        for (int i = start; i <= hay.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }
}

class MainForm : Form
{
    static readonly Color Bg = Color.FromArgb(30, 31, 34), Panel = Color.FromArgb(43, 45, 49),
        Text1 = Color.FromArgb(242, 243, 245), Muted = Color.FromArgb(181, 186, 193),
        Accent = Color.FromArgb(27, 217, 106), Danger = Color.FromArgb(218, 55, 60), Gray = Color.FromArgb(78, 80, 88);

    readonly TextBox path = new TextBox();
    readonly Label status = new Label(), log = new Label();

    MainForm()
    {
        Text = "Modrinth Patcher";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ClientSize = new Size(520, 330);
        BackColor = Bg; ForeColor = Text1;
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        Controls.Add(new Label { Text = "Modrinth Patcher", Font = new Font("Segoe UI Semibold", 20f), ForeColor = Accent,
            Location = new Point(24, 18), AutoSize = true });
        Controls.Add(new Label { Text = "Removes the ads in the bottom right of Modrinth App.", ForeColor = Muted,
            Location = new Point(27, 62), AutoSize = true });

        Controls.Add(new Label { Text = "MODRINTH LOCATION", Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = Muted,
            Location = new Point(27, 100), AutoSize = true });
        path.Text = Patcher.DefaultPath;
        path.BackColor = Panel; path.ForeColor = Text1; path.BorderStyle = BorderStyle.FixedSingle;
        path.SetBounds(27, 122, 370, 28);
        path.TextChanged += (s, e) => Refresh2();
        Controls.Add(path);
        var browse = MakeButton("Browse", Gray, 405, 120, 88);
        browse.Click += (s, e) =>
        {
            using (var dlg = new OpenFileDialog { Filter = "Modrinth App.exe|*.exe", FileName = path.Text })
                if (dlg.ShowDialog(this) == DialogResult.OK) path.Text = dlg.FileName;
        };

        status.SetBounds(27, 160, 466, 22); status.ForeColor = Muted;
        Controls.Add(status);

        MakeButton("Patch", Accent, 27, 196, 110).Click += (s, e) => Run(Patcher.Patch);
        MakeButton("Optimize", Color.FromArgb(88, 101, 242), 145, 196, 110).Click += (s, e) => Run(Patcher.Optimize);
        MakeButton("Restore", Danger, 263, 196, 110).Click += (s, e) => Run(Patcher.Restore);
        MakeButton("Open Folder", Gray, 381, 196, 112).Click += (s, e) =>
        {
            string dir = Path.GetDirectoryName(path.Text);
            if (Directory.Exists(dir)) Process.Start("explorer.exe", "\"" + dir + "\"");
        };

        log.SetBounds(27, 250, 466, 60); log.BackColor = Panel; log.ForeColor = Muted;
        log.Padding = new Padding(8); log.Text = "Ready. Modrinth updates undo the patch; patch again after updating.";
        Controls.Add(log);

        Refresh2();
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    // Title bar follows the Windows app theme (Settings > Personalization > Colors).
    void ApplyTitleBarTheme()
    {
        object light = Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        int dark = (light is int && (int)light == 0) ? 1 : 0;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBarTheme();
        Microsoft.Win32.UserPreferenceChangedEventHandler h = (s, a) => BeginInvoke((Action)ApplyTitleBarTheme);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += h;
        FormClosed += (s, a) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= h;
    }

    Button MakeButton(string text, Color color, int x, int y, int w)
    {
        var b = new Button { Text = text, BackColor = color, ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI Semibold", 10f), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = ControlPaint.Dark(color, 0.1f);
        b.SetBounds(x, y, w, 36);
        Controls.Add(b);
        return b;
    }

    void Run(Func<string, string> action)
    {
        log.Text = "Working..."; log.Refresh();
        try { log.Text = action(path.Text); log.ForeColor = Text1; }
        catch (Exception ex) { log.Text = "Error: " + ex.Message; log.ForeColor = Danger; }
        Refresh2();
    }

    void Refresh2()
    {
        string s;
        try { s = Patcher.Status(path.Text); } catch (Exception ex) { s = ex.Message; }
        status.Text = "Status: " + s;
        status.ForeColor = s.StartsWith("Patched") ? Accent : Muted;
    }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.Run(new MainForm());
    }
}
