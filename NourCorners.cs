// Nour Corners: hot corners for Windows, like GNOME and KDE. Rest the mouse in a screen corner
// for a moment and it opens Task View (or another action you pick from the tray icon's menu).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class NourCorners
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NourCorners");

    private const string ShowSignal = @"Local\NourCornersShow";

    [STAThread]
    private static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--self-test") >= 0)
        {
            // a program with no console: a failure is written to %TEMP%\nour-corners-selftest.txt
            string report = Path.Combine(Path.GetTempPath(), "nour-corners-selftest.txt");
            try { int code = SelfTest.Run(); File.WriteAllText(report, "passed"); return code; }
            catch (Exception error) { File.WriteAllText(report, error.ToString()); return 1; }
        }
        int icon = Array.IndexOf(args, "--write-icon");
        if (icon >= 0 && icon + 1 < args.Length) { TrayIcon.WriteIco(args[icon + 1]); return 0; }

        Native.UsePhysicalPixels();
        Application.EnableVisualStyles();
        Fonts.Load();
        // pictures for checking the look: nothing is saved and no tray icon appears
        string shot = Pictures.Value(args, "--screenshot");
        if (shot != null) return Pictures.Offscreen(args, shot);
        string windowShot = Pictures.Value(args, "--window-shot");
        if (windowShot != null) return Pictures.OnScreen(windowShot, false);
        string menuShot = Pictures.Value(args, "--menu-shot");
        if (menuShot != null) return Pictures.OnScreen(menuShot, true);

        // One copy at a time: opening it again (by hand, or at sign-in) doesn't add a second tray icon.
        // The copy already running opens its window instead, so opening Nour Corners always shows something.
        bool first;
        using (new System.Threading.Mutex(true, @"Local\NourCornersApp", out first))
        {
            if (!first) { ShowRunningCopy(); return 0; }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Log(e.Exception);
            // started at sign-in (--background): only the tray icon; started by hand: the window too
            using (var show = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, ShowSignal))
            using (var app = new CornersApp(Array.IndexOf(args, "--background") < 0, show))
                Application.Run();
        }
        return 0;
    }

    // Ask the copy that is running to show its window. A copy from before the window can't, so say it's on.
    private static void ShowRunningCopy()
    {
        System.Threading.EventWaitHandle show;
        if (System.Threading.EventWaitHandle.TryOpenExisting(ShowSignal, out show))
            using (show)
            {
                Native.AllowSetForegroundWindow(-1);   // you opened this copy, so the running one may come to the front
                show.Set();
            }
        else MessageBox.Show(AlreadyOn, "Nour Corners", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public const string AlreadyOn = "Nour Corners is already on.\n\n"
        + "Its icon is in the taskbar, next to the clock (click ^ if you don't see it). "
        + "Click the icon to choose what each corner does, pause it or close it.";

    private static string lastLogged;
    private static DateTime lastLoggedAt;

    public static void Log(Exception error)
    {
        try
        {
            string text = error.GetType().Name + ": " + error.Message;
            if (text == lastLogged && DateTime.Now - lastLoggedAt < TimeSpan.FromMinutes(1)) return;
            lastLogged = text;
            lastLoggedAt = DateTime.Now;
            string file = Path.Combine(Folder, "errors.log");
            Directory.CreateDirectory(Folder);
            if (File.Exists(file) && new FileInfo(file).Length > 100 * 1024) File.Delete(file);
            File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss  ", CultureInfo.InvariantCulture) + error + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

// ---- what a corner can do ----
internal static class Actions
{
    // key, menu label
    public static readonly string[][] All =
    {
        new[] { "none",          "Nothing" },
        new[] { "taskview",      "Task View (all windows and desktops)" },
        new[] { "desktop",       "Show desktop" },
        new[] { "start",         "Start menu" },
        new[] { "notifications", "Notifications and calendar" },
        new[] { "quicksettings", "Quick settings (Wi-Fi, sound, battery)" },
        new[] { "search",        "Search" },
        new[] { "widgets",       "Widgets" },
        new[] { "screenshot",    "Screenshot (Snipping Tool)" },
        new[] { "lock",          "Lock the PC" }
    };

    public static bool IsKnown(string key)
    {
        foreach (var a in All) if (a[0] == key) return true;
        return false;
    }

    public static string Label(string key)
    {
        foreach (var a in All) if (a[0] == key) return a[1];
        return "Nothing";
    }

    // "Task View (all windows and desktops)": the name before the brackets, the detail inside them
    public static string Name(string key)
    {
        string label = Label(key);
        int open = label.IndexOf(" (", StringComparison.Ordinal);
        return open < 0 ? label : label.Substring(0, open);
    }

    public static string Detail(string key)
    {
        string label = Label(key);
        int open = label.IndexOf(" (", StringComparison.Ordinal);
        return open < 0 ? "" : label.Substring(open + 2).TrimEnd(')');
    }

    // The same shortcuts you would press yourself (Win+Tab, Win+D and so on).
    public static void Run(string key)
    {
        switch (key)
        {
            case "taskview": Native.PressWith(Native.VkTab); break;
            case "desktop": Native.PressWith('D'); break;
            case "start": Native.PressWith(0); break;
            case "notifications": Native.PressWith('N'); break;
            case "quicksettings": Native.PressWith('A'); break;
            case "search": Native.PressWith('S'); break;
            case "widgets": Native.PressWith('W'); break;
            case "screenshot": Native.PressWith('S', true); break;
            case "lock": Native.LockWorkStation(); break;
        }
    }
}

// ---- settings: %LOCALAPPDATA%\NourCorners\settings.txt ----
internal sealed class Settings
{
    // the four corners, then the middle of the top edge
    public static readonly string[] CornerNames = { "Top-left", "Top-right", "Bottom-left", "Bottom-right", "Top-centre" };
    public const int TopCentre = 4;
    public static readonly int[] Order = { 0, TopCentre, 1, 2, 3 };   // across the top, then the bottom
    public string[] Corners = { "taskview", "none", "none", "none", "none" };

    // "Top-left corner", … and "Top centre"
    public static string Place(int c) { return c == TopCentre ? "Top centre" : CornerNames[c] + " corner"; }
    public int DelayMs = 250;
    public bool Paused, SkipFullScreen = true;

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllLines(file, new[]
        {
            "TopLeft=" + Corners[0], "TopRight=" + Corners[1], "BottomLeft=" + Corners[2], "BottomRight=" + Corners[3],
            "TopCentre=" + Corners[TopCentre], "DelayMs=" + DelayMs.ToString(CultureInfo.InvariantCulture), "Paused=" + Paused, "SkipFullScreen=" + SkipFullScreen
        });
    }

    public static Settings Load(string file)
    {
        var s = new Settings();
        string[] lines;
        try { lines = File.ReadAllLines(file); }
        catch (IOException) { return s; }
        catch (UnauthorizedAccessException) { return s; }
        string[] keys = { "TopLeft", "TopRight", "BottomLeft", "BottomRight", "TopCentre" };
        foreach (var line in lines)
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string name = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
            int corner = Array.IndexOf(keys, name);
            int number;
            bool flag;
            if (corner >= 0) { if (Actions.IsKnown(value)) s.Corners[corner] = value; }
            else if (name == "DelayMs" && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
                s.DelayMs = Math.Max(0, Math.Min(2000, number));
            else if (name == "Paused" && bool.TryParse(value, out flag)) s.Paused = flag;
            else if (name == "SkipFullScreen" && bool.TryParse(value, out flag)) s.SkipFullScreen = flag;
        }
        return s;
    }
}

// ---- which corner (or the top centre) the mouse is resting in (no Windows calls, so the self-test can drive it) ----
internal sealed class CornerTracker
{
    public const int Tolerance = 2;   // pixels from the very corner, or the top edge, that still count as "in" it
    public const int Rearm = 24;      // after firing, leave the spot by this much before it can fire again
    public const int CentreSpan = 48; // the top centre: this many pixels either side of the middle (more on wide screens)

    private int current = -1;
    private long enteredAt;
    private bool fired;
    private Rectangle firedZone;

    // monitors: each screen's rectangle in pixels. Returns the spot (0 top-left, 1 top-right,
    // 2 bottom-left, 3 bottom-right, 4 top centre) whose wait just ended, or -1.
    public int Update(Point p, Rectangle[] monitors, long nowMs, int delayMs)
    {
        if (fired)
        {
            // how far the mouse is outside the spot that fired (0 while still in it)
            int dx = Math.Max(0, Math.Max(firedZone.Left - p.X, p.X - (firedZone.Right - 1)));
            int dy = Math.Max(0, Math.Max(firedZone.Top - p.Y, p.Y - (firedZone.Bottom - 1)));
            if (dx > Rearm || dy > Rearm) { fired = false; current = -1; }
            else return -1;
        }
        Rectangle zone;
        int monitor;
        int corner = Find(p, monitors, out zone, out monitor);
        if (corner < 0) { current = -1; return -1; }
        int key = monitor * Settings.CornerNames.Length + corner;
        if (key != current) { current = key; enteredAt = nowMs; }
        if (nowMs - enteredAt < delayMs) return -1;
        fired = true;
        firedZone = zone;
        return corner;
    }

    // zone: the pixels that count as that spot (one pixel for a corner, a stretch of the top edge for the top centre)
    public static int Find(Point p, Rectangle[] monitors, out Rectangle zone, out int monitor)
    {
        for (int m = 0; m < monitors.Length; m++)
        {
            var b = monitors[m];
            if (!b.Contains(p)) continue;
            int[] xs = { b.Left, b.Right - 1, b.Left, b.Right - 1 };
            int[] ys = { b.Top, b.Top, b.Bottom - 1, b.Bottom - 1 };
            for (int c = 0; c < 4; c++)
            {
                if (Math.Abs(p.X - xs[c]) > Tolerance || Math.Abs(p.Y - ys[c]) > Tolerance) continue;
                // only a corner the mouse stops at: no other screen continues past it
                int outX = c % 2 == 0 ? xs[c] - 1 : xs[c] + 1, outY = c < 2 ? ys[c] - 1 : ys[c] + 1;
                if (OnAny(new Point(outX, ys[c]), monitors) || OnAny(new Point(xs[c], outY), monitors)) continue;
                zone = new Rectangle(xs[c], ys[c], 1, 1);
                monitor = m;
                return c;
            }
            // the middle of the top edge, where the mouse stops (no screen above it)
            int half = Math.Max(CentreSpan, b.Width / 40), middle = b.Left + b.Width / 2;
            if (p.Y - b.Top <= Tolerance && Math.Abs(p.X - middle) <= half && !OnAny(new Point(p.X, b.Top - 1), monitors))
            {
                zone = new Rectangle(middle - half, b.Top, 2 * half + 1, 1);
                monitor = m;
                return Settings.TopCentre;
            }
        }
        zone = Rectangle.Empty;
        monitor = -1;
        return -1;
    }

    private static bool OnAny(Point p, Rectangle[] monitors)
    {
        foreach (var b in monitors) if (b.Contains(p)) return true;
        return false;
    }
}

// ---- the tray icon, its menu, and the 20-times-a-second corner check ----
internal sealed class TouchSwipe : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData { public Point point; public uint data, flags, time; public UIntPtr extra; }
    private delegate IntPtr Callback(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", SetLastError=true)]
    private static extern IntPtr SetWindowsHookEx(int type, Callback callback, IntPtr module, uint thread);
    [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr data);
    private Callback callback;
    private IntPtr hook;
    private Func<Rectangle[]> screens;
    private Action<int,Point> dispatch;
    private Point start;
    private uint time;
    private int spot = -1, distance;
    private Rectangle screen;
    public bool TouchCursor { get; private set; }

    public void Listen(Func<Rectangle[]> monitors, Action<int,Point> run)
    {
        screens = monitors;
        dispatch = run;
        callback = Observe;
        hook = SetWindowsHookEx(14, callback, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) NourCorners.Log(new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
    }
    public void Dispose() { if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook); }

    private IntPtr Observe(int code, IntPtr msg, IntPtr ptr)
    {
        try
        {
            int id = msg.ToInt32();
            if (code >= 0 && id >= 0x200 && id <= 0x202)
            {
                var e = (MouseData)Marshal.PtrToStructure(ptr, typeof(MouseData));
                // Windows marks mouse events promoted from touchscreen input. Exclude pen and physical mouse.
                TouchCursor = (e.extra.ToUInt64() & 0xffffff80UL) == 0xff515780UL;
                if (!TouchCursor) spot = -1;
                else if (id == 0x201) Begin(e.point, screens(), e.time);
                else if (id == 0x202)
                {
                    int hit = End(e.point, e.time);
                    if (hit >= 0) dispatch(hit, start);
                }
            }
        }
        catch (Exception) { spot = -1; } // never interrupt the input chain
        return CallNextHookEx(hook, code, msg, ptr);
    }

    public void Begin(Point p, Rectangle[] monitors, uint now)
    {
        spot = -1;
        foreach (Rectangle b in monitors)
        {
            if (!b.Contains(p)) continue;
            int margin = Math.Max(60, Math.Min(160, Math.Min(b.Width,b.Height)/12));
            bool top = p.Y < b.Top + margin;
            if (!top && p.Y < b.Bottom - margin) return;
            if (p.X < b.Left + margin) spot = top ? 0 : 2;
            else if (p.X >= b.Right - margin) spot = top ? 1 : 3;
            else if (top && Math.Abs(p.X - b.Left - b.Width/2) <= 2*margin) spot = Settings.TopCentre;
            start = p; screen = b; time = now; distance = margin/2;
            return;
        }
    }
    public int End(Point p, uint now)
    {
        int hit = spot;
        spot = -1;
        if (hit < 0 || unchecked(now-time) > 850 || !screen.Contains(p)) return -1;
        int x = p.X - start.X, y = p.Y - start.Y;
        if (hit == Settings.TopCentre) return y >= distance*2 && Math.Abs(x) <= y/2 ? hit : -1;
        if (hit % 2 == 1) x = -x;
        if (hit >= 2) y = -y;
        return x >= distance && y >= distance && Math.Max(x,y) <= 3*Math.Min(x,y) ? hit : -1;
    }
}

internal sealed class CornersApp : IDisposable, ICornersHost
{
    private readonly TouchSwipe touch = new TouchSwipe();
    private readonly TouchSwipe direct = new TouchSwipe();
    private FingerInput input;
    private long rawAt = -3000;
    private Point origin;
    internal static string TouchStatus;
    private void Status(string message)
    {
        TouchStatus = message;
        if (window != null) window.Invalidate();
    }
    private void Contact(bool start, Point point, uint tick)
    {
        rawAt = clock.ElapsedMilliseconds;
        if (start)
        {
            origin = point;
            direct.Begin(point, monitors, tick);
            Status("Finger detected. Swipe inward, then lift your finger.");
            return;
        }
        int hit = direct.End(point, tick);
        if (hit < 0) { Status("Touch detected. Start closer to a corner or the top centre and swipe inward."); return; }
        invoker.BeginInvoke((Action)(() => RunSpot(hit, origin, true)));
    }
    private readonly string settingsFile = Path.Combine(NourCorners.Folder, "settings.txt");
    private readonly string shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Nour Corners.lnk");
    private readonly Settings settings;
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly Timer timer = new Timer { Interval = 50 };
    private readonly CornerTracker tracker = new CornerTracker();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Rectangle[] monitors = new Rectangle[0];
    private long monitorsAt = -10000;
    private IntPtr iconHandle;
    private readonly Control invoker = new Control();   // lets the "show the window" signal reach this thread
    private readonly System.Threading.RegisteredWaitHandle showWait;
    private CornersWindow window;

    public CornersApp(bool openWindow, System.Threading.EventWaitHandle showSignal)
    {
        GC.KeepAlive(invoker.Handle);   // made now, on this thread
        bool firstRun = !File.Exists(settingsFile);
        settings = Settings.Load(settingsFile);
        if (firstRun)
        {
            // first start: turn on "Start at sign-in" and remember the defaults
            SetStartAtSignIn(true);
            Save();
        }
        else if (StartsAtSignIn && !ShortcutIsCurrent()) SetStartAtSignIn(true);   // moved, or a shortcut from before the window
        menu.Opening += (s, e) => TrayMenu.Build(menu, settings, this, ShowWindow);
        menu.Opened += (s, e) => TrayMenu.Round(menu);
        tray.ContextMenuStrip = menu;
        // a left click opens the window; a right click the quick menu
        tray.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        UpdateIcon();
        tray.Visible = true;
        SystemEvents.UserPreferenceChanged += ThemeChanged;
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        timer.Tick += (s, e) =>
        {
            try { Check(); }
            catch (Exception error) { NourCorners.Log(error); }
        };
        monitors = Native.Monitors();
        try { input = new FingerInput(Contact); }
        catch (Exception error) { NourCorners.Log(error); Status("Direct touch unavailable. Using mouse-compatible touch events."); }
        touch.Listen(() => monitors, (hit, from) =>
            invoker.BeginInvoke((Action)(() => {
                if (clock.ElapsedMilliseconds - rawAt > 1200) RunSpot(hit, from, true);
            })));
        timer.Start();
        // opening Nour Corners again (Start menu, File Explorer, Nour Files…) sets this signal
        showWait = System.Threading.ThreadPool.RegisterWaitForSingleObject(showSignal, (state, timedOut) =>
        {
            try { invoker.BeginInvoke((Action)ShowWindow); }
            catch (InvalidOperationException) { }   // closing down
        }, null, -1, false);
        if (openWindow) invoker.BeginInvoke((Action)ShowWindow);
        else if (firstRun)
            tray.ShowBalloonTip(8000, "Nour Corners is on",
                "Rest the mouse in the top-left corner to open Task View. Click this icon to set the other corners.", ToolTipIcon.None);
    }

    public void ShowWindow()
    {
        if (window == null)
        {
            window = new CornersWindow(new CornersView(settings, this));
            window.FormClosed += (s, e) => window = null;
            window.Show();
        }
        else if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
        window.Activate();
    }

    // a setting changed, in the window or the menu
    public void Changed()
    {
        Save();
        UpdateIcon();
        if (window != null) window.Invalidate();
    }

    public void Quit() { Application.Exit(); }

    private void ThemeChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        invoker.BeginInvoke((Action)(() =>
        {
            UpdateIcon();
            if (window != null) window.UseLook(Look.Current);
        }));
    }
    private void DisplayChanged(object sender, EventArgs e) { monitorsAt = -10000; }

    private void Check()
    {
        long now = clock.ElapsedMilliseconds;
        if (now - monitorsAt > 3000) { monitors = Native.Monitors(); monitorsAt = now; }
        Point p;
        if (now - rawAt < 350 || touch.TouchCursor || !Native.Cursor(out p)) return;
        int corner = tracker.Update(p, monitors, now, settings.DelayMs);
        RunSpot(corner, p);
    }

    private void RunSpot(int corner, Point p, bool swipe = false)
    {
        if (corner < 0 || settings.Paused) return;
        string action = settings.Corners[corner];
        if (action == "none") { if (swipe) Status("Swipe detected. No action assigned here."); return; }
        // not while dragging something, and not over a full-screen game or video
        if (!swipe && Native.AnyMouseButtonDown()) return;
        if (settings.SkipFullScreen && Native.FullScreenAppAt(p)) {
            if (swipe) Status("Swipe detected. Full-screen mode is blocking the action.");
            return;
        }
        if (swipe) Status("Swipe detected at " + Settings.Place(corner) + " – " + Actions.Name(action));
        Actions.Run(action);
    }

    private void Save()
    {
        try { settings.Save(settingsFile); }
        catch (IOException error) { NourCorners.Log(error); }
        catch (UnauthorizedAccessException error) { NourCorners.Log(error); }
    }

    private void UpdateIcon()
    {
        var old = iconHandle;
        var icon = TrayIcon.Make(settings.Paused, TrayIcon.LightTaskbar(), 32, out iconHandle);
        tray.Icon = icon;
        tray.Text = settings.Paused ? "Nour Corners (paused)" : "Nour Corners";
        if (old != IntPtr.Zero) Native.DestroyIcon(old);
    }

    public bool StartsAtSignIn { get { return File.Exists(shortcut); } }

    // whether the sign-in shortcut opens this copy of the program, quietly (no window at sign-in)
    private bool ShortcutIsCurrent()
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            try
            {
                dynamic link = shell.CreateShortcut(shortcut);
                string target = link.TargetPath, arguments = link.Arguments;
                Marshal.FinalReleaseComObject(link);
                return string.Equals(Path.GetFullPath(target), Path.GetFullPath(Application.ExecutablePath), StringComparison.OrdinalIgnoreCase)
                    && arguments.Contains("--background");
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }
        catch (Exception error) { NourCorners.Log(error); return true; }
    }

    public void SetStartAtSignIn(bool on)
    {
        try
        {
            if (!on) { if (File.Exists(shortcut)) File.Delete(shortcut); return; }
            var type = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(type);
            try
            {
                dynamic link = shell.CreateShortcut(shortcut);
                link.TargetPath = Application.ExecutablePath;
                link.Arguments = "--background";
                link.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
                link.Description = "Hot corners for Windows";
                link.Save();
                Marshal.FinalReleaseComObject(link);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }
        catch (Exception error) { NourCorners.Log(error); }
    }

    public void Dispose()
    {
        touch.Dispose();
        if (input != null) input.Dispose();
        showWait.Unregister(null);
        if (window != null) window.Close();
        invoker.Dispose();
        timer.Stop();
        SystemEvents.UserPreferenceChanged -= ThemeChanged;
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        tray.Visible = false;
        tray.Dispose();
        menu.Dispose();
        timer.Dispose();
        if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
    }
}

// ---- what the window and the menu need from the running program ----
internal interface ICornersHost
{
    void Changed();                  // a setting changed: save it, update the tray icon and the window
    bool StartsAtSignIn { get; }
    void SetStartAtSignIn(bool on);
    void Quit();
}

// For the pictures and the self-test: shows the real settings, changes nothing on disk.
internal sealed class ReadOnlyHost : ICornersHost
{
    public void Changed() { }
    public bool StartsAtSignIn
    {
        get { return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Nour Corners.lnk")); }
    }
    public void SetStartAtSignIn(bool on) { }
    public void Quit() { }
}

// ---- the Nour look: Nour PDF's Light and Dark palettes, following Windows' light or dark apps setting ----
internal sealed class Look
{
    public readonly bool Dark;
    public readonly Color Window, Panel, Inset, InsetHover, Quiet, Border, Strong, Text, Muted, IconInk,
        Accent, AccentHover, AccentText, Screen, ScreenEdge, Stand, Glow, Idle, Empty;

    public static readonly Look Light = new Look(false), DarkLook = new Look(true);

    private Look(bool dark)
    {
        Dark = dark;
        if (dark)
        {   // Nour PDF "Dark"
            Window = Rgb(0x323232); Panel = Rgb(0x2a2a2a); Inset = Rgb(0x3d3d3d); InsetHover = Rgb(0x474747); Quiet = Rgb(0x3a3a3a);
            Border = Rgb(0x474747); Strong = Rgb(0x5e5e5e); Text = Rgb(0xe1e1e1); Muted = Rgb(0xa0a0a0); IconInk = Rgb(0xd6d6d6);
            Accent = Rgb(0x378ef0); AccentHover = Rgb(0x4b9cf5); AccentText = Color.White;
            Screen = Rgb(0x1e1e1e); ScreenEdge = Rgb(0x5e5e5e); Stand = Rgb(0x474747); Idle = Rgb(0x6b6b6b); Empty = Rgb(0x333333);
        }
        else
        {   // Nour PDF "Light" (Nour Standard)
            Window = Rgb(0xffffff); Panel = Rgb(0xf1f3f5); Inset = Rgb(0xe8ebee); InsetHover = Rgb(0xdde1e5); Quiet = Rgb(0xeceef1);
            Border = Rgb(0xd3d8dd); Strong = Rgb(0xb7bdc3); Text = Rgb(0x2a2f35); Muted = Rgb(0x6b727a); IconInk = Rgb(0x3a4047);
            Accent = Rgb(0x8f959b); AccentHover = Rgb(0x9aa0a6); AccentText = Color.White;
            Screen = Rgb(0xffffff); ScreenEdge = Rgb(0xb7bdc3); Stand = Rgb(0xd3d8dd); Idle = Rgb(0xb7bdc3); Empty = Rgb(0xeceef1);
        }
        Glow = Color.FromArgb(255, 122, 89);   // the lit corner of the tray icon
    }

    public static Look Current { get { return AppsAreDark() ? DarkLook : Light; } }

    private static bool AppsAreDark()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                return value is int && (int)value == 0;
            }
        }
        catch (System.Security.SecurityException) { return false; }
    }

    public static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

    private static Color Rgb(int v) { return Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255); }
}

// ---- fonts: Inter (inside the program, as in Nour PDF) for everything, Georgia for titles ----
internal static class Fonts
{
    private static readonly PrivateFontCollection inside = new PrivateFontCollection();
    private static readonly Dictionary<string, Font> made = new Dictionary<string, Font>();
    public static FontFamily Ui, Serif;

    public static void Load()
    {
        if (Ui != null) return;
        foreach (string name in new[] { "Inter-Regular.ttf", "Inter-Bold.ttf" })
        {
            try
            {
                using (var stream = typeof(Fonts).Assembly.GetManifestResourceStream(name))
                {
                    if (stream == null) continue;
                    var data = new byte[stream.Length];
                    int read = 0;
                    while (read < data.Length)
                    {
                        int n = stream.Read(data, read, data.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    IntPtr memory = Marshal.AllocCoTaskMem(data.Length);   // kept for as long as the program runs
                    Marshal.Copy(data, 0, memory, data.Length);
                    inside.AddMemoryFont(memory, data.Length);
                    uint count;
                    Native.AddFontMemResourceEx(memory, (uint)data.Length, IntPtr.Zero, out count);   // the menu draws with GDI
                }
            }
            catch (Exception error) { NourCorners.Log(error); }
        }
        Ui = inside.Families.Length > 0 ? inside.Families[0] : (Installed("Segoe UI") ?? FontFamily.GenericSansSerif);
        Serif = Installed("Georgia") ?? Ui;
    }

    private static FontFamily Installed(string name)
    {
        foreach (var family in FontFamily.Families) if (family.Name == name) return family;
        return null;
    }

    // sizes in pixels (window units)
    public static Font UiFont(float px, FontStyle style = FontStyle.Regular) { return Get(Ui, px, style); }
    public static Font SerifFont(float px) { return Get(Serif, px, FontStyle.Regular); }

    private static Font Get(FontFamily family, float px, FontStyle style)
    {
        if (!family.IsStyleAvailable(style)) style = FontStyle.Regular;
        string key = family.Name + "|" + px.ToString(CultureInfo.InvariantCulture) + "|" + style;
        Font font;
        if (!made.TryGetValue(key, out font)) made[key] = font = new Font(family, px, style, GraphicsUnit.Pixel);
        return font;
    }
}

// ---- drawing: rounded boxes, and text placed by its middle so it sits centred in pills and rows ----
internal static class Ink
{
    private static readonly StringFormat Typo = Typographic();

    private static StringFormat Typographic()
    {
        var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        return format;
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color color)
    {
        using (var path = Round(r, radius))
        using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
    }

    public static void Stroke(Graphics g, RectangleF r, float radius, Color color, float width)
    {
        r.Inflate(-width / 2, -width / 2);
        using (var path = Round(r, Math.Max(0, radius - width / 2)))
        using (var pen = new Pen(color, width)) g.DrawPath(pen, path);
    }

    public static float Width(Graphics g, string text, Font font)
    {
        return g.MeasureString(text, font, PointF.Empty, Typo).Width;
    }

    // y is the middle of a capital letter: half its height above the baseline
    public static void Middle(Graphics g, string text, Font font, Color color, float x, float y)
    {
        var family = font.FontFamily;
        float ascent = font.Size * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style);
        using (var brush = new SolidBrush(color)) g.DrawString(text, font, brush, x, y + font.Size * 0.36f - ascent, Typo);
    }

    public static void Center(Graphics g, string text, Font font, Color color, float cx, float y)
    {
        Middle(g, text, font, color, cx - Width(g, text, font) / 2, y);
    }

    public static void Right(Graphics g, string text, Font font, Color color, float right, float y)
    {
        Middle(g, text, font, color, right - Width(g, text, font), y);
    }

    // spaced capitals, as the small labels in Nour PDF
    public static void Caps(Graphics g, string text, Font font, Color color, float x, float y, float spacing)
    {
        foreach (char ch in text)
        {
            string one = ch.ToString();
            Middle(g, one, font, color, x, y);
            x += Width(g, one, font) + spacing;
        }
    }

    public static float CapsWidth(Graphics g, string text, Font font, float spacing)
    {
        float w = 0;
        foreach (char ch in text) w += Width(g, ch.ToString(), font) + spacing;
        return Math.Max(0, w - spacing);
    }
}

// ---- the window's picture and what each spot in it does; sizes in window units (96 per inch) ----
internal sealed class CornersView
{
    public const float W = 840, H = 620;
    private const float M = 36;             // margin round the edge
    private const float HeaderBottom = 112; // above this, dragging moves the window
    private static readonly int[] Waits = { 0, 150, 250, 500, 1000 };
    private static readonly string[] WaitLabels = { "No wait", "150 ms", "250 ms", "500 ms", "1 s" };
    private static readonly string[] StateLabels = { "On", "Paused" };

    private sealed class Spot { public RectangleF Area; public string Id; }

    private readonly Settings settings;
    private readonly ICornersHost host;
    private readonly List<Spot> spots = new List<Spot>();
    public Look Look = Look.Current;
    public int Corner;                      // the corner being set
    public string Hover;                    // the spot under the mouse
    public Action Repaint = delegate { };
    public Action CloseWindow = delegate { };

    public CornersView(Settings settings, ICornersHost host)
    {
        this.settings = settings;
        this.host = host;
    }

    public string SpotAt(float x, float y)
    {
        for (int i = spots.Count - 1; i >= 0; i--) if (spots[i].Area.Contains(x, y)) return spots[i].Id;
        return null;
    }

    public bool MovesWindow(float x, float y) { return y < HeaderBottom && SpotAt(x, y) == null; }

    public void Click(string id)
    {
        if (id == null) return;
        int colon = id.IndexOf(':');
        string kind = colon < 0 ? id : id.Substring(0, colon), value = colon < 0 ? "" : id.Substring(colon + 1);
        switch (kind)
        {
            case "close":
            case "done": CloseWindow(); return;
            case "quit": host.Quit(); return;
            case "corner": Corner = int.Parse(value, CultureInfo.InvariantCulture); break;
            case "action": settings.Corners[Corner] = value; host.Changed(); break;
            case "state": settings.Paused = value == "1"; host.Changed(); break;
            case "wait": settings.DelayMs = Waits[int.Parse(value, CultureInfo.InvariantCulture)]; host.Changed(); break;
            case "fullscreen": settings.SkipFullScreen = !settings.SkipFullScreen; host.Changed(); break;
            case "signin": host.SetStartAtSignIn(!host.StartsAtSignIn); host.Changed(); break;
        }
        Repaint();
    }

    // keys: ↑ ↓ change the action, ← → and Tab the corner (across the top, then the bottom)
    public void Step(int actions, int corners)
    {
        if (corners != 0)
        {
            int n = Settings.Order.Length, i = Array.IndexOf(Settings.Order, Corner);
            Corner = Settings.Order[((i + corners) % n + n) % n];
        }
        if (actions != 0)
        {
            int i = 0;
            for (int a = 0; a < Actions.All.Length; a++) if (Actions.All[a][0] == settings.Corners[Corner]) i = a;
            i = Math.Max(0, Math.Min(Actions.All.Length - 1, i + actions));
            settings.Corners[Corner] = Actions.All[i][0];
            host.Changed();
        }
        Repaint();
    }

    public void Render(Graphics g)
    {
        spots.Clear();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var back = new SolidBrush(Look.Window)) g.FillRectangle(back, 0, 0, W, H);
        Font caps = Fonts.UiFont(11), body = Fonts.UiFont(13), small = Fonts.UiFont(12);

        // the title, as in Nour PDF: spaced capitals, the serif name of the page, one line on what it does
        Ink.Caps(g, "NOUR CORNERS · HOT CORNERS FOR WINDOWS", caps, Look.Muted, M, 38, 1.9f);
        Ink.Middle(g, "Hot Corners", Fonts.SerifFont(29), Look.Text, M - 1, 67);
        Ink.Middle(g, settings.Paused
            ? "Paused: nothing happens until you switch Nour Corners on again."
            : CornersApp.TouchStatus ?? "Hover with the mouse, or swipe diagonally in from a corner or down from the top centre.",
            body, Look.Muted, M, 95);
        var close = new RectangleF(W - M - 34, 30, 34, 34);
        RoundButton(g, close, "close");
        Segmented(g, "state", StateLabels, settings.Paused ? 1 : 0, close.Left - 10 - SegmentedWidth(g, StateLabels), 30);

        // left: a screen with its four corners and the middle of its top edge
        var panel = new RectangleF(M, 128, 420, 314);
        Ink.Fill(g, panel, 14, Look.Panel);
        Ink.Stroke(g, panel, 14, Look.Border, 1);
        var screen = new RectangleF(panel.X + 42, panel.Y + 20, 336, 232);
        float mid = screen.X + screen.Width / 2;
        Ink.Fill(g, new RectangleF(mid - 20, screen.Bottom, 40, 18), 0, Look.Stand);
        Ink.Fill(g, new RectangleF(mid - 64, screen.Bottom + 16, 128, 8), 4, Look.Stand);
        using (var outline = Ink.Round(screen, 12))
        {
            using (var fill = new SolidBrush(Look.Screen)) g.FillPath(fill, outline);
            var saved = g.Save();
            g.SetClip(outline, CombineMode.Intersect);
            for (int c = 0; c < Settings.CornerNames.Length; c++) Glow(g, screen, c);
            g.Restore(saved);
            using (var pen = new Pen(Look.ScreenEdge, 1.5f)) g.DrawPath(pen, outline);
        }
        // three rows of labels: the top centre just under its light, then the top corners, then the bottom ones.
        // Two long names in one row share it, each shortened with "…" (the list on the right shows it whole)
        float room = screen.Width - 40 - 24;
        for (int c = 0; c < 4; c++)
        {
            float mine = LabelWidth(g, c), other = LabelWidth(g, c ^ 1);
            float limit = mine + other <= room ? mine : Math.Max(room / 2, room - other);
            CornerLabel(g, screen, c, c < 2 ? screen.Top + 88 : screen.Bottom - 50 - 32, limit);
            Add(new RectangleF(c % 2 == 0 ? screen.X : mid, c < 2 ? screen.Y : screen.Y + screen.Height / 2,
                screen.Width / 2, screen.Height / 2), "corner:" + c);
        }
        float centreWidth = Math.Max(170, CornerLabel(g, screen, Settings.TopCentre, screen.Top + 40, room) + 16);
        Add(new RectangleF(mid - centreWidth / 2, screen.Y, centreWidth, 80), "corner:" + Settings.TopCentre);
        Ink.Center(g, "Click a corner or the top centre to choose what it does.", small, Look.Muted, panel.X + panel.Width / 2, panel.Bottom - 22);

        // right: what the chosen corner does
        float x0 = panel.Right + 28, cw = W - M - x0;
        Ink.Caps(g, Settings.Place(Corner).ToUpperInvariant(), caps, Look.Muted, x0, 138, 1.9f);
        float y = 152;
        foreach (var a in Actions.All)
        {
            var row = new RectangleF(x0, y, cw, 26);
            string spot = "action:" + a[0];
            bool chosen = settings.Corners[Corner] == a[0];
            if (chosen) Ink.Fill(g, row, 8, Look.Accent);
            else if (Hover == spot) Ink.Fill(g, row, 8, Look.Quiet);
            Ink.Middle(g, Actions.Name(a[0]), body, chosen ? Look.AccentText : Look.Text, row.X + 12, row.Y + 13);
            string detail = Actions.Detail(a[0]);
            if (detail.Length > 0)
                Ink.Right(g, detail, small, chosen ? Color.FromArgb(215, Look.AccentText) : Look.Muted, row.Right - 12, row.Y + 13);
            Add(row, spot);
            y += 27.8f;
        }

        // the wait, and the two switches
        Ink.Caps(g, "WAIT IN THE CORNER", caps, Look.Muted, M, 468, 1.9f);
        Segmented(g, "wait", WaitLabels, Array.IndexOf(Waits, settings.DelayMs), M, 484);
        Check(g, "fullscreen", "Off while a full-screen app is open", settings.SkipFullScreen, x0, 476);
        Check(g, "signin", "Start at sign-in", host.StartsAtSignIn, x0, 506);

        // footer
        float fy = H - M - 38;
        Ink.Middle(g, "Closing this window keeps Nour Corners running in the taskbar corner.", small, Look.Muted, M, fy + 19);
        float doneWidth = Ink.Width(g, "Done", body) + 56;
        var done = new RectangleF(W - M - doneWidth, fy, doneWidth, 38);
        Pill(g, done, "Done", "done", true);
        float quitWidth = Ink.Width(g, "Quit Nour Corners", body) + 44;
        Pill(g, new RectangleF(done.X - 10 - quitWidth, fy, quitWidth, 38), "Quit Nour Corners", "quit", false);
    }

    private void Add(RectangleF area, string id) { spots.Add(new Spot { Area = area, Id = id }); }

    // a corner's light is a quarter circle; the top centre's a smaller half circle on the top edge
    private void Glow(Graphics g, RectangleF screen, int c)
    {
        bool centre = c == Settings.TopCentre;
        float x = centre ? screen.X + screen.Width / 2 : c % 2 == 0 ? screen.Left : screen.Right;
        float y = c < 2 || centre ? screen.Top : screen.Bottom;
        float r = centre ? 30 : 36, halo = centre ? 50 : 60;
        bool used = settings.Corners[c] != "none", picked = c == Corner, hovered = Hover == "corner:" + c;
        Color color = !used ? Look.Empty : settings.Paused ? Look.Idle : Look.Glow;
        if (used)
            using (var glow = new SolidBrush(Color.FromArgb(picked ? 70 : hovered ? 50 : 34, color)))
                g.FillEllipse(glow, x - halo, y - halo, halo * 2, halo * 2);
        int alpha = !used || picked ? 255 : hovered ? 225 : 175;
        using (var dot = new SolidBrush(Color.FromArgb(alpha, color))) g.FillEllipse(dot, x - r, y - r, r * 2, r * 2);
    }

    private float LabelWidth(Graphics g, int c)
    {
        string name = Settings.CornerNames[c].Replace('-', ' ').ToUpperInvariant();
        return Math.Max(Ink.CapsWidth(g, name, Fonts.UiFont(10), 1.6f), Ink.Width(g, Actions.Name(settings.Corners[c]), Fonts.UiFont(13)));
    }

    // too wide: drop words from the end (letters, for one long word) and add "…"
    private static string Shorten(Graphics g, string text, Font font, float maxWidth)
    {
        if (Ink.Width(g, text, font) <= maxWidth) return text;
        string cut = text;
        while (cut.Length > 1)
        {
            int space = cut.LastIndexOf(' ');
            cut = (space > 0 ? cut.Substring(0, space) : cut.Substring(0, cut.Length - 1)).TrimEnd();
            if (Ink.Width(g, cut + "…", font) <= maxWidth) break;
        }
        return cut + "…";
    }

    // the spot's name in small capitals over what it does; returns the label's width
    private float CornerLabel(Graphics g, RectangleF screen, int c, float y, float maxWidth)
    {
        bool centre = c == Settings.TopCentre, left = c % 2 == 0 && !centre, picked = c == Corner;
        string name = Settings.CornerNames[c].Replace('-', ' ').ToUpperInvariant();
        Font caps = Fonts.UiFont(10), text = Fonts.UiFont(13);
        string action = Shorten(g, Actions.Name(settings.Corners[c]), text, maxWidth);
        float capsWidth = Ink.CapsWidth(g, name, caps, 1.6f), textWidth = Ink.Width(g, action, text);
        float w = Math.Max(capsWidth, textWidth);
        float x = centre ? screen.X + (screen.Width - w) / 2 : left ? screen.Left + 20 : screen.Right - 20 - w;
        if (picked)
        {
            var chip = new RectangleF(x - 10, y - 6, w + 20, 44);
            Ink.Fill(g, chip, 10, Look.Window);
            Ink.Stroke(g, chip, 10, Look.Accent, 1.5f);
        }
        float capsX = centre ? x + (w - capsWidth) / 2 : left ? x : x + w - capsWidth;
        float textX = centre ? x + (w - textWidth) / 2 : left ? x : x + w - textWidth;
        Ink.Caps(g, name, caps, picked ? Look.Text : Look.Muted, capsX, y + 6, 1.6f);
        Ink.Middle(g, action, text, settings.Corners[c] == "none" ? Look.Muted : Look.Text, textX, y + 24);
        return w;
    }

    private static float SegmentedWidth(Graphics g, string[] labels)
    {
        float w = 4;
        foreach (var label in labels) w += Ink.Width(g, label, Fonts.UiFont(13)) + 28 + 2;
        return w;
    }

    // Nour PDF's switch: a grey tray, the chosen part filled
    private void Segmented(Graphics g, string id, string[] labels, int chosen, float x, float y)
    {
        Font font = Fonts.UiFont(13);
        Ink.Fill(g, new RectangleF(x, y, SegmentedWidth(g, labels), 34), 12, Look.Inset);
        float ix = x + 3;
        for (int i = 0; i < labels.Length; i++)
        {
            float w = Ink.Width(g, labels[i], font) + 28;
            var r = new RectangleF(ix, y + 3, w, 28);
            string spot = id + ":" + i;
            if (i == chosen) Ink.Fill(g, r, 9, Look.Accent);
            else if (Hover == spot) Ink.Fill(g, r, 9, Look.InsetHover);
            Ink.Middle(g, labels[i], font, i == chosen ? Look.AccentText : Look.Text, r.X + 14, r.Y + 14);
            Add(r, spot);
            ix += w + 2;
        }
    }

    private void RoundButton(Graphics g, RectangleF r, string id)
    {
        using (var brush = new SolidBrush(Hover == id ? Look.InsetHover : Look.Inset)) g.FillEllipse(brush, r);
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, u = 5;
        using (var pen = new Pen(Look.IconInk, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(pen, cx - u, cy - u, cx + u, cy + u);
            g.DrawLine(pen, cx - u, cy + u, cx + u, cy - u);
        }
        Add(r, id);
    }

    private void Pill(Graphics g, RectangleF r, string text, string id, bool main)
    {
        bool hovered = Hover == id;
        if (main) Ink.Fill(g, r, r.Height / 2, hovered ? Look.AccentHover : Look.Accent);
        else
        {
            Ink.Fill(g, r, r.Height / 2, hovered ? Look.Quiet : Look.Window);
            Ink.Stroke(g, r, r.Height / 2, Look.Border, 1);
        }
        Ink.Center(g, text, Fonts.UiFont(13), main ? Look.AccentText : Look.Text, r.X + r.Width / 2, r.Y + r.Height / 2);
        Add(r, id);
    }

    private void Check(Graphics g, string id, string text, bool on, float x, float cy)
    {
        Font font = Fonts.UiFont(13);
        var box = new RectangleF(x, cy - 9, 18, 18);
        bool hovered = Hover == id;
        if (on)
        {
            Ink.Fill(g, box, 5, hovered ? Look.AccentHover : Look.Accent);
            using (var pen = new Pen(Look.AccentText, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(x + 4.5f, cy + 0.2f), new PointF(x + 7.8f, cy + 3.5f), new PointF(x + 13.6f, cy - 3.6f) });
        }
        else
        {
            Ink.Fill(g, box, 5, Look.Window);
            Ink.Stroke(g, box, 5, hovered ? Look.Accent : Look.Strong, 1.3f);
        }
        Ink.Middle(g, text, font, Look.Text, x + 28, cy);
        Add(new RectangleF(x - 4, cy - 13, 36 + Ink.Width(g, text, font), 26), id);
    }
}

// ---- the window: no Windows title bar, the whole of it drawn by CornersView; Windows 11 rounds it and adds the shadow ----
internal sealed class CornersWindow : Form
{
    private readonly CornersView view;
    private float scale = 1;
    private string pressed;

    public CornersWindow(CornersView view)
    {
        this.view = view;
        Text = "Nour Corners";
        FormBorderStyle = FormBorderStyle.FixedSingle;   // keeps the shadow, the rounded corners and the taskbar button
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = view.Look.Window;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch (ArgumentException) { }
        view.Repaint = Invalidate;
        view.CloseWindow = Close;
    }

    public void UseLook(Look look)
    {
        view.Look = look;
        BackColor = look.Window;
        if (IsHandleCreated)
        {
            Native.SetDwm(Handle, 20, look.Dark ? 1 : 0);              // dark frame
            Native.SetDwm(Handle, 33, 2);                             // rounded corners
            Native.SetDwm(Handle, 34, Look.ColorRef(look.Border));    // the thin edge in the look's border colour
        }
        Invalidate();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        UseLook(view.Look);
        // the size of the window at the screen's scale, in the middle of the screen the mouse is on
        Point mouse = Cursor.Position;
        scale = Native.DpiAt(mouse) / 96f;
        int w = (int)Math.Round(CornersView.W * scale), h = (int)Math.Round(CornersView.H * scale);
        Rectangle area = Screen.FromPoint(mouse).WorkingArea;
        Native.Place(Handle, area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x0083:   // WM_NCCALCSIZE: no title bar or frame, the window is all ours
                if (m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
                break;
            case 0x0084:   // WM_NCHITTEST: the title area moves the window
            {
                long l = m.LParam.ToInt64();
                Point p = PointToClient(new Point(unchecked((short)l), unchecked((short)(l >> 16))));
                m.Result = new IntPtr(view.MovesWindow(p.X / scale, p.Y / scale) ? 2 : 1);
                return;
            }
            case 0x0086:   // WM_NCACTIVATE: don't paint a Windows frame over ours
                m.LParam = new IntPtr(-1);
                break;
            case 0x02E0:   // WM_DPICHANGED: moved to a screen with another scale
                scale = (m.WParam.ToInt64() & 0xFFFF) / 96f;
                Native.PlaceAt(Handle, m.LParam);
                Invalidate();
                m.Result = IntPtr.Zero;
                return;
        }
        base.WndProc(ref m);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.ScaleTransform(scale, scale);
        view.Render(e.Graphics);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        string spot = view.SpotAt(e.X / scale, e.Y / scale);
        if (spot != view.Hover) { view.Hover = spot; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (view.Hover != null) { view.Hover = null; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) pressed = view.SpotAt(e.X / scale, e.Y / scale);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        string spot = view.SpotAt(e.X / scale, e.Y / scale);
        if (spot != null && spot == pressed) view.Click(spot);
        pressed = null;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
            case Keys.Enter: Close(); return true;
            case Keys.Up: view.Step(-1, 0); return true;
            case Keys.Down: view.Step(1, 0); return true;
            case Keys.Left:
            case Keys.Shift | Keys.Tab: view.Step(0, -1); return true;
            case Keys.Right:
            case Keys.Tab: view.Step(0, 1); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

// ---- the quick menu on the tray icon (right click), in the same look as the window ----
internal static class TrayMenu
{
    public static void Build(ContextMenuStrip menu, Settings settings, ICornersHost host, Action open)
    {
        float scale = Native.DpiAt(Cursor.Position) / 96f;
        var renderer = new MenuLook(Look.Current, scale);
        Font font = Fonts.UiFont(13 * scale);
        menu.Renderer = renderer;
        menu.Font = font;
        menu.Items.Clear();
        var title = Choice("Open Nour Corners…", false, open);
        title.Font = Fonts.UiFont(13 * scale, FontStyle.Bold);
        menu.Items.Add(title);
        menu.Items.Add(new ToolStripSeparator());
        foreach (int c in Settings.Order)
        {
            int corner = c;
            var item = new ToolStripMenuItem(Settings.Place(c) + ":  " + Actions.Name(settings.Corners[c]));
            foreach (var action in Actions.All)
            {
                string key = action[0];
                item.DropDownItems.Add(Choice(action[1], settings.Corners[corner] == key, () =>
                {
                    settings.Corners[corner] = key;
                    host.Changed();
                }));
            }
            Dress(item, renderer, font);
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        var delay = new ToolStripMenuItem("Wait in the corner");
        foreach (var ms in new[] { 0, 150, 250, 500, 1000 })
        {
            int value = ms;
            string label = ms == 0 ? "No wait" : ms == 1000 ? "1 second" : ms + " ms" + (ms == 250 ? " (default)" : "");
            delay.DropDownItems.Add(Choice(label, settings.DelayMs == ms, () => { settings.DelayMs = value; host.Changed(); }));
        }
        Dress(delay, renderer, font);
        menu.Items.Add(delay);
        menu.Items.Add(Choice("Off while a full-screen app is open", settings.SkipFullScreen, () =>
        {
            settings.SkipFullScreen = !settings.SkipFullScreen;
            host.Changed();
        }));
        menu.Items.Add(Choice("Pause hot corners", settings.Paused, () =>
        {
            settings.Paused = !settings.Paused;
            host.Changed();
        }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Choice("Start at sign-in", host.StartsAtSignIn, () =>
        {
            host.SetStartAtSignIn(!host.StartsAtSignIn);
            host.Changed();
        }));
        menu.Items.Add(Choice("Close Nour Corners", false, host.Quit));
    }

    // Windows 11 rounds the menu's corners and draws its edge in the look's border colour
    public static void Round(ToolStripDropDown dropDown)
    {
        Native.SetDwm(dropDown.Handle, 33, 3);
        Native.SetDwm(dropDown.Handle, 34, Look.ColorRef(Look.Current.Border));
    }

    private static void Dress(ToolStripMenuItem item, ToolStripRenderer renderer, Font font)
    {
        item.DropDown.Renderer = renderer;
        item.DropDown.Font = font;
        var dropDown = item.DropDown;
        dropDown.Opened += (s, e) => Round(dropDown);
    }

    private static ToolStripMenuItem Choice(string text, bool isChecked, Action click)
    {
        var item = new ToolStripMenuItem(text) { Checked = isChecked };
        item.Click += (s, e) => click();
        return item;
    }
}

internal sealed class MenuLook : ToolStripRenderer
{
    private readonly Look look;
    private readonly float scale;

    public MenuLook(Look look, float scale)
    {
        this.look = look;
        this.scale = scale;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using (var brush = new SolidBrush(look.Window)) e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using (var pen = new Pen(look.Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Ink.Fill(e.Graphics, new RectangleF(4 * scale, 1, e.Item.Width - 8 * scale, e.Item.Height - 2), 6 * scale, look.Quiet);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? look.Text : look.Muted;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using (var pen = new Pen(look.Border)) e.Graphics.DrawLine(pen, 10 * scale, y, e.Item.Width - 10 * scale, y);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Rectangle r = e.ImageRectangle;
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, u = 4 * scale;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(look.Text, 1.6f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            e.Graphics.DrawLines(pen, new[] { new PointF(cx - u, cy), new PointF(cx - u / 3, cy + u * 0.8f), new PointF(cx + u, cy - u * 0.8f) });
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = look.Muted;
        base.OnRenderArrow(e);
    }
}

// ---- pictures for checking the look; nothing is saved and no tray icon appears ----
internal static class Pictures
{
    private static readonly string SettingsFile = Path.Combine(NourCorners.Folder, "settings.txt");

    public static string Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // --screenshot FILE [--scale 2] [--look light|dark] [--corner 0-4] [--hover SPOT] [--paused] [--spots a,b,c,d,e]: drawn off screen
    public static int Offscreen(string[] args, string file)
    {
        float scale = float.Parse(Value(args, "--scale") ?? "1", CultureInfo.InvariantCulture);
        var settings = Settings.Load(SettingsFile);
        if (Array.IndexOf(args, "--paused") >= 0) settings.Paused = true;
        // --spots a,b,c,d,e: actions for top-left, top-right, bottom-left, bottom-right, top centre (only for the picture)
        string spots = Value(args, "--spots");
        if (spots != null)
        {
            string[] keys = spots.Split(',');
            for (int c = 0; c < keys.Length && c < settings.Corners.Length; c++)
                if (Actions.IsKnown(keys[c])) settings.Corners[c] = keys[c];
        }
        var view = new CornersView(settings, new ReadOnlyHost());
        string look = Value(args, "--look");
        if (look == "light") view.Look = Look.Light;
        else if (look == "dark") view.Look = Look.DarkLook;
        view.Corner = int.Parse(Value(args, "--corner") ?? "0", CultureInfo.InvariantCulture);
        view.Hover = Value(args, "--hover");
        using (var bitmap = new Bitmap((int)Math.Round(CornersView.W * scale), (int)Math.Round(CornersView.H * scale)))
        using (var g = Graphics.FromImage(bitmap))
        {
            g.ScaleTransform(scale, scale);
            view.Render(g);
            bitmap.Save(file, ImageFormat.Png);
        }
        return 0;
    }

    // --window-shot FILE / --menu-shot FILE: shows the real window or menu for a moment and saves what the screen shows
    public static int OnScreen(string file, bool menuOnly)
    {
        var settings = Settings.Load(SettingsFile);
        var host = new ReadOnlyHost();
        var context = new ApplicationContext();
        CornersWindow window = null;
        ContextMenuStrip menu = null;
        if (menuOnly)
        {
            menu = new ContextMenuStrip();
            TrayMenu.Build(menu, settings, host, delegate { });
            var shown = menu;
            menu.Opened += (s, e) => TrayMenu.Round(shown);
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            menu.Show(new Point(area.Left + area.Width / 2, area.Top + area.Height / 4));
        }
        else
        {
            window = new CornersWindow(new CornersView(settings, host)) { TopMost = true, ShowInTaskbar = false };
            window.Show();
        }
        var timer = new Timer { Interval = 900 };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            Rectangle r = menuOnly ? menu.Bounds : window.Bounds;
            int pad = (int)(20 * Native.DpiAt(r.Location) / 96f);
            r.Inflate(pad, pad);
            using (var bitmap = new Bitmap(r.Width, r.Height))
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                bitmap.Save(file, ImageFormat.Png);
            }
            if (menu != null) menu.Close();
            if (window != null) window.Close();
            context.ExitThread();
        };
        timer.Start();
        Application.Run(context);
        return 0;
    }
}

// ---- the tray picture: a little screen with a lit corner ----
internal static class TrayIcon
{
    public static bool LightTaskbar()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object value = key == null ? null : key.GetValue("SystemUsesLightTheme");
                return value is int && (int)value == 1;
            }
        }
        catch (System.Security.SecurityException) { return false; }
    }

    public static Bitmap Draw(bool paused, bool light, int size, Color? outline = null)
    {
        var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size / 32f, size / 32f);
            var frame = new RectangleF(3, 5, 26, 22);
            using (var path = Rounded(frame, 4))
            {
                // the lit corner, kept inside the screen's rounded outline
                g.SetClip(path);
                var accent = paused ? Color.FromArgb(150, 150, 160) : Color.FromArgb(255, 122, 89);
                using (var brush = new SolidBrush(accent)) g.FillEllipse(brush, frame.Left - 13, frame.Top - 13, 26, 26);
                g.ResetClip();
                var line = outline ?? (light ? Color.FromArgb(40, 38, 46) : Color.FromArgb(242, 237, 243));
                using (var pen = new Pen(line, 2.4f)) g.DrawPath(pen, path);
            }
            if (paused)
            {
                var line = light ? Color.FromArgb(40, 38, 46) : Color.FromArgb(242, 237, 243);
                using (var brush = new SolidBrush(line))
                {
                    g.FillRectangle(brush, 17, 12, 3, 9);
                    g.FillRectangle(brush, 22, 12, 3, 9);
                }
            }
        }
        return bitmap;
    }

    public static Icon Make(bool paused, bool light, int size, out IntPtr handle)
    {
        using (var bitmap = Draw(paused, light, size))
        {
            handle = bitmap.GetHicon();
            return Icon.FromHandle(handle);
        }
    }

    // A .ico for the program file's own icon: classic 32-bit bitmaps, plus a PNG for the 256 px size.
    public static void WriteIco(string file)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var images = new List<byte[]>();
        foreach (int size in sizes)
            using (var bitmap = Draw(false, false, size, Color.FromArgb(128, 120, 140)))
            using (var stream = new MemoryStream())
            {
                if (size >= 256) bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                else WriteDib(bitmap, new BinaryWriter(stream));
                images.Add(stream.ToArray());
            }
        using (var output = new BinaryWriter(File.Create(file)))
        {
            output.Write((short)0);
            output.Write((short)1);
            output.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                output.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                output.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                output.Write((byte)0);
                output.Write((byte)0);
                output.Write((short)1);
                output.Write((short)32);
                output.Write(images[i].Length);
                output.Write(offset);
                offset += images[i].Length;
            }
            foreach (var image in images) output.Write(image);
        }
    }

    // an icon entry the old way: BITMAPINFOHEADER, BGRA rows bottom-up, then an empty AND mask
    private static void WriteDib(Bitmap bitmap, BinaryWriter output)
    {
        int size = bitmap.Width, maskRow = (size + 31) / 32 * 4;
        output.Write(40);
        output.Write(size);
        output.Write(size * 2);
        output.Write((short)1);
        output.Write((short)32);
        output.Write(0);
        output.Write(size * size * 4 + maskRow * size);
        output.Write(0); output.Write(0); output.Write(0); output.Write(0);
        var data = bitmap.LockBits(new Rectangle(0, 0, size, size), System.Drawing.Imaging.ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[size * 4];
            for (int y = size - 1; y >= 0; y--)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                output.Write(row);
            }
        }
        finally { bitmap.UnlockBits(data); }
        output.Write(new byte[maskRow * size]);
        output.Flush();
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

// ---- Windows calls ----
internal static class Native
{
    public const int VkTab = 0x09;
    private const int VkLWin = 0x5B, VkShift = 0x10;

    public static void UsePhysicalPixels()
    {
        // per-monitor aware, so corners are exact on every screen and scale
        try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }
        catch (EntryPointNotFoundException) { }
        SetProcessDPIAware();
    }

    public static bool Cursor(out Point p)
    {
        POINT raw;
        bool ok = GetCursorPos(out raw);
        p = new Point(raw.X, raw.Y);
        return ok;
    }

    public static Rectangle[] Monitors()
    {
        var found = new List<Rectangle>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref RECT area, IntPtr data) =>
        {
            var info = new MONITORINFO { Size = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (GetMonitorInfo(monitor, ref info))
                found.Add(Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom));
            return true;
        }, IntPtr.Zero);
        return found.ToArray();
    }

    public static bool AnyMouseButtonDown()
    {
        return (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;
    }

    // A game, video or slideshow filling the screen the mouse is on (not the desktop, taskbar or Task View).
    public static bool FullScreenAppAt(Point p)
    {
        int state;
        if (SHQueryUserNotificationState(out state) == 0 && (state == 3 || state == 4)) return true;
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero) return false;
        uint pid;
        GetWindowThreadProcessId(window, out pid);
        try
        {
            using (var process = Process.GetProcessById((int)pid))
                if (string.Equals(process.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase)) return false;
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        IntPtr screen = MonitorFromWindow(window, 2);
        if (screen != MonitorFromPoint(new POINT { X = p.X, Y = p.Y }, 2)) return false;
        var info = new MONITORINFO { Size = Marshal.SizeOf(typeof(MONITORINFO)) };
        RECT r;
        if (!GetMonitorInfo(screen, ref info) || !GetWindowRect(window, out r)) return false;
        return r.Left <= info.Monitor.Left && r.Top <= info.Monitor.Top && r.Right >= info.Monitor.Right && r.Bottom >= info.Monitor.Bottom;
    }

    // Win + key (key 0: the Win key alone), optionally with Shift
    public static void PressWith(int key, bool shift = false)
    {
        var inputs = new List<INPUT> { Key(VkLWin, false) };
        if (shift) inputs.Add(Key(VkShift, false));
        if (key != 0) { inputs.Add(Key(key, false)); inputs.Add(Key(key, true)); }
        if (shift) inputs.Add(Key(VkShift, true));
        inputs.Add(Key(VkLWin, true));
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
    }

    private static INPUT Key(int vk, bool up)
    {
        uint flags = (up ? 2u : 0u) | (vk == VkLWin ? 1u : 0u);
        return new INPUT { Type = 1, Union = new InputUnion { Keyboard = new KEYBDINPUT { Vk = (ushort)vk, Flags = flags } } };
    }

    public static int InputSize { get { return Marshal.SizeOf(typeof(INPUT)); } }

    // the screen's scale where p is (96 = 100 %)
    public static int DpiAt(Point p)
    {
        try
        {
            uint x, y;
            if (GetDpiForMonitor(MonitorFromPoint(new POINT { X = p.X, Y = p.Y }, 2), 0, out x, out y) == 0) return (int)x;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return 96;
    }

    public static void SetDwm(IntPtr window, int attribute, int value)
    {
        try { DwmSetWindowAttribute(window, attribute, ref value, 4); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    // SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED
    public static void Place(IntPtr window, int x, int y, int w, int h) { SetWindowPos(window, IntPtr.Zero, x, y, w, h, 0x4 | 0x10 | 0x20); }

    // the rectangle Windows suggests with WM_DPICHANGED
    public static void PlaceAt(IntPtr window, IntPtr suggested)
    {
        var r = (RECT)Marshal.PtrToStructure(suggested, typeof(RECT));
        SetWindowPos(window, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x4 | 0x10);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint Type; public InputUnion Union; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT Mouse; [FieldOffset(0)] public KEYBDINPUT Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int Dx, Dy; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, ref RECT area, IntPtr data);

    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT r);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("gdi32.dll")] public static extern IntPtr AddFontMemResourceEx(IntPtr data, uint length, IntPtr reserved, out uint fonts);
}

// ---- checks that touch nothing on the desktop: no keys pressed, no files outside %TEMP% ----
internal static class SelfTest
{
    private static void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException("Self-test failed: " + what); }

    public static int Run()
    {
        // two screens side by side, the right one lower: 0..1919 x 0..1079 and 1920..3839 x 200..1279
        var screens = new[] { new Rectangle(0, 0, 1920, 1080), new Rectangle(1920, 200, 1920, 1080) };
        Rectangle at;
        int m;
        Expect(CornerTracker.Find(new Point(0, 0), screens, out at, out m) == 0, "top-left of the left screen");
        Expect(CornerTracker.Find(new Point(1, 2), screens, out at, out m) == 0, "near the top-left corner counts");
        Expect(CornerTracker.Find(new Point(4, 0), screens, out at, out m) == -1, "4 px away is not the corner");
        Expect(CornerTracker.Find(new Point(1919, 0), screens, out at, out m) == 1, "top-right of the left screen (right screen starts lower)");
        Expect(CornerTracker.Find(new Point(1919, 1079), screens, out at, out m) == -1, "bottom-right of the left screen leads onto the right screen");
        Expect(CornerTracker.Find(new Point(1920, 200), screens, out at, out m) == -1, "top-left of the right screen leads onto the left screen");
        Expect(CornerTracker.Find(new Point(3839, 1279), screens, out at, out m) == 3 && m == 1, "bottom-right of the right screen");
        Expect(CornerTracker.Find(new Point(960, 540), screens, out at, out m) == -1, "middle of the screen");

        // the top centre: a stretch of the top edge round the middle, only where the mouse stops
        Expect(CornerTracker.Find(new Point(960, 0), screens, out at, out m) == 4 && m == 0, "top centre of the left screen");
        Expect(CornerTracker.Find(new Point(1000, 1), screens, out at, out m) == 4, "near the top centre counts");
        Expect(CornerTracker.Find(new Point(960, 4), screens, out at, out m) == -1, "4 px down is not the top centre");
        Expect(CornerTracker.Find(new Point(1100, 0), screens, out at, out m) == -1, "far from the middle is not the top centre");
        Expect(CornerTracker.Find(new Point(2880, 200), screens, out at, out m) == 4 && m == 1, "top centre of the right screen");
        var stacked = new[] { new Rectangle(0, 0, 1920, 1080), new Rectangle(0, -1080, 1920, 1080) };
        Expect(CornerTracker.Find(new Point(960, 0), stacked, out at, out m) == -1, "no top centre where a screen sits above");
        Expect(CornerTracker.Find(new Point(960, -1080), stacked, out at, out m) == 4 && m == 1, "the upper screen's top centre");
        Expect(Settings.Order.Length == Settings.CornerNames.Length && Settings.Place(4) == "Top centre"
            && Settings.Place(0) == "Top-left corner", "spot names");

        // waiting, firing once, and firing again only after leaving the corner
        var t = new CornerTracker();
        var one = new[] { new Rectangle(0, 0, 1920, 1080) };
        var swipe = new TouchSwipe();
        for (int i=0; i<5; i++)
        {
            Point from = new Point(i==4 ? 960 : i%2==0 ? 20 : 1900, i==2 || i==3 ? 1060 : 20);
            Point to = new Point(i==4 ? 960 : i%2==0 ? 150 : 1770, from.Y==20 ? 160 : 920);
            swipe.Begin(from, one, 0);
            Expect(swipe.End(to,300)==i && swipe.End(to,310)==-1, "single swipe " + i);
            swipe.Begin(from, one, 0);
            Expect(swipe.End(from,100)==-1, "ignore taps");
            swipe.Begin(from, one, 0);
            Expect(swipe.End(to,900)==-1, "ignore slow drag");
        }
        Expect(t.Update(new Point(0, 0), one, 0, 250) == -1, "not before the wait");
        Expect(t.Update(new Point(0, 0), one, 200, 250) == -1, "still waiting at 200 ms");
        Expect(t.Update(new Point(1, 0), one, 260, 250) == 0, "fires after 250 ms");
        Expect(t.Update(new Point(0, 0), one, 600, 250) == -1, "does not repeat while resting there");
        Expect(t.Update(new Point(10, 10), one, 700, 250) == -1, "nudging a little does not re-arm");
        Expect(t.Update(new Point(0, 0), one, 1500, 250) == -1, "still not re-armed");
        Expect(t.Update(new Point(300, 300), one, 1600, 250) == -1, "leaving the corner");
        Expect(t.Update(new Point(0, 0), one, 1650, 250) == -1, "coming back starts a new wait");
        Expect(t.Update(new Point(0, 0), one, 1900, 250) == 0, "and fires again");
        var quick = new CornerTracker();
        Expect(quick.Update(new Point(1919, 1079), one, 0, 0) == 3, "no wait fires at once");
        var brush = new CornerTracker();
        Expect(brush.Update(new Point(0, 0), one, 0, 250) == -1 && brush.Update(new Point(200, 0), one, 100, 250) == -1
            && brush.Update(new Point(0, 0), one, 300, 250) == -1, "passing through the corner quickly does nothing");
        var top = new CornerTracker();
        Expect(top.Update(new Point(960, 0), one, 0, 250) == -1, "top centre waits too");
        Expect(top.Update(new Point(990, 0), one, 260, 250) == 4, "moving along the top centre keeps the wait, then it fires");
        Expect(top.Update(new Point(1000, 0), one, 400, 250) == -1 && top.Update(new Point(925, 2), one, 800, 250) == -1,
            "moving about in the top centre does not fire it again");
        Expect(top.Update(new Point(1040, 0), one, 900, 250) == -1, "leaving the top centre along the edge");
        Expect(top.Update(new Point(960, 0), one, 950, 250) == -1 && top.Update(new Point(960, 0), one, 1250, 250) == 4,
            "coming back fires it again after the wait");

        // settings survive saving, and a bad file falls back to defaults
        string file = Path.Combine(Path.GetTempPath(), "nour-corners-selftest.txt");
        var s = new Settings { DelayMs = 500, Paused = true, SkipFullScreen = false };
        s.Corners[1] = "desktop";
        s.Corners[3] = "lock";
        s.Corners[4] = "search";
        s.Save(file);
        var back = Settings.Load(file);
        Expect(back.DelayMs == 500 && back.Paused && !back.SkipFullScreen && back.Corners[0] == "taskview"
            && back.Corners[1] == "desktop" && back.Corners[2] == "none" && back.Corners[3] == "lock"
            && back.Corners[4] == "search", "settings round trip");
        File.WriteAllText(file, "TopLeft=explode\nDelayMs=abc\nPaused=maybe\n");
        var bad = Settings.Load(file);
        Expect(bad.Corners[0] == "taskview" && bad.DelayMs == 250 && !bad.Paused, "unknown values are ignored");
        File.WriteAllText(file, "TopLeft=desktop\nTopRight=none\nBottomLeft=none\nBottomRight=none\nDelayMs=250\n");
        var older = Settings.Load(file);
        Expect(older.Corners[0] == "desktop" && older.Corners[4] == "none", "a settings file from before the top centre");
        File.Delete(file);
        Expect(Settings.Load(file).Corners[0] == "taskview", "missing file gives defaults");

        // the key-press structure Windows expects (a wrong size makes SendInput silently do nothing)
        Expect(Native.InputSize == (IntPtr.Size == 8 ? 40 : 28), "SendInput record size is " + Native.InputSize);
        foreach (var a in Actions.All) Expect(Actions.Label(a[0]) == a[1], "action label " + a[0]);

        // the tray picture draws in both taskbar colours
        foreach (bool paused in new[] { false, true })
            foreach (bool light in new[] { false, true })
            {
                IntPtr handle;
                using (var icon = TrayIcon.Make(paused, light, 32, out handle)) Expect(icon.Width == 32, "icon size");
                Native.DestroyIcon(handle);
            }
        Native.Monitors();

        // the window: Inter inside the program, both looks at three screen scales, clicks land where things are drawn
        Fonts.Load();
        Expect(Fonts.Ui.Name == "Inter", "Inter font inside the program (found " + Fonts.Ui.Name + ")");
        var host = new ReadOnlyHost();
        foreach (var look in new[] { Look.Light, Look.DarkLook })
            foreach (float scale in new[] { 1f, 1.25f, 2f })
                using (var bitmap = new Bitmap((int)Math.Round(CornersView.W * scale), (int)Math.Round(CornersView.H * scale)))
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.ScaleTransform(scale, scale);
                    new CornersView(new Settings(), host) { Look = look }.Render(g);
                }
        var crowded = new Settings();
        for (int c = 0; c < crowded.Corners.Length; c++) crowded.Corners[c] = "notifications";   // the longest name everywhere
        using (var bitmap = new Bitmap(16, 16))
        using (var g = Graphics.FromImage(bitmap)) new CornersView(crowded, host) { Corner = 4 }.Render(g);
        var picked = new Settings();
        var view = new CornersView(picked, host);
        using (var bitmap = new Bitmap(16, 16))
        using (var g = Graphics.FromImage(bitmap)) view.Render(g);
        Expect(view.SpotAt(120, 190) == "corner:0" && view.SpotAt(380, 190) == "corner:1"
            && view.SpotAt(120, 330) == "corner:2" && view.SpotAt(380, 330) == "corner:3", "the four corners of the screen picture");
        Expect(view.SpotAt(246, 170) == "corner:4" && view.SpotAt(246, 215) == "corner:4", "the top centre of the screen picture");
        view.Click("corner:3");
        view.Click("action:lock");
        Expect(picked.Corners[3] == "lock" && picked.Corners[0] == "taskview", "an action goes to the chosen corner only");
        view.Click("corner:4");
        view.Click("action:screenshot");
        Expect(picked.Corners[4] == "screenshot" && picked.Corners[3] == "lock", "an action goes to the top centre");
        view.Corner = 0;
        view.Step(0, 1);
        Expect(view.Corner == 4, "Tab goes from the top-left corner to the top centre");
        view.Step(0, -2);
        Expect(view.Corner == 3, "and back round to the bottom-right corner");
        view.Click("wait:3");
        view.Click("state:1");
        view.Click("fullscreen");
        Expect(picked.DelayMs == 500 && picked.Paused && !picked.SkipFullScreen, "wait, pause and full-screen switches");
        Expect(view.MovesWindow(300, 60) && !view.MovesWindow(CornersView.W - 53, 47), "the title moves the window, the close button doesn't");
        Expect(Actions.Name("quicksettings") == "Quick settings" && Actions.Detail("quicksettings") == "Wi-Fi, sound, battery"
            && Actions.Detail("notifications") == "", "action names and details");
        return 0;
    }
}
