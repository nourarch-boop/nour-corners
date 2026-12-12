// Nour Corners: fingers on the touchscreen, for the corner swipes.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// ---- the touchscreen, read directly (its raw HID reports), whichever app is in front ----
// Only the touchscreen: never the touchpad, the pen, the mouse or the keyboard. It only listens: every touch
// still reaches the app under the finger as usual.
internal sealed class FingerInput : NativeWindow, IDisposable
{
    // one report about one finger: id stays the same from finger down to finger up; confident is false for a palm
    public delegate void ContactHandler(int id, bool down, bool confident, Point point, Rectangle screen, int tick);

    [StructLayout(LayoutKind.Sequential)] private struct Registration { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] private struct DeviceEntry { public IntPtr Handle; public uint Type; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(ref Registration r, uint count, int size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr raw, uint command, [Out] byte[] data, ref uint size, int header);
    [DllImport("user32.dll")] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, [Out] byte[] data, ref uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputDeviceList([Out] DeviceEntry[] list, ref uint count, int size);

    private const int WmInput = 0xff;
    private readonly ContactHandler handler;
    private readonly Dictionary<IntPtr, TouchLayout> layouts = new Dictionary<IntPtr, TouchLayout>();
    private readonly List<TouchLayout.Contact> contacts = new List<TouchLayout.Contact>();
    private IntPtr mapped;
    private TouchScreen screen;
    private int mappedAt;
    public int Messages, TouchReports, Contacts, MouseMessages;   // counted for --touch-log

    public FingerInput(ContactHandler handler)
    {
        this.handler = handler;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });   // a message-only window
        // digitizer page 13, touch screen 4; RIDEV_INPUTSINK: also while another app is in front
        var r = new Registration { Page = 13, Usage = 4, Flags = 0x100, Target = Handle };
        if (!RegisterRawInputDevices(ref r, 1, Marshal.SizeOf(typeof(Registration))))
        {
            var error = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            DestroyHandle();
            throw error;
        }
    }

    public void Dispose() { DestroyHandle(); }

    // for --touch-log: the mouse and touchpad too, only counted, to show messages arrive at all
    public void CountMouseToo()
    {
        var r = new Registration { Page = 1, Usage = 2, Flags = 0x100, Target = Handle };
        RegisterRawInputDevices(ref r, 1, Marshal.SizeOf(typeof(Registration)));
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmInput)
        {
            try { Read(m.LParam); }
            catch (Exception error) { NourCorners.Log(error); }
        }
        base.WndProc(ref m);
    }

    private void Read(IntPtr raw)
    {
        int header = 8 + 2 * IntPtr.Size;   // RAWINPUTHEADER
        uint size = 0;
        GetRawInputData(raw, 0x10000003, null, ref size, header);   // RID_INPUT
        if (size < header + 8 || size > 65536) return;
        var data = new byte[size];
        Messages++;
        if (GetRawInputData(raw, 0x10000003, data, ref size, header) != size) return;
        if (BitConverter.ToInt32(data, 0) == 0) MouseMessages++;
        if (BitConverter.ToInt32(data, 0) != 2) return;   // RIM_TYPEHID
        IntPtr device = IntPtr.Size == 8 ? new IntPtr(BitConverter.ToInt64(data, 8)) : new IntPtr(BitConverter.ToInt32(data, 8));
        TouchLayout layout;
        if (!layouts.TryGetValue(device, out layout)) layouts[device] = layout = TouchLayout.For(Descriptor(device));
        if (layout == null) return;
        int length = BitConverter.ToInt32(data, header), count = BitConverter.ToInt32(data, header + 4);
        if (length <= 0 || count <= 0 || (long)length * count > data.Length - header - 8) return;
        int now = Environment.TickCount;
        var report = new byte[length];
        for (int i = 0; i < count; i++)
        {
            Buffer.BlockCopy(data, header + 8 + i * length, report, 0, length);
            TouchReports++;
            contacts.Clear();
            layout.Read(report, contacts);
            Contacts += contacts.Count;
            if (contacts.Count == 0) continue;
            // where the glass sits on the desktop and which way up, looked up again now and then (the tablet may turn)
            if (device != mapped || unchecked(now - mappedAt) > 1000) { screen = TouchScreen.For(device); mapped = device; mappedAt = now; }
            foreach (var c in contacts) handler(c.Id, c.Down, c.Confident, screen.Map(c.X, c.Y), screen.Bounds, now);
        }
    }

    // the device's HID descriptor, as Windows has parsed it ("preparsed data")
    public static byte[] Descriptor(IntPtr device)
    {
        uint size = 0;
        GetRawInputDeviceInfo(device, 0x20000005, null, ref size);   // RIDI_PREPARSEDDATA
        if (size == 0 || size > 1048576) return null;
        var prep = new byte[size];
        return GetRawInputDeviceInfo(device, 0x20000005, prep, ref size) == size ? prep : null;
    }

    // the digitizers of one kind Windows knows about: 4 touchscreens, 2 pens, 5 touchpads (for the self-test)
    public static List<IntPtr> Digitizers(ushort usage)
    {
        var found = new List<IntPtr>();
        uint n = 0;
        int entry = Marshal.SizeOf(typeof(DeviceEntry));
        GetRawInputDeviceList(null, ref n, entry);
        var list = new DeviceEntry[n];
        if (n == 0 || GetRawInputDeviceList(list, ref n, entry) == uint.MaxValue) return found;
        foreach (var d in list)
        {
            if (d.Type != 2) continue;   // RIM_TYPEHID
            var info = new byte[32];
            BitConverter.GetBytes(32).CopyTo(info, 0);
            uint size = 32;
            if (GetRawInputDeviceInfo(d.Handle, 0x2000000b, info, ref size) == uint.MaxValue) continue;   // RIDI_DEVICEINFO
            if (BitConverter.ToUInt16(info, 20) == 13 && BitConverter.ToUInt16(info, 22) == usage) found.Add(d.Handle);
        }
        return found;
    }
}

// ---- where one touchscreen puts each finger in its reports, from its HID descriptor ----
internal sealed class TouchLayout
{
    public struct Contact { public int Id; public bool Down, Confident; public double X, Y; }   // X and Y: 0 to 1 across the glass, as made

    internal sealed class Slot { public ushort Link; public byte ReportId; public int XMin, XMax, YMin, YMax; public bool HasConfidence; }

    [DllImport("hid.dll")] private static extern int HidP_GetCaps(byte[] prep, [Out] byte[] caps);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int type, [Out] byte[] caps, ref ushort count, byte[] prep);
    [DllImport("hid.dll")] private static extern int HidP_GetSpecificButtonCaps(int type, ushort page, ushort link, ushort usage, [Out] byte[] caps, ref ushort count, byte[] prep);
    [DllImport("hid.dll")] private static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, byte[] prep, byte[] report, int length);
    [DllImport("hid.dll")] private static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] usages, ref uint count, byte[] prep, byte[] report, int length);

    public const int Ok = 0x110000;   // HIDP_STATUS_SUCCESS
    public const ushort Desktop = 1, Digitizer = 13, X = 0x30, Y = 0x31;
    public const ushort TipSwitch = 0x42, Confidence = 0x47, ContactId = 0x51, ContactCount = 0x54;

    internal byte[] Prep;
    internal int ReportLength;
    internal readonly List<Slot> Slots = new List<Slot>();   // the fingers a report can hold, in report order
    internal bool HasCount;
    internal ushort CountLink;
    private int remaining;                                   // fingers still to come in this frame (one frame can take several reports)
    private readonly ushort[] buttons = new ushort[64];

    public static TouchLayout For(byte[] prep)
    {
        if (prep == null) return null;
        var caps = new byte[64];
        // HIDP_CAPS: Usage 0, UsagePage 2, InputReportByteLength 4, NumberInputValueCaps 48
        if (HidP_GetCaps(prep, caps) != Ok || BitConverter.ToUInt16(caps, 2) != Digitizer || BitConverter.ToUInt16(caps, 0) != 4) return null;
        ushort n = BitConverter.ToUInt16(caps, 48);
        if (n == 0) return null;
        var values = new byte[72 * n];
        if (HidP_GetValueCaps(0, values, ref n, prep) != Ok) return null;
        var layout = new TouchLayout { Prep = prep, ReportLength = BitConverter.ToUInt16(caps, 4) };
        var byLink = new Dictionary<ushort, Slot>();
        for (int i = 0; i < n; i++)
        {
            // HIDP_VALUE_CAPS: UsagePage 0, ReportID 2, LinkCollection 6, IsRange 12, LogicalMin 40, LogicalMax 44, Usage (or UsageMin) 56, UsageMax 58
            int o = i * 72;
            ushort page = BitConverter.ToUInt16(values, o), link = BitConverter.ToUInt16(values, o + 6);
            ushort usage = BitConverter.ToUInt16(values, o + 56);
            ushort last = values[o + 12] != 0 ? BitConverter.ToUInt16(values, o + 58) : usage;
            int min = BitConverter.ToInt32(values, o + 40), max = BitConverter.ToInt32(values, o + 44);
            if (page == Digitizer && usage <= ContactCount && ContactCount <= last) { layout.HasCount = true; layout.CountLink = link; }
            if (page != Desktop) continue;
            bool x = usage <= X && X <= last, y = usage <= Y && Y <= last;
            if (!x && !y) continue;
            Slot s;
            if (!byLink.TryGetValue(link, out s)) byLink[link] = s = new Slot { Link = link, ReportId = values[o + 2] };
            if (x) { s.XMin = min; s.XMax = max; }
            if (y) { s.YMin = min; s.YMax = max; }
        }
        var buttonCaps = new byte[72 * 4];
        foreach (var s in byLink.Values)
        {
            if (s.XMax <= s.XMin || s.YMax <= s.YMin) continue;
            ushort found = 4;
            s.HasConfidence = HidP_GetSpecificButtonCaps(0, Digitizer, s.Link, Confidence, buttonCaps, ref found, prep) == Ok && found > 0;
            layout.Slots.Add(s);
        }
        layout.Slots.Sort((a, b) => a.Link.CompareTo(b.Link));
        return layout.Slots.Count == 0 ? null : layout;
    }

    // the fingers in one input report
    public void Read(byte[] report, List<Contact> into)
    {
        int length = report.Length, valid = 1;   // without a contact count, only the first finger can be trusted
        if (HasCount)
        {
            uint count;
            if (HidP_GetUsageValue(0, Digitizer, CountLink, ContactCount, out count, Prep, report, length) != Ok) return;   // another kind of report
            if (count > 0) remaining = (int)Math.Min(count, 256);
            valid = Math.Min(remaining, Slots.Count);
            remaining -= valid;
        }
        for (int i = 0; i < valid && i < Slots.Count; i++)
        {
            var s = Slots[i];
            uint n = (uint)buttons.Length, id, x, y;
            if (HidP_GetUsages(0, Digitizer, s.Link, buttons, ref n, Prep, report, length) != Ok) continue;
            if (HidP_GetUsageValue(0, Desktop, s.Link, X, out x, Prep, report, length) != Ok
                || HidP_GetUsageValue(0, Desktop, s.Link, Y, out y, Prep, report, length) != Ok) continue;
            if (HidP_GetUsageValue(0, Digitizer, s.Link, ContactId, out id, Prep, report, length) != Ok) id = (uint)i;
            into.Add(new Contact
            {
                Id = (int)id,
                Down = Array.IndexOf(buttons, TipSwitch, 0, (int)n) >= 0,
                Confident = !s.HasConfidence || Array.IndexOf(buttons, Confidence, 0, (int)n) >= 0,
                X = Across((int)x, s.XMin, s.XMax),
                Y = Across((int)y, s.YMin, s.YMax)
            });
        }
    }

    private static double Across(int value, int min, int max) { return Math.Max(0, Math.Min(1, (value - min) / (double)(max - min))); }
}

// ---- where the touchscreen's glass is on the desktop, and which way up it is turned ----
internal struct TouchScreen
{
    public Rectangle Bounds;   // in screen pixels
    public int Rotation;       // DISPLAYCONFIG_ROTATION: 1 as made, 2 a quarter turn, 3 upside down, 4 three quarters

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PointerDevice
    {
        public uint DisplayOrientation;
        public IntPtr Device;
        public int Type;   // 3: touch
        public IntPtr Monitor;
        public uint StartingCursorId;
        public ushort MaxActiveContacts;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 520)] public string Product;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetPointerDevices(ref uint count, [Out] PointerDevice[] devices);
    [DllImport("user32.dll")] private static extern bool GetPointerDeviceRects(IntPtr device, out Rect pointerDevice, out Rect display);

    // x, y: 0 to 1 across the glass as it was made. The glass reports in its own direction, so on a turned
    // tablet it is turned back the way Windows has turned the picture (clockwise by the rotation).
    public Point Map(double x, double y)
    {
        double across = x, down = y;
        switch (Rotation)
        {
            case 2: across = y; down = 1 - x; break;
            case 3: across = 1 - x; down = 1 - y; break;
            case 4: across = 1 - y; down = x; break;
        }
        return new Point(Bounds.Left + (int)Math.Round(across * (Bounds.Width - 1)), Bounds.Top + (int)Math.Round(down * (Bounds.Height - 1)));
    }

    public static TouchScreen For(IntPtr device)
    {
        var fallback = new TouchScreen { Bounds = Screen.PrimaryScreen.Bounds, Rotation = 1 };
        try
        {
            uint n = 0;
            if (!GetPointerDevices(ref n, null) || n == 0) return fallback;
            var list = new PointerDevice[n];
            if (!GetPointerDevices(ref n, list)) return fallback;
            int pick = -1;
            for (int i = 0; i < n; i++)
                if (list[i].Device == device || (pick < 0 && list[i].Type == 3)) pick = i;
            Rect glass, display;
            if (pick < 0 || !GetPointerDeviceRects(list[pick].Device, out glass, out display)) return fallback;
            if (display.Right <= display.Left || display.Bottom <= display.Top) return fallback;
            uint turn = list[pick].DisplayOrientation;
            return new TouchScreen
            {
                Bounds = Rectangle.FromLTRB(display.Left, display.Top, display.Right, display.Bottom),
                Rotation = turn >= 1 && turn <= 4 ? (int)turn : 1
            };
        }
        catch (Exception error) { NourCorners.Log(error); return fallback; }
    }
}

// ---- holding back the mouse drag Windows makes from a finger that starts a swipe at an edge or a corner ----
// Windows turns a finger dragging over the desktop into a mouse drag, and the desktop answers it with its blue
// selection box. When a finger comes down where Decide says (an edge or corner you swipe from, over the desktop),
// it still clicks there, but the mouse moves Windows makes from it are held back: nothing is dragged and no box
// is drawn. The swipe itself is read from the touchscreen, so it still works. Mouse, touchpad and pen are never held.
internal sealed class TouchHold : IDisposable
{
    public delegate bool Decider(Point p);   // called on the hold's own thread
    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)] private struct HookData { public int X, Y; public uint MouseData, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr Window; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint message, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);

    private const int MouseHook = 14;   // WH_MOUSE_LL
    private const int MouseMove = 0x200, LeftDown = 0x201, LeftUp = 0x202;
    // a mouse event Windows made from a pen or a finger carries this mark (MI_WP_SIGNATURE); 0x80 says a finger
    private const uint Mark = 0xFF515700, MarkMask = 0xFFFFFF00, FingerBit = 0x80;

    private readonly Decider decide;
    private readonly HookProc proc;
    private readonly System.Threading.Thread thread;
    private readonly System.Threading.ManualResetEvent ready = new System.Threading.ManualResetEvent(false);
    private uint threadId;
    private IntPtr hook;
    private bool holding;
    public int FingerEvents, Held;   // mouse events Windows made from a finger, and the moves held back (counted for checks)

    public TouchHold(Decider decide)
    {
        this.decide = decide;
        proc = Proc;   // kept, so the hook's callback is never collected
        // its own thread, so a busy window never makes the mouse wait
        thread = new System.Threading.Thread(Run) { IsBackground = true, Name = "Nour Corners touch hold" };
        thread.Start();
        ready.WaitOne(3000);
        if (hook == IntPtr.Zero) throw new InvalidOperationException("Windows did not let Nour Corners watch the mouse events made from fingers");
    }

    public static bool FromFinger(IntPtr extra)
    {
        uint mark = unchecked((uint)(extra.ToInt64() & 0xFFFFFFFF));
        return (mark & MarkMask) == Mark && (mark & FingerBit) != 0;
    }

    private void Run()
    {
        threadId = GetCurrentThreadId();
        hook = SetWindowsHookEx(MouseHook, proc, GetModuleHandle(null), 0);
        ready.Set();
        if (hook == IntPtr.Zero) return;
        MSG msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }   // the hook is called while this thread waits here
        UnhookWindowsHookEx(hook);
    }

    private IntPtr Proc(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            try
            {
                var info = (HookData)Marshal.PtrToStructure(data, typeof(HookData));
                if (FromFinger(info.Extra))
                {
                    FingerEvents++;
                    int m = message.ToInt32();
                    if (m == LeftDown) holding = Decide(new Point(info.X, info.Y));
                    else if (m == LeftUp) holding = false;
                    else if (m == MouseMove && holding) { Held++; return (IntPtr)1; }   // not passed on
                }
            }
            catch (Exception) { holding = false; }   // never let an error stop the mouse
        }
        return CallNextHookEx(hook, code, message, data);
    }

    private bool Decide(Point p)
    {
        try { return decide(p); }
        catch (Exception) { return false; }   // never let an error stop the mouse
    }

    public void Dispose()
    {
        if (threadId != 0) PostThreadMessage(threadId, 0x12, IntPtr.Zero, IntPtr.Zero);   // WM_QUIT
        thread.Join(1000);
    }
}

// ---- --touch-log FILE [--seconds N]: for checking with a real finger. Writes each finger's way across the glass
// and the swipe it makes, and runs no action (it can run beside Nour Corners itself) ----
internal static class TouchLog
{
    private sealed class Way { public Point Start, Last; public int StartTick, LastTick, Reports; public bool Palm; }

    // what the app does with the mouse drag Windows makes from a finger coming down here
    private static string Held(Settings settings, Point p, Rectangle screen)
    {
        int spot = SwipeTracker.StartsAt(p, screen);
        if (spot < 0) return "";
        string place = ", at the start of a swipe at the " + Settings.Place(spot).ToLowerInvariant();
        if (settings.Corners[spot] == "none") return place + " (nothing chosen: its drag is not held back)";
        return place + (Native.DesktopAt(p) ? ", over the desktop: its drag is held back" : ", over an app: its drag is not held back");
    }

    public static int Run(string file, int seconds)
    {
        var swipes = new SwipeTracker();
        var settings = Settings.Load(System.IO.Path.Combine(NourCorners.Folder, "settings.txt"));
        var ways = new Dictionary<int, Way>();
        Action<string> write = line => System.IO.File.AppendAllText(file,
            DateTime.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + "  " + line + Environment.NewLine);
        var screen = TouchScreen.For(IntPtr.Zero);
        write("listening for " + seconds + " s; touchscreen " + screen.Bounds + ", rotation " + screen.Rotation
            + ", zone " + SwipeTracker.Zone(screen.Bounds) + " px");
        FingerInput input;
        try
        {
            input = new FingerInput((id, down, confident, point, bounds, tick) =>
            {
                int spot = swipes.Contact(id, down, confident, point, bounds, tick);
                Way w;
                if (!ways.TryGetValue(id, out w))
                {
                    if (!down) return;
                    ways[id] = w = new Way { Start = point, StartTick = tick };
                    write("finger " + id + " down at " + point.X + "," + point.Y + (ways.Count > 1 ? " (" + ways.Count + " on the glass)" : "")
                        + Held(settings, point, bounds));
                }
                if (!confident) w.Palm = true;
                if (down) { w.Last = point; w.LastTick = tick; w.Reports++; return; }
                ways.Remove(id);
                write("finger " + id + " up: " + w.Start.X + "," + w.Start.Y + " to " + w.Last.X + "," + w.Last.Y
                    + " in " + unchecked(tick - w.StartTick) + " ms, " + w.Reports + " reports" + (w.Palm ? ", palm" : "")
                    + "  =>  " + (spot < 0 ? "no swipe" : "swipe at the " + Settings.Place(spot).ToLowerInvariant()));
            });
        }
        catch (Exception error) { write("can't read the touchscreen: " + error.Message); return 1; }
        input.CountMouseToo();
        TouchHold seen = null;
        try { seen = new TouchHold(p => false); }   // only counts, never holds anything back
        catch (InvalidOperationException error) { write("can't see the mouse events made from fingers: " + error.Message); }
        string counted = "";
        var every = new Timer { Interval = 1000 };
        every.Tick += (s, e) =>
        {
            string now = "raw input so far: " + input.Messages + " messages, " + input.MouseMessages + " from the mouse or touchpad, "
                + input.TouchReports + " touchscreen reports, " + input.Contacts + " finger contacts"
                + (seen != null ? ", " + seen.FingerEvents + " mouse events Windows made from a finger" : "");
            if (now != counted) { counted = now; write(now); }
        };
        every.Start();
        var timer = new Timer { Interval = Math.Max(1, seconds) * 1000 };
        timer.Tick += (s, e) => { timer.Stop(); every.Stop(); write("done"); Application.ExitThread(); };
        timer.Start();
        Application.Run();
        input.Dispose();
        if (seen != null) seen.Dispose();
        return 0;
    }
}
