// Nour Corners: hot corners for Windows, like GNOME and KDE. Rest the mouse in a screen corner
// for a moment, or swipe there with a finger, and it opens Task View (or another action you pick).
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
            try { int code = SelfTest.Run(); File.WriteAllText(report, "passed" + SelfTest.Notes); return code; }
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
        string touchLog = Pictures.Value(args, "--touch-log");
        if (touchLog != null) return TouchLog.Run(touchLog, int.Parse(Pictures.Value(args, "--seconds") ?? "120", CultureInfo.InvariantCulture));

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
        new[] { "back",          "Back (the page or folder before)" },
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

    // The same shortcuts you would press yourself (Win+Tab, Win+D and so on; Alt+Left for Back).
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
            case "back": Native.PressBack(); break;
        }
    }
}

// ---- settings: %LOCALAPPDATA%\NourCorners\settings.txt ----
internal sealed class Settings
{
    // the four corners, the middle of the top edge, then the middle of the left edge: one action for it where
    // the desktop is under it, another where an app is
    public static readonly string[] CornerNames = { "Top-left", "Top-right", "Bottom-left", "Bottom-right", "Top-centre", "Left edge", "Left edge" };
    public const int TopCentre = 4, LeftEdge = 5, LeftEdgeApps = 6;
    public static readonly int[] Order = { 0, TopCentre, 1, LeftEdge, LeftEdgeApps, 2, 3 };   // across the top, the left edge, the bottom
    public string[] Corners = { "taskview", "none", "none", "none", "none", "none", "none" };

    // "Top-left corner", …, "Top centre", "Left edge on the desktop" and "Left edge over apps"
    public static string Place(int c)
    {
        return c == TopCentre ? "Top centre" : c == LeftEdge ? "Left edge on the desktop" : c == LeftEdgeApps ? "Left edge over apps"
            : CornerNames[c] + " corner";
    }
    public int DelayMs = 250;
    public bool Paused, SkipFullScreen = true;
    public bool Swipes = true;   // finger swipes on the touchscreen do the same as the mouse

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllLines(file, new[]
        {
            "TopLeft=" + Corners[0], "TopRight=" + Corners[1], "BottomLeft=" + Corners[2], "BottomRight=" + Corners[3],
            "TopCentre=" + Corners[TopCentre], "LeftEdge=" + Corners[LeftEdge], "LeftEdgeApps=" + Corners[LeftEdgeApps],
            "DelayMs=" + DelayMs.ToString(CultureInfo.InvariantCulture), "Paused=" + Paused, "SkipFullScreen=" + SkipFullScreen,
            "Swipes=" + Swipes
        });
    }

    public static Settings Load(string file)
    {
        var s = new Settings();
        string[] lines;
        try { lines = File.ReadAllLines(file); }
        catch (IOException) { return s; }
        catch (UnauthorizedAccessException) { return s; }
        string[] keys = { "TopLeft", "TopRight", "BottomLeft", "BottomRight", "TopCentre", "LeftEdge", "LeftEdgeApps" };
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
            else if (name == "Swipes" && bool.TryParse(value, out flag)) s.Swipes = flag;
        }
        return s;
    }
}

// ---- which corner (or the top centre, or the left edge) the mouse is resting in (no Windows calls, so the self-test can drive it) ----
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
    // 2 bottom-left, 3 bottom-right, 4 top centre, 5 left edge) whose wait just ended, or -1.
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

    // zone: the pixels that count as that spot (one pixel for a corner, a stretch of the edge for the top centre or left edge)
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
            // the middle of the left edge, a fifth of its height, where the mouse stops (no screen to its left)
            int halfHeight = Math.Max(CentreSpan, b.Height / 10), middleY = b.Top + b.Height / 2;
            if (p.X - b.Left <= Tolerance && Math.Abs(p.Y - middleY) <= halfHeight && !OnAny(new Point(b.Left - 1, p.Y), monitors))
            {
                zone = new Rectangle(b.Left, middleY - halfHeight, 1, 2 * halfHeight + 1);
                monitor = m;
                return Settings.LeftEdge;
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

// ---- finger swipes at the corners (no Windows calls, so the self-test can drive it) ----
// A corner: swipe in from it, or flick into it. The top centre: swipe down from it. The left edge: swipe in from its middle.
// One quick finger: a tap, a slow drag, a palm or two fingers at once do nothing.
internal sealed class SwipeTracker
{
    public const int MaxMs = 1000;   // finger down to finger up
    public const int LostMs = 500;   // a finger the screen stops reporting is forgotten after this long

    private struct Sample { public Point At; public int Tick; }
    private sealed class Finger
    {
        public Point Start, Last;
        public int StartTick, LastTick;
        public Rectangle Screen;
        public bool Palm;                                       // Windows says this contact is not a finger
        public bool Spoiled;                                    // another finger was at work on the glass with it
        public int Moved;                                       // the farthest it has gone from where it went down
        public readonly List<Sample> Trail = new List<Sample>(); // the last tenth of a second, for its speed
    }
    private readonly Dictionary<int, Finger> fingers = new Dictionary<int, Finger>();

    // a finger is on the glass (one the screen still reports)
    public bool Touching(int tick)
    {
        foreach (var f in fingers.Values) if (unchecked(tick - f.LastTick) <= LostMs) return true;
        return false;
    }

    // one report about one finger; returns the spot a finished swipe was made at, or -1
    public int Contact(int id, bool down, bool confident, Point p, Rectangle screen, int tick)
    {
        List<int> lost = null;
        foreach (var pair in fingers)
            if (pair.Key != id && unchecked(tick - pair.Value.LastTick) > LostMs) (lost = lost ?? new List<int>()).Add(pair.Key);
        if (lost != null) foreach (int key in lost) fingers.Remove(key);

        Finger f;
        if (!fingers.TryGetValue(id, out f))
        {
            if (!down) return -1;
            f = new Finger { Start = p, Last = p, StartTick = tick, LastTick = tick, Screen = screen };
            fingers[id] = f;
        }
        if (!confident) f.Palm = true;
        if (down) f.Moved = (int)Math.Max(f.Moved, Math.Sqrt(Square(p.X - f.Start.X) + Square(p.Y - f.Start.Y)));
        // Two fingers at work together are a pinch or a scroll, not a swipe. A palm, or a thumb already resting
        // on the glass while you hold the tablet, doesn't count.
        if (!f.Palm)
        {
            int still = Zone(f.Screen) / 3;
            foreach (var other in fingers.Values)
            {
                if (other == f || other.Palm) continue;
                bool together = Math.Abs(unchecked(other.StartTick - f.StartTick)) < 200;
                if (together || f.Moved > still) other.Spoiled = true;
                if (together || other.Moved > still) f.Spoiled = true;
            }
        }
        if (down)
        {
            f.Last = p;
            f.LastTick = tick;
            f.Trail.Add(new Sample { At = p, Tick = tick });
            while (f.Trail.Count > 2 && unchecked(tick - f.Trail[0].Tick) > 100) f.Trail.RemoveAt(0);
            return -1;
        }
        // lifted: judged from where it was last down (some screens report nothing useful with the lift)
        fingers.Remove(id);
        if (f.Spoiled || f.Palm) return -1;
        Sample first = f.Trail[0];
        int ms = unchecked(f.LastTick - first.Tick);
        double speed = ms < 8 ? 0 : Math.Sqrt(Square(f.Last.X - first.At.X) + Square(f.Last.Y - first.At.Y)) / ms;
        return Find(f.Start, f.Last, unchecked(tick - f.StartTick), speed, f.Screen);
    }

    // how near a corner or the top edge a swipe starts (or ends), and how far it goes: a tenth of the screen's short side
    public static int Zone(Rectangle screen) { return Math.Max(60, Math.Min(240, Math.Min(screen.Width, screen.Height) / 10)); }

    // The spot a finger coming down at p would swipe from: right at an edge (a quarter of the zone, 40 px here), in a
    // corner's zone, round the top centre or round the middle of the left edge. Or -1.
    public static int StartsAt(Point p, Rectangle screen)
    {
        int zone = Zone(screen), edge = zone / 4;
        int left = p.X - screen.Left, right = screen.Right - 1 - p.X, top = p.Y - screen.Top, bottom = screen.Bottom - 1 - p.Y;
        int side = Math.Min(left, right), end = Math.Min(top, bottom);
        if (side < zone && end < zone && (side < edge || end < edge)) return (left <= right ? 0 : 1) + (top <= bottom ? 0 : 2);
        if (top < edge && Math.Abs(p.X - (screen.Left + screen.Width / 2)) <= 2 * zone) return Settings.TopCentre;
        if (left < edge && Math.Abs(p.Y - (screen.Top + screen.Height / 2)) <= 2 * zone) return Settings.LeftEdge;
        return -1;
    }

    // from, to: where the finger went down and where it was last; speed at the end, in pixels a millisecond
    public static int Find(Point from, Point to, int ms, double speed, Rectangle screen)
    {
        if (ms < 0 || ms > MaxMs) return -1;
        int zone = Zone(screen), dx = to.X - from.X, dy = to.Y - from.Y;
        // in from a corner: away from both of its edges. From right at an edge a short swipe will do (half the zone,
        // about 9 mm here), as at the left edge
        int start = CornerNear(from, screen, zone);
        if (start >= 0 && Diagonal(start % 2 == 0 ? dx : -dx, start < 2 ? dy : -dy, AtEdge(from, screen, zone) ? zone / 2 : zone)) return start;
        // flicked into a corner: towards both of its edges, still moving when the finger leaves the glass
        int end = CornerNear(to, screen, zone);
        if (end >= 0 && speed * 200 >= zone && Diagonal(end % 2 == 0 ? -dx : dx, end < 2 ? -dy : dy, zone)) return end;
        // down from the middle of the top edge (not up into it: that is how pages scroll)
        int middle = screen.Left + screen.Width / 2;
        if (from.Y - screen.Top < zone && Math.Abs(from.X - middle) <= 2 * zone && dy >= zone && Math.Abs(dx) * 2 <= dy)
            return Settings.TopCentre;
        // in from the middle of the left edge (not out to it: that is how a browser goes back)
        int middleY = screen.Top + screen.Height / 2;
        // From the very edge a short swipe will do (half the zone, about 9 mm here); slanted up to about a third
        bool fromEdge = from.X - screen.Left < zone / 4;
        if (from.X - screen.Left < zone && Math.Abs(from.Y - middleY) <= 2 * zone && dx >= (fromEdge ? zone / 2 : zone) && Math.Abs(dy) * 3 <= dx * 2)
            return Settings.LeftEdge;
        return -1;
    }

    // within a quarter of the zone (40 px here) of any edge of the screen
    private static bool AtEdge(Point p, Rectangle s, int zone)
    {
        return Math.Min(Math.Min(p.X - s.Left, s.Right - 1 - p.X), Math.Min(p.Y - s.Top, s.Bottom - 1 - p.Y)) < zone / 4;
    }

    private static int CornerNear(Point p, Rectangle s, int zone)
    {
        bool left = p.X - s.Left < zone, right = s.Right - 1 - p.X < zone, top = p.Y - s.Top < zone, bottom = s.Bottom - 1 - p.Y < zone;
        return top && left ? 0 : top && right ? 1 : bottom && left ? 2 : bottom && right ? 3 : -1;
    }

    // a slant (between about 18 and 72 degrees) at least this long; x and y count towards where it should go
    private static bool Diagonal(int x, int y, int length)
    {
        return x > 0 && y > 0 && Square(x) + Square(y) >= Square(length) && Math.Max(x, y) <= 3 * Math.Min(x, y);
    }

    private static long Square(int v) { return (long)v * v; }
}

// ---- the tray icon, its menu, and the 20-times-a-second corner check ----
internal sealed class CornersApp : IDisposable, ICornersHost
{
    private readonly string settingsFile = Path.Combine(NourCorners.Folder, "settings.txt");
    private readonly string shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Nour Corners.lnk");
    private readonly Settings settings;
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly Timer timer = new Timer { Interval = 50 };
    private readonly CornerTracker tracker = new CornerTracker();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private volatile Rectangle[] monitors = new Rectangle[0];   // read by the touch hold's thread too
    private long monitorsAt = -10000;
    private IntPtr iconHandle;
    private readonly Control invoker = new Control();   // lets the "show the window" signal reach this thread
    private readonly System.Threading.RegisteredWaitHandle showWait;
    private CornersWindow window;
    // fingers: the touchscreen read directly, the swipes made with it, and where a finger last left the mouse pointer
    private readonly FingerInput fingers;
    private readonly TouchHold hold;   // no blue selection box on the desktop for a swipe from an edge or corner
    private readonly SwipeTracker swipes = new SwipeTracker();
    private int touchedAt = unchecked(Environment.TickCount - 100000);
    private Point parked;
    private bool parkedByFinger;
    private string note;            // "Swiped: …", shown under the screen picture for a few seconds
    private long noteUntil;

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
        try { fingers = new FingerInput(Touch); }
        catch (Exception error) { NourCorners.Log(error); }   // no swipes, the mouse corners still work
        if (fingers != null)
        {
            try { hold = new TouchHold(HoldsTouch); }
            catch (Exception error) { NourCorners.Log(error); }   // the swipes still work, the desktop may draw its box
        }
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
        if (note != null && now > noteUntil) { note = null; if (window != null) window.Invalidate(); }
        Point p;
        if (!Native.Cursor(out p)) return;
        // A finger moves the mouse pointer too, and may leave it in a corner: there the swipes decide.
        // The corners wait for the mouse again once the mouse, the touchpad or the pen moves the pointer on.
        int tick = Environment.TickCount;
        if (swipes.Touching(tick) || unchecked(tick - touchedAt) < 500) { parked = p; parkedByFinger = true; return; }
        if (parkedByFinger)
        {
            if (Math.Abs(p.X - parked.X) <= 3 && Math.Abs(p.Y - parked.Y) <= 3) return;
            parkedByFinger = false;
        }
        int corner = tracker.Update(p, monitors, now, settings.DelayMs);
        IntPtr under = IntPtr.Zero;
        if (corner == Settings.LeftEdge)
        {
            // the left edge: one action where the desktop is under it, another where an app is
            under = Native.WindowAt(p);
            if (!Native.IsDesktop(under)) corner = Settings.LeftEdgeApps;
        }
        RunSpot(corner, p, false, under);
    }

    // On the hold's own thread, as a finger comes down at p: hold back the mouse drag Windows makes from it, when
    // it starts where you swipe from (a spot with an action) and the desktop is under it.
    private bool HoldsTouch(Point p)
    {
        if (settings.Paused || !settings.Swipes) return false;
        foreach (var screen in monitors)
        {
            if (!screen.Contains(p)) continue;
            int spot = SwipeTracker.StartsAt(p, screen);
            return spot >= 0 && settings.Corners[spot] != "none" && Native.IsDesktop(Native.WindowAt(p));
        }
        return false;
    }

    // what was under the left edge, level with each finger, when it came down
    private struct EdgeStart { public IntPtr Window; public int Tick; }
    private readonly Dictionary<int, EdgeStart> edgeStarts = new Dictionary<int, EdgeStart>();

    // one report about one finger on the touchscreen (on this thread, from FingerInput)
    private void Touch(int id, bool down, bool confident, Point point, Rectangle screen, int tick)
    {
        touchedAt = tick;
        // Looked at when the finger comes down: a swipe in from the bezel can open Widgets over the edge
        // before the finger lifts.
        EdgeStart start;
        if (!edgeStarts.TryGetValue(id, out start) || unchecked(tick - start.Tick) > SwipeTracker.LostMs)
            start.Window = Native.WindowAt(new Point(screen.Left, point.Y));
        start.Tick = tick;
        if (down) edgeStarts[id] = start; else edgeStarts.Remove(id);

        int spot = swipes.Contact(id, down, confident, point, screen, tick);
        if (spot < 0 || !settings.Swipes) return;
        if (spot == Settings.LeftEdge)
        {
            if (!Native.IsDesktop(start.Window)) spot = Settings.LeftEdgeApps;
            point = new Point(screen.Left, point.Y);
        }
        RunSpot(spot, point, true, start.Window);
    }

    // under: the window under the left edge, for the left edge
    private void RunSpot(int corner, Point p, bool swipe, IntPtr under)
    {
        if (corner < 0 || settings.Paused) return;
        string action = settings.Corners[corner];
        string place = "Swiped: " + Settings.Place(corner).ToLowerInvariant() + ", ";
        if (action == "none") { if (swipe) Note(place + "nothing chosen"); return; }
        if (swipe && action == "back" && Native.GoesBackBySwipe(Native.ProcessName(under)))
        {
            Note(place + Native.ProcessName(under) + " goes back itself");
            return;
        }
        // not while dragging something with the mouse, and not over a full-screen game or video
        if (!swipe && Native.AnyMouseButtonDown()) return;
        if (settings.SkipFullScreen && Native.FullScreenAppAt(p))
        {
            if (swipe) Note(place + "skipped for a full-screen app");
            return;
        }
        if (swipe) Note(place + Actions.Name(action));
        Actions.Run(action);
    }

    private void Note(string text)
    {
        note = text;
        noteUntil = clock.ElapsedMilliseconds + 5000;
        if (window != null) window.Invalidate();
    }

    public string LastSwipe { get { return note; } }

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
        if (fingers != null) fingers.Dispose();
        if (hold != null) hold.Dispose();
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
    string LastSwipe { get; }        // "Swiped: top-left corner, Task View" for a few seconds after a finger swipe, or null
    bool StartsAtSignIn { get; }
    void SetStartAtSignIn(bool on);
    void Quit();
}

// For the pictures and the self-test: shows the real settings, changes nothing on disk.
internal sealed class ReadOnlyHost : ICornersHost
{
    public void Changed() { }
    public string LastSwipe { get; set; }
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
    public const float W = 840, H = 648;
    private const float M = 36;             // margin round the edge
    private const float EdgeRow = 112;      // the left edge's label, down from the top of the screen picture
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
            case "swipes": settings.Swipes = !settings.Swipes; host.Changed(); break;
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
            : "Rest the mouse in a corner, at the top centre or the left edge, or swipe there with a finger, and it does what you pick.",
            body, Look.Muted, M, 95);
        var close = new RectangleF(W - M - 34, 30, 34, 34);
        RoundButton(g, close, "close");
        Segmented(g, "state", StateLabels, settings.Paused ? 1 : 0, close.Left - 10 - SegmentedWidth(g, StateLabels), 30);

        // left: a screen with its four corners, the middle of its top edge and the middle of its left edge
        var panel = new RectangleF(M, 128, 420, 342);
        Ink.Fill(g, panel, 14, Look.Panel);
        Ink.Stroke(g, panel, 14, Look.Border, 1);
        var screen = new RectangleF(panel.X + 42, panel.Y + 20, 336, 260);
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
        // four rows of labels: the top centre just under its light, the top corners, the left edge beside its
        // light, then the bottom corners. Two long names in one row share it, each shortened with "…" (the list
        // on the right shows it whole)
        float room = screen.Width - 40 - 24;
        for (int c = 0; c < 4; c++)
        {
            float mine = LabelWidth(g, c), other = LabelWidth(g, c ^ 1);
            float limit = mine + other <= room ? mine : Math.Max(room / 2, room - other);
            CornerLabel(g, screen, c, c < 2 ? screen.Top + 72 : screen.Top + EdgeRow + 70, limit);
            Add(new RectangleF(c % 2 == 0 ? screen.X : mid, c < 2 ? screen.Y : screen.Y + screen.Height / 2,
                screen.Width / 2, screen.Height / 2), "corner:" + c);
        }
        float centreWidth = Math.Max(170, CornerLabel(g, screen, Settings.TopCentre, screen.Top + 36, room) + 16);
        Add(new RectangleF(mid - centreWidth / 2, screen.Y, centreWidth, 76), "corner:" + Settings.TopCentre);
        EdgeLabel(g, screen, screen.Top + EdgeRow);
        Ink.Center(g, host.LastSwipe ?? "Click a corner or an edge to choose what it does.", small, host.LastSwipe != null ? Look.Text : Look.Muted, panel.X + panel.Width / 2, panel.Bottom - 22);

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

        // the wait, and the three switches
        Ink.Caps(g, "WAIT IN THE CORNER", caps, Look.Muted, M, 496, 1.9f);
        Segmented(g, "wait", WaitLabels, Array.IndexOf(Waits, settings.DelayMs), M, 512);
        Check(g, "swipes", "Finger swipes on the touchscreen", settings.Swipes, x0, 478);
        Check(g, "fullscreen", "Off while a full-screen app is open", settings.SkipFullScreen, x0, 506);
        Check(g, "signin", "Start at sign-in", host.StartsAtSignIn, x0, 534);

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

    // the left edge, beside its light: its name, then two lines, what it does over the desktop and over an app
    private void EdgeLabel(Graphics g, RectangleF screen, float y)
    {
        Font caps = Fonts.UiFont(10), text = Fonts.UiFont(13);
        string[] where = { "Desktop", "Apps" };
        int[] spots = { Settings.LeftEdge, Settings.LeftEdgeApps };
        float x = screen.Left + 44, tab = Math.Max(Ink.Width(g, where[0], text), Ink.Width(g, where[1], text)) + 12;
        float limit = screen.Right - 24 - x - tab, w = Ink.CapsWidth(g, "LEFT EDGE", caps, 1.6f);
        var actions = new string[2];
        for (int i = 0; i < 2; i++)
        {
            actions[i] = Shorten(g, Actions.Name(settings.Corners[spots[i]]), text, limit);
            w = Math.Max(w, tab + Ink.Width(g, actions[i], text));
        }
        bool picked = Corner == Settings.LeftEdge || Corner == Settings.LeftEdgeApps;
        if (picked)
        {
            var chip = new RectangleF(x - 10, y - 6, w + 20, 62);
            Ink.Fill(g, chip, 10, Look.Window);
            Ink.Stroke(g, chip, 10, Look.Accent, 1.5f);
        }
        Ink.Caps(g, "LEFT EDGE", caps, picked ? Look.Text : Look.Muted, x, y + 6, 1.6f);
        for (int i = 0; i < 2; i++)
        {
            float line = y + 24 + i * 19;
            Ink.Middle(g, where[i], text, Corner == spots[i] ? Look.Text : Look.Muted, x, line);
            Ink.Middle(g, actions[i], text, settings.Corners[spots[i]] == "none" ? Look.Muted : Look.Text, x + tab, line);
        }
        // the desktop line takes the light and the name too; the apps line its own row
        float width = Math.Max(150, w + 64);
        Add(new RectangleF(screen.X, y - 2, width, 35.5f), "corner:" + Settings.LeftEdge);
        Add(new RectangleF(screen.X, y + 33.5f, width, 20), "corner:" + Settings.LeftEdgeApps);
    }

    // a corner's light is a quarter circle; the top centre's and the left edge's smaller half circles on their edges
    private void Glow(Graphics g, RectangleF screen, int c)
    {
        if (c == Settings.LeftEdgeApps) return;   // the left edge has one light, lit when either of its actions is set
        bool centre = c == Settings.TopCentre, edge = c == Settings.LeftEdge;
        float x = centre ? screen.X + screen.Width / 2 : edge || c % 2 == 0 ? screen.Left : screen.Right;
        float y = edge ? screen.Top + EdgeRow + 25 : c < 2 || centre ? screen.Top : screen.Bottom;   // the left edge's beside its label
        float r = centre || edge ? 30 : 36, halo = centre || edge ? 50 : 60;
        string apps = "corner:" + Settings.LeftEdgeApps;
        bool used = settings.Corners[c] != "none" || (edge && settings.Corners[Settings.LeftEdgeApps] != "none");
        bool picked = c == Corner || (edge && Corner == Settings.LeftEdgeApps);
        bool hovered = Hover == "corner:" + c || (edge && Hover == apps);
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
        menu.Items.Add(Choice("Finger swipes on the touchscreen", settings.Swipes, () =>
        {
            settings.Swipes = !settings.Swipes;
            host.Changed();
        }));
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

    // --screenshot FILE [--scale 2] [--look light|dark] [--corner 0-6] [--hover SPOT] [--paused] [--spots a,b,c,d,e,f,g] [--note TEXT]: drawn off screen
    public static int Offscreen(string[] args, string file)
    {
        float scale = float.Parse(Value(args, "--scale") ?? "1", CultureInfo.InvariantCulture);
        var settings = Settings.Load(SettingsFile);
        if (Array.IndexOf(args, "--paused") >= 0) settings.Paused = true;
        // --spots a,b,c,d,e,f,g: actions for top-left, top-right, bottom-left, bottom-right, top centre, left edge on the
        // desktop, left edge over apps (only for the picture)
        string spots = Value(args, "--spots");
        if (spots != null)
        {
            string[] keys = spots.Split(',');
            for (int c = 0; c < keys.Length && c < settings.Corners.Length; c++)
                if (Actions.IsKnown(keys[c])) settings.Corners[c] = keys[c];
        }
        // --note TEXT: the line a finger swipe leaves under the screen picture
        var view = new CornersView(settings, new ReadOnlyHost { LastSwipe = Value(args, "--note") });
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
    private const int VkLWin = 0x5B, VkShift = 0x10, VkAlt = 0x12, VkLeft = 0x25;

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
        return LooksFullScreen(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom),
            Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom),
            IsZoomed(window), GetWindowLongPtr(window, -16).ToInt64());
    }

    // the top window at this point: an app's, or the desktop's own (its icons and wallpaper)
    public static IntPtr WindowAt(Point p)
    {
        IntPtr window = WindowFromPoint(new POINT { X = p.X, Y = p.Y });
        return window == IntPtr.Zero ? window : GetAncestor(window, 2);   // GA_ROOT: the top window it belongs to
    }

    public static bool IsDesktop(IntPtr window)
    {
        if (window == IntPtr.Zero) return true;
        var name = new System.Text.StringBuilder(64);
        GetClassName(window, name, name.Capacity);
        return IsDesktopWindow(name.ToString());
    }

    public static bool DesktopAt(Point p) { return IsDesktop(WindowAt(p)); }

    // "Nour Browser" for its window, or ""
    public static string ProcessName(IntPtr window)
    {
        uint id;
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out id) == 0) return "";
        try { using (var process = System.Diagnostics.Process.GetProcessById((int)id)) return process.ProcessName; }
        catch (ArgumentException) { return ""; }
        catch (InvalidOperationException) { return ""; }
    }

    // Apps that go back by themselves on a finger swipe in from the left edge. A swipe there is left to them,
    // so the page does not go back twice.
    public static bool GoesBackBySwipe(string processName)
    {
        return string.Equals(processName, "Nour Browser", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsDesktopWindow(string className) { return className == "Progman" || className == "WorkerW"; }

    // A game, a video or a browser in F11 covers the whole screen without a frame. A maximized window with a title
    // bar or a sizing frame is an ordinary window, even when it covers the screen because the taskbar hides itself.
    public static bool LooksFullScreen(Rectangle window, Rectangle monitor, bool maximized, long style)
    {
        const long Caption = 0x00C00000, SizingFrame = 0x00040000;
        if (maximized && ((style & Caption) == Caption || (style & SizingFrame) != 0)) return false;
        return window.Left <= monitor.Left && window.Top <= monitor.Top && window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;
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

    // Alt+Left: Back in browsers, File Explorer, Settings and most apps
    public static void PressBack()
    {
        var inputs = new[] { Key(VkAlt, false), Key(VkLeft, false), Key(VkLeft, true), Key(VkAlt, true) };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
    }

    private static INPUT Key(int vk, bool up)
    {
        uint flags = (up ? 2u : 0u) | (vk == VkLWin || vk == VkLeft ? 1u : 0u);   // 1: an extended key, not the number pad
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
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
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
    public static string Notes = "";   // what was checked beyond the basics, added to the report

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
            && Settings.Place(0) == "Top-left corner"
            && Settings.Place(5) == "Left edge on the desktop" && Settings.Place(6) == "Left edge over apps", "spot names");

        // the left edge: a fifth of its height round the middle, only where the mouse stops
        Expect(CornerTracker.Find(new Point(0, 540), screens, out at, out m) == Settings.LeftEdge && m == 0, "middle of the left edge");
        Expect(CornerTracker.Find(new Point(1, 640), screens, out at, out m) == Settings.LeftEdge, "near the middle of the left edge counts");
        Expect(CornerTracker.Find(new Point(0, 700), screens, out at, out m) == -1, "far from the middle is not the left edge");
        Expect(CornerTracker.Find(new Point(4, 540), screens, out at, out m) == -1, "4 px in is not the left edge");
        Expect(CornerTracker.Find(new Point(1920, 740), screens, out at, out m) == -1, "no left edge where a screen sits to the left");
        Expect(Native.IsDesktopWindow("Progman") && Native.IsDesktopWindow("WorkerW") && !Native.IsDesktopWindow("Chrome_WidgetWin_1"),
            "the desktop is told from an app");
        Expect(Native.GoesBackBySwipe("Nour Browser") && !Native.GoesBackBySwipe("explorer") && !Native.GoesBackBySwipe(""),
            "a swipe for Back is left to Nour Browser, which goes back by itself");
        Expect(Actions.IsKnown("back") && Actions.Name("back") == "Back" && Actions.Detail("back") == "the page or folder before"
            && Actions.All[1][0] == "back", "Back is an action, second in the list");
        Expect(Native.IsDesktop(IntPtr.Zero), "no window at all counts as the desktop");

        // waiting, firing once, and firing again only after leaving the corner
        var t = new CornerTracker();
        var one = new[] { new Rectangle(0, 0, 1920, 1080) };
        Swipes();
        TouchReports();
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
        var edge = new CornerTracker();
        Expect(edge.Update(new Point(0, 500), one, 0, 250) == -1 && edge.Update(new Point(0, 560), one, 260, 250) == Settings.LeftEdge
            && edge.Update(new Point(0, 600), one, 600, 250) == -1, "the left edge waits, fires once, not again while there");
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
        var s = new Settings { DelayMs = 500, Paused = true, SkipFullScreen = false, Swipes = false };
        s.Corners[1] = "desktop";
        s.Corners[3] = "lock";
        s.Corners[4] = "search";
        s.Corners[5] = "desktop";
        s.Corners[6] = "back";
        s.Save(file);
        var back = Settings.Load(file);
        Expect(back.DelayMs == 500 && back.Paused && !back.SkipFullScreen && back.Corners[0] == "taskview"
            && back.Corners[1] == "desktop" && back.Corners[2] == "none" && back.Corners[3] == "lock"
            && back.Corners[4] == "search" && back.Corners[5] == "desktop" && back.Corners[6] == "back" && !back.Swipes, "settings round trip");
        File.WriteAllText(file, "TopLeft=explode\nDelayMs=abc\nPaused=maybe\n");
        var bad = Settings.Load(file);
        Expect(bad.Corners[0] == "taskview" && bad.DelayMs == 250 && !bad.Paused, "unknown values are ignored");
        File.WriteAllText(file, "TopLeft=desktop\nTopRight=none\nBottomLeft=none\nBottomRight=none\nDelayMs=250\n");
        var older = Settings.Load(file);
        Expect(older.Corners[0] == "desktop" && older.Corners[4] == "none" && older.Corners[5] == "none" && older.Corners[6] == "none" && older.Swipes, "a settings file from before the top centre");
        File.Delete(file);
        Expect(Settings.Load(file).Corners[0] == "taskview", "missing file gives defaults");

        // "off while a full-screen app is open": a game or video yes, a maximized window no (even with the taskbar hidden)
        var monitor = new Rectangle(0, 0, 2560, 1600);
        Expect(!Native.LooksFullScreen(new Rectangle(-9, -9, 2578, 1618), monitor, true, 0x16CF0000L), "a maximized browser with the taskbar hidden is not full screen");
        Expect(Native.LooksFullScreen(monitor, monitor, false, 0x16000000L), "a browser in F11 is full screen");
        Expect(Native.LooksFullScreen(monitor, monitor, true, unchecked((long)0x96000000L)), "a maximized frameless game window is full screen");
        Expect(!Native.LooksFullScreen(new Rectangle(-9, -9, 2578, 1548), monitor, true, 0x16CF0000L), "a maximized window above the taskbar");
        Expect(!Native.LooksFullScreen(new Rectangle(100, 100, 1200, 800), monitor, false, 0x16CF0000L), "an ordinary window");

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
        Expect(view.SpotAt(130, 275) == "corner:5" && view.SpotAt(130, 303) == "corner:6" && view.SpotAt(95, 276) == "corner:5",
            "the left edge's two lines (and its light) in the screen picture");
        view.Click("corner:5");
        view.Click("action:desktop");
        view.Click("corner:6");
        view.Click("action:search");
        Expect(picked.Corners[5] == "desktop" && picked.Corners[6] == "search" && picked.Corners[4] == "screenshot",
            "the left edge has one action for the desktop and one for apps");
        view.Corner = 0;
        view.Step(0, 1);
        Expect(view.Corner == 4, "Tab goes from the top-left corner to the top centre");
        view.Step(0, -2);
        Expect(view.Corner == 3, "and back round to the bottom-right corner");
        view.Click("wait:3");
        view.Click("state:1");
        view.Click("swipes");
        view.Click("fullscreen");
        Expect(picked.DelayMs == 500 && picked.Paused && !picked.SkipFullScreen && !picked.Swipes, "wait, pause, swipe and full-screen switches");
        Expect(view.MovesWindow(300, 60) && !view.MovesWindow(CornersView.W - 53, 47), "the title moves the window, the close button doesn't");
        Expect(Actions.Name("quicksettings") == "Quick settings" && Actions.Detail("quicksettings") == "Wi-Fi, sound, battery"
            && Actions.Detail("notifications") == "", "action names and details");
        return 0;
    }

    // finger swipes: what counts and what doesn't, which way up a turned touchscreen is read
    private static void Swipes()
    {
        var glass = new Rectangle(0, 0, 2560, 1600);
        Expect(SwipeTracker.Zone(glass) == 160, "the swipe zone is a tenth of the screen's short side");
        Point[] near = { new Point(30, 30), new Point(2530, 30), new Point(30, 1570), new Point(2530, 1570) };
        for (int c = 0; c < 4; c++)
        {
            Point at = near[c];
            int sx = c % 2 == 0 ? 1 : -1, sy = c < 2 ? 1 : -1;
            var inside = new Point(at.X + sx * 200, at.Y + sy * 160);
            string name = Settings.Place(c);
            Expect(SwipeTracker.Find(at, inside, 300, 0, glass) == c, "in from the " + name);
            Expect(SwipeTracker.Find(inside, at, 300, 2.0, glass) == c, "flicked into the " + name);
            Expect(SwipeTracker.Find(inside, at, 300, 0.2, glass) == -1, "dragged into the " + name + " and held there");
            Expect(SwipeTracker.Find(at, inside, 1200, 0, glass) == -1, "too slow in the " + name);
            Expect(SwipeTracker.Find(at, new Point(at.X + sx * 40, at.Y + sy * 40), 200, 0, glass) == -1, "too short in the " + name);
            Expect(SwipeTracker.Find(at, new Point(at.X + sx * 70, at.Y + sy * 70), 200, 0, glass) == c, "short, from right at the edge of the " + name);
            var further = new Point(at.X + sx * 30, at.Y + sy * 30);   // 60 px in from both edges
            Expect(SwipeTracker.Find(further, new Point(further.X + sx * 70, further.Y + sy * 70), 200, 0, glass) == -1,
                "short, from further into the " + name);
            Expect(SwipeTracker.Find(at, new Point(at.X + sx * 400, at.Y + sy * 20), 300, 0, glass) == -1, "along the edge from the " + name);
            Expect(SwipeTracker.Find(at, new Point(at.X + sx * 20, at.Y + sy * 400), 300, 0, glass) == -1, "along the side from the " + name);
        }
        Expect(SwipeTracker.Find(new Point(1280, 10), new Point(1300, 300), 300, 0, glass) == Settings.TopCentre, "down from the top centre");
        Expect(SwipeTracker.Find(new Point(1300, 300), new Point(1280, 10), 300, 3.0, glass) == -1, "up to the top centre (a page scroll) does nothing");
        Expect(SwipeTracker.Find(new Point(1280, 400), new Point(1280, 800), 300, 0, glass) == -1, "down in the middle of the screen does nothing");
        Expect(SwipeTracker.Find(new Point(700, 10), new Point(720, 300), 300, 0, glass) == -1, "down from the top, away from the middle");
        Expect(SwipeTracker.Find(new Point(1280, 10), new Point(1500, 200), 300, 0, glass) == -1, "too slanted for the top centre");
        Expect(SwipeTracker.Find(new Point(10, 800), new Point(300, 830), 300, 0, glass) == Settings.LeftEdge, "in from the middle of the left edge");
        Expect(SwipeTracker.Find(new Point(300, 800), new Point(5, 800), 300, 3.0, glass) == -1, "out to the left edge (a browser going back) does nothing");
        Expect(SwipeTracker.Find(new Point(10, 300), new Point(300, 300), 300, 0, glass) == -1, "in from the left edge, far from its middle");
        Expect(SwipeTracker.Find(new Point(10, 800), new Point(200, 1000), 300, 0, glass) == -1, "too slanted for the left edge");
        // your own swipes that were missed before: short ones from the very edge, and a sloping one
        Expect(SwipeTracker.Find(new Point(0, 819), new Point(149, 840), 141, 0, glass) == Settings.LeftEdge
            && SwipeTracker.Find(new Point(0, 769), new Point(120, 810), 219, 0, glass) == Settings.LeftEdge
            && SwipeTracker.Find(new Point(0, 874), new Point(209, 994), 250, 0, glass) == Settings.LeftEdge, "short or sloping swipes from the very edge");
        Expect(SwipeTracker.Find(new Point(60, 819), new Point(209, 840), 141, 0, glass) == -1, "a short swipe that starts further in is not the left edge");
        Expect(SwipeTracker.Find(new Point(0, 819), new Point(60, 830), 141, 0, glass) == -1, "too short even from the very edge");
        Expect(SwipeTracker.Find(new Point(10, 0), new Point(137, 60), 641, 0, glass) == 0
            && SwipeTracker.Find(new Point(16, 0), new Point(134, 81), 312, 0, glass) == 0, "your short swipes in from the top-left corner");

        // where a finger coming down over the desktop has its mouse drag held back: right at an edge you swipe from
        Expect(SwipeTracker.StartsAt(new Point(0, 800), glass) == Settings.LeftEdge && SwipeTracker.StartsAt(new Point(39, 700), glass) == Settings.LeftEdge
            && SwipeTracker.StartsAt(new Point(10, 10), glass) == 0 && SwipeTracker.StartsAt(new Point(100, 5), glass) == 0
            && SwipeTracker.StartsAt(new Point(2550, 1590), glass) == 3 && SwipeTracker.StartsAt(new Point(2559, 100), glass) == 1
            && SwipeTracker.StartsAt(new Point(1280, 0), glass) == Settings.TopCentre, "swipes start right at an edge");
        Expect(SwipeTracker.StartsAt(new Point(41, 800), glass) == -1 && SwipeTracker.StartsAt(new Point(0, 300), glass) == -1
            && SwipeTracker.StartsAt(new Point(100, 100), glass) == -1 && SwipeTracker.StartsAt(new Point(1280, 50), glass) == -1
            && SwipeTracker.StartsAt(new Point(2559, 800), glass) == -1 && SwipeTracker.StartsAt(new Point(1280, 800), glass) == -1,
            "a finger elsewhere is left alone (desktop icons, dragging)");
        Expect(TouchHold.FromFinger(new IntPtr(unchecked((int)0xFF515780))) && TouchHold.FromFinger(new IntPtr(0xFF515781L))
            && !TouchHold.FromFinger(new IntPtr(unchecked((int)0xFF515700))) && !TouchHold.FromFinger(IntPtr.Zero)
            && !TouchHold.FromFinger(new IntPtr(0x12345680)), "mouse events made from a finger are told from the mouse and the pen");
        Expect(SwipeTracker.Find(new Point(1950, 230), new Point(2150, 400), 300, 0, new Rectangle(1920, 200, 2560, 1600)) == 0,
            "in from the top-left of a second screen");

        // whole fingers: down, moving, up
        var t = new SwipeTracker();
        Expect(Stroke(t, 5, new Point(20, 20), new Point(220, 200), 0, 250, true, 0) == 0, "a finger swiped in from the top-left");
        Expect(!t.Touching(400), "nothing on the glass after the lift");
        Expect(Stroke(t, 5, new Point(20, 20), new Point(22, 21), 0, 100, true, 0) == -1, "a tap in the corner");
        Expect(Stroke(t, 6, new Point(20, 20), new Point(220, 200), 0, 250, false, 0) == -1, "a palm");
        t.Contact(1, true, true, new Point(20, 20), glass, 0);
        t.Contact(2, true, true, new Point(400, 400), glass, 10);
        t.Contact(1, true, true, new Point(220, 200), glass, 200);
        Expect(t.Contact(1, false, true, new Point(220, 200), glass, 220) == -1, "two fingers at once (a pinch) do nothing");
        Expect(t.Contact(2, false, true, new Point(400, 400), glass, 230) == -1, "nor does the second finger");
        t.Contact(3, true, false, new Point(1200, 900), glass, 0);
        Expect(Stroke(t, 4, new Point(2540, 20), new Point(2340, 200), 10, 260, true, 0) == 1, "a swipe beside a resting palm");
        Expect(t.Touching(300) && !t.Touching(900), "a contact the screen stops reporting is forgotten");
        Expect(Stroke(t, 7, new Point(2200, 1250), new Point(2555, 1595), 0, 120, true, 0) == 3, "a flick into the bottom-right");
        Expect(Stroke(t, 8, new Point(2200, 1250), new Point(2555, 1595), 0, 300, true, 200) == -1,
            "dragged into the corner and held (snapping a window) does nothing");
        Expect(Stroke(t, 9, new Point(1250, 5), new Point(1270, 260), 0, 200, true, 0) == Settings.TopCentre, "a finger down from the top centre");
        Expect(Stroke(t, 10, new Point(5, 790), new Point(280, 805), 0, 220, true, 0) == Settings.LeftEdge, "a finger in from the left edge");
        // a thumb resting on the glass (holding the tablet) while the other hand swipes
        var held = new SwipeTracker();
        int swiped = -1;
        for (int tick = 0; tick <= 1300; tick += 8)
        {
            held.Contact(11, true, true, new Point(2550, 800), glass, tick);
            if (tick >= 1000 && tick <= 1248)
                held.Contact(12, true, true, new Point(20 + (tick - 1000) * 200 / 250, 20 + (tick - 1000) * 180 / 250), glass, tick);
            if (tick == 1256) swiped = held.Contact(12, false, true, new Point(218, 198), glass, tick);
        }
        Expect(swiped == 0, "a swipe while a thumb rests on the glass");
        // one finger scrolling while another swipes
        var busy = new SwipeTracker();
        for (int tick = 0; tick <= 600; tick += 8)
        {
            busy.Contact(13, true, true, new Point(1200, 1400 - tick), glass, tick);
            if (tick >= 304 && tick <= 560) busy.Contact(14, true, true, new Point(20 + tick - 304, 20 + tick - 304), glass, tick);
        }
        Expect(busy.Contact(14, false, true, new Point(276, 276), glass, 568) == -1, "a swipe while another finger scrolls does nothing");

        // the glass reports as it was made; Windows turns the picture clockwise by the rotation
        var flat = new TouchScreen { Bounds = glass, Rotation = 1 };
        Expect(flat.Map(0, 0) == new Point(0, 0) && flat.Map(1, 1) == new Point(2559, 1599) && flat.Map(0.5, 0) == new Point(1280, 0), "touch as made");
        var portrait = new TouchScreen { Bounds = new Rectangle(0, 0, 1600, 2560), Rotation = 4 };
        Expect(portrait.Map(0, 0) == new Point(1599, 0) && portrait.Map(0, 1) == new Point(0, 0) && portrait.Map(1, 1) == new Point(0, 2559),
            "portrait: the glass's top-left corner is now the top-right");
        var other = new TouchScreen { Bounds = new Rectangle(0, 0, 1600, 2560), Rotation = 2 };
        Expect(other.Map(0, 0) == new Point(0, 2559) && other.Map(1, 0) == new Point(0, 0), "portrait the other way");
        var upside = new TouchScreen { Bounds = new Rectangle(-2560, 0, 2560, 1600), Rotation = 3 };
        Expect(upside.Map(0, 0) == new Point(-1, 1599) && upside.Map(1, 1) == new Point(-2560, 0), "upside down, on a screen to the left");
    }

    // a finger from a to b between two times (a report every 8 ms), held still for a while, then lifted
    private static int Stroke(SwipeTracker t, int id, Point a, Point b, int from, int to, bool confident, int hold)
    {
        var glass = new Rectangle(0, 0, 2560, 1600);
        for (int tick = from; tick <= to; tick += 8)
        {
            double k = (tick - from) / (double)Math.Max(1, to - from);
            t.Contact(id, true, confident, new Point(a.X + (int)Math.Round((b.X - a.X) * k), a.Y + (int)Math.Round((b.Y - a.Y) * k)), glass, tick);
        }
        t.Contact(id, true, confident, b, glass, to);
        for (int tick = to + 8; tick <= to + hold; tick += 8) t.Contact(id, true, confident, b, glass, tick);
        return t.Contact(id, false, confident, b, glass, to + hold + 8);
    }

    [DllImport("hid.dll")] private static extern int HidP_InitializeReportForID(int type, byte id, byte[] prep, byte[] report, int length);
    [DllImport("hid.dll")] private static extern int HidP_SetUsages(int type, ushort page, ushort link, ushort[] usages, ref uint count, byte[] prep, byte[] report, int length);
    [DllImport("hid.dll")] private static extern int HidP_SetUsageValue(int type, ushort page, ushort link, ushort usage, uint value, byte[] prep, byte[] report, int length);

    // Reports made with this PC's own touchscreen descriptor (when it has one), read back the way the app reads them.
    // Windows itself sends the real ones; this checks every finger's place in them.
    private static void TouchReports()
    {
        // the pen and the touchpad are never read as fingers
        foreach (ushort other in new ushort[] { 2, 5 })
            foreach (IntPtr device in FingerInput.Digitizers(other))
            {
                Expect(TouchLayout.For(FingerInput.Descriptor(device)) == null, (other == 2 ? "the pen" : "the touchpad") + " is not read as a finger");
                Notes += other == 2 ? "; pen ignored" : "; touchpad ignored";
            }
        foreach (IntPtr device in FingerInput.Digitizers(4))
        {
            var layout = TouchLayout.For(FingerInput.Descriptor(device));
            Expect(layout != null && layout.Slots.Count > 0, "this PC's touchscreen descriptor is understood");
            var read = new List<TouchLayout.Contact>();
            var screen = new TouchScreen { Bounds = new Rectangle(0, 0, 2560, 1600), Rotation = 1 };
            var t = new SwipeTracker();
            // a thumb resting on the right edge first (when a report can hold two), then a finger swiping in from the top-left
            bool thumb = layout.HasCount && layout.Slots.Count > 1;
            int result = -1, steps = 30, lead = thumb ? 40 : 0;
            for (int i = 0; i <= lead + steps + 1; i++)
            {
                int j = i - lead;
                bool down = j <= steps;
                double k = Math.Max(0, Math.Min(1, j / (double)steps));
                var fingers = new List<object[]>();
                if (thumb) fingers.Add(new object[] { true, true, 3u, 0.98, 0.5 });
                if (j >= 0) fingers.Add(new object[] { down, true, 7u, 0.01 + 0.08 * k, 0.02 + 0.12 * k });
                byte[] report = MakeReport(layout, fingers);
                read.Clear();
                layout.Read(report, read);
                Expect(read.Count == fingers.Count, "every finger in a report is read (" + read.Count + " of " + fingers.Count + ")");
                foreach (var c in read)
                {
                    Expect(c.Confident && c.Down == (c.Id == 3 || down), "finger " + c.Id + ": down or up read back");
                    int r = t.Contact(c.Id, c.Down, c.Confident, screen.Map(c.X, c.Y), screen.Bounds, i * 8);
                    if (c.Id == 7 && !c.Down) result = r;
                    if (c.Id == 7 && down)
                        Expect(Math.Abs(c.X - (0.01 + 0.08 * k)) < 0.002 && Math.Abs(c.Y - (0.02 + 0.12 * k)) < 0.002, "a finger's place read back");
                }
            }
            Expect(result == 0, "a swipe in from the top-left, through this PC's touchscreen reports");
            Notes += "; touchscreen reports checked" + (thumb ? " with a resting thumb" : "") + " (" + layout.Slots.Count + " fingers a report, contact count " + (layout.HasCount ? "yes" : "no")
                + ", palm flag " + (layout.Slots[0].HasConfidence ? "yes" : "no") + ")";
        }
    }

    // one input report holding these fingers: { down, confident, contact id, x, y }
    private static byte[] MakeReport(TouchLayout layout, List<object[]> fingers)
    {
        var report = new byte[layout.ReportLength];
        Expect(HidP_InitializeReportForID(0, layout.Slots[0].ReportId, layout.Prep, report, report.Length) == TouchLayout.Ok, "an empty touch report");
        if (layout.HasCount)
            Expect(HidP_SetUsageValue(0, TouchLayout.Digitizer, layout.CountLink, TouchLayout.ContactCount, (uint)fingers.Count,
                layout.Prep, report, report.Length) == TouchLayout.Ok, "the contact count");
        for (int i = 0; i < fingers.Count; i++)
        {
            var s = layout.Slots[i];
            object[] f = fingers[i];
            var on = new List<ushort>();
            if ((bool)f[0]) on.Add(TouchLayout.TipSwitch);
            if ((bool)f[1] && s.HasConfidence) on.Add(TouchLayout.Confidence);
            uint n = (uint)on.Count;
            if (n > 0) Expect(HidP_SetUsages(0, TouchLayout.Digitizer, s.Link, on.ToArray(), ref n, layout.Prep, report, report.Length) == TouchLayout.Ok, "a finger's buttons");
            HidP_SetUsageValue(0, TouchLayout.Digitizer, s.Link, TouchLayout.ContactId, (uint)f[2], layout.Prep, report, report.Length);
            Expect(HidP_SetUsageValue(0, TouchLayout.Desktop, s.Link, TouchLayout.X, (uint)(s.XMin + (double)f[3] * (s.XMax - s.XMin)), layout.Prep, report, report.Length) == TouchLayout.Ok
                && HidP_SetUsageValue(0, TouchLayout.Desktop, s.Link, TouchLayout.Y, (uint)(s.YMin + (double)f[4] * (s.YMax - s.YMin)), layout.Prep, report, report.Length) == TouchLayout.Ok,
                "a finger's place");
        }
        return report;
    }
}
