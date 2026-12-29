using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using MatPixelDesktop.Browser;
using static MatPixelDesktop.Browser.ObjectiveC;

/// <summary>Keys and clicks. On Windows and Linux they are those of the system and go to whatever is in front, so only where nobody works; on a Mac they go into the own program.</summary>
internal static class Hand
{
    [Flags]
    public enum With { Nothing = 0, Main = 1, Shift = 2, Alt = 4 }

    /// <param name="key">A letter, or "enter", "escape", "f10".</param>
    /// <param name="with">Main is Ctrl on Windows and ⌘ on a Mac.</param>
    public static async Task KeyAsync(string key, With with = With.Nothing)
    {
        if (OperatingSystem.IsWindows()) PressOnWindows(key, with);
        else if (OperatingSystem.IsLinux()) await LinuxHand.KeyAsync(key, with.HasFlag(With.Main), with.HasFlag(With.Shift), with.HasFlag(With.Alt));
        else PressOnMac(key, with);
        await Task.Delay(150);
    }

    // ---- Windows ----

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public Data Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct Data
    {
        [FieldOffset(0)] public Mouse Mouse;
        [FieldOffset(0)] public Keyboard Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mouse
    {
        public int X, Y;
        public uint Wheel, Flags, Time;
        public IntPtr Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Keyboard
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public IntPtr Extra;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint key, uint kind);

    private static void PressOnWindows(string key, With with)
    {
        ushort code = key switch { "enter" => 0x0D, "escape" => 0x1B, "f10" => 0x79, _ => char.ToUpperInvariant(key[0]) };
        List<ushort> held = [];
        if (with.HasFlag(With.Main)) held.Add(0x11);
        if (with.HasFlag(With.Shift)) held.Add(0x10);
        if (with.HasFlag(With.Alt)) held.Add(0x12);
        Input[] inputs = [.. held.Select(one => Of(one, 0)), Of(code, 0), Of(code, 2), .. held.AsEnumerable().Reverse().Select(one => Of(one, 2))];
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length) throw new InvalidOperationException("the system takes no keys");

        static Input Of(ushort code, uint flags) => new() { Type = 1, Data = new Data { Keyboard = new Keyboard { Key = code, Scan = (ushort)MapVirtualKeyW(code, 0), Flags = flags } } };
    }

    /// <summary>A click of the mouse in the middle of something, or at a point of it.</summary>
    public static Task ClickAsync(Visual target, Point? at = null) => DragAsync(target, [at ?? new Point(target.Bounds.Width / 2, target.Bounds.Height / 2)]);

    /// <summary>Pressed at the first point, let go at the last one.</summary>
    public static async Task DragAsync(Visual target, params Point[] way)
    {
        await Move(way[0], isHeld: false);
        await Task.Delay(120);
        await Press(way[0], isDown: true);
        foreach (var point in way.Skip(1))
        {
            await Task.Delay(30);
            await Move(point, isHeld: true);
        }
        await Task.Delay(60);
        await Press(way[^1], isDown: false);
        await Task.Delay(250);

        async Task Move(Point at, bool isHeld)
        {
            if (OperatingSystem.IsWindows())
            {
                var point = target.PointToScreen(at);
                SetCursorPos(point.X, point.Y);
            }
            else if (OperatingSystem.IsLinux()) await LinuxHand.MoveAsync(target, at);
            // NSEventTypeLeftMouseDragged, …MouseMoved
            else MouseOnMac(target, at, isHeld ? 6u : 5u);
        }

        async Task Press(Point at, bool isDown)
        {
            if (OperatingSystem.IsWindows()) SendInput(1, [new Input { Type = 0, Data = new Data { Mouse = new Mouse { Flags = isDown ? 2u : 4u } } }], Marshal.SizeOf<Input>());
            else if (OperatingSystem.IsLinux()) await LinuxHand.PressAsync(isDown);
            else MouseOnMac(target, at, isDown ? 1u : 2u);
        }
    }

    // ---- macOS ----

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr KeyEvent(IntPtr type, IntPtr selector, nuint kind, double x, double y, nuint flags, double time, IntPtr window, IntPtr context, IntPtr characters, IntPtr plain, [MarshalAs(UnmanagedType.I1)] bool isRepeat, ushort code);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr MouseEvent(IntPtr type, IntPtr selector, nuint kind, double x, double y, nuint flags, double time, IntPtr window, IntPtr context, nint number, nint clicks, float pressure);

    /// <summary>Into the window itself: the system would need the permission to use the mouse. AppKit counts from the bottom.</summary>
    private static void MouseOnMac(Visual target, Point at, uint kind)
    {
        var top = TopLevel.GetTopLevel(target)!;
        var point = target.TranslatePoint(at, top)!.Value;
        var window = top.TryGetPlatformHandle()!.Handle;
        var e = MouseEvent(Class("NSEvent"), Selector("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"), kind, point.X, top.Bounds.Height - point.Y, 0, Environment.TickCount64 / 1000.0,
            Send(window, Selector("windowNumber")), IntPtr.Zero, 0, kind is 1 or 2 ? 1 : 0, kind is 1 or 6 ? 1 : 0);
        Send(window, Selector("sendEvent:"), e);
    }

    private const string Graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [DllImport(Graphics)] private static extern void CGEventSetIntegerValueField(IntPtr e, uint field, long value);
    [DllImport(Graphics)] private static extern void CGEventSetDoubleValueField(IntPtr e, uint field, double value);
    [DllImport(Graphics)] private static extern void CGEventSetType(IntPtr e, uint type);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern IntPtr Hit(IntPtr view, IntPtr selector, double x, double y);

    [StructLayout(LayoutKind.Sequential)] private readonly record struct Frame(double X, double Y, double Width, double Height);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern Frame FrameOf(IntPtr view, IntPtr selector);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern Frame FrameOf(IntPtr view, IntPtr selector, Frame part, IntPtr to);

    /// <summary>The middle of the first traffic light of a Mac, from the top of the window.</summary>
    public static double TrafficLight(Window window)
    {
        var handle = window.TryGetPlatformHandle()!.Handle;
        var button = Send(handle, Selector("standardWindowButton:"), IntPtr.Zero);
        var at = FrameOf(button, Selector("convertRect:toView:"), FrameOf(button, Selector("bounds")), IntPtr.Zero);
        return FrameOf(handle, Selector("frame")).Height - at.Y - at.Height / 2;
    }

    /// <summary>A line of a pen on a Mac, pressed harder and harder: straight to the view, as the system does it when the window is the active one.</summary>
    /// <param name="isWiping">With its other end.</param>
    public static async Task PenAsync(Visual target, Point from, Point to, bool isWiping = false)
    {
        const int Steps = 20;
        var view = IntPtr.Zero;
        Near(isNear: true);
        Draw(5, from, 0);
        Draw(1, from, 0.05);
        for (var i = 1; i <= Steps; i++)
        {
            await Task.Delay(25);
            Draw(6, from + (to - from) * i / Steps, 0.05 + 0.95 * i / Steps);
        }
        Draw(2, to, 0);
        await Task.Delay(100);
        Near(isNear: false);

        void Near(bool isNear)
        {
            var (raw, _) = Make(5, from, 0);
            // kCGEventTabletProximity, then kCGTabletProximityEventPointerType and …EnterProximity
            CGEventSetType(raw, 24);
            CGEventSetIntegerValueField(raw, 37, isWiping ? 3 : 1);
            CGEventSetIntegerValueField(raw, 38, isNear ? 1 : 0);
            Send(view, Selector("tabletProximity:"), Send(Class("NSEvent"), Selector("eventWithCGEvent:"), raw));
        }

        void Draw(uint kind, Point at, double pressure)
        {
            var (raw, _) = Make(kind, at, pressure);
            // kCGMouseEventSubtype: a point of a tablet; kCGMouseEventPressure and kCGTabletEventPointPressure
            CGEventSetIntegerValueField(raw, 7, 1);
            CGEventSetDoubleValueField(raw, 2, pressure);
            CGEventSetDoubleValueField(raw, 19, pressure);
            Send(view, Selector(kind switch { 1 => "mouseDown:", 2 => "mouseUp:", 5 => "mouseMoved:", _ => "mouseDragged:" }), Send(Class("NSEvent"), Selector("eventWithCGEvent:"), raw));
        }

        (IntPtr Raw, IntPtr Event) Make(uint kind, Point at, double pressure)
        {
            var top = TopLevel.GetTopLevel(target)!;
            var point = target.TranslatePoint(at, top)!.Value;
            var window = top.TryGetPlatformHandle()!.Handle;
            var (x, y) = (point.X, top.Bounds.Height - point.Y);
            if (view == IntPtr.Zero) view = Hit(Send(window, Selector("contentView")), Selector("hitTest:"), x, y);
            var e = MouseEvent(Class("NSEvent"), Selector("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"), kind, x, y, 0, Environment.TickCount64 / 1000.0,
                Send(window, Selector("windowNumber")), IntPtr.Zero, 0, 1, (float)pressure);
            return (Send(e, Selector("CGEvent")), e);
        }
    }

    private static IntPtr Application => Send(Class("NSApplication"), Selector("sharedApplication"));

    private static void PressOnMac(string key, With with)
    {
        var (code, text) = key switch
        {
            "enter" => (36, "\r"), "escape" => (53, "\u001b"), "a" => (0, key), "b" => (11, key), "c" => (8, key), "e" => (14, key), "j" => (38, key), "n" => (45, key), "v" => (9, key), "4" => (21, key), "2" => (19, key), "0" => (29, key), "z" => (6, key),
            _ => throw new ArgumentException(key)
        };
        nuint flags = 0;
        if (with.HasFlag(With.Shift)) flags |= 1 << 17;
        if (with.HasFlag(With.Alt)) flags |= 1 << 19;
        if (with.HasFlag(With.Main)) flags |= 1 << 20;
        var window = Send(Application, Selector("keyWindow"));
        foreach (var kind in new nuint[] { 10, 11 })
        {
            var e = KeyEvent(Class("NSEvent"), Selector("keyEventWithType:location:modifierFlags:timestamp:windowNumber:context:characters:charactersIgnoringModifiers:isARepeat:keyCode:"), kind, 0, 0, flags, Environment.TickCount64 / 1000.0, Send(window, Selector("windowNumber")), IntPtr.Zero, Text(text), Text(text), false, (ushort)code);
            Send(Application, Selector("sendEvent:"), e);
        }
    }

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")][return: MarshalAs(UnmanagedType.I1)] private static extern bool Performs(IntPtr target, IntPtr selector, IntPtr e);
    [DllImport("/usr/lib/libobjc.A.dylib")] private static extern IntPtr class_replaceMethod(IntPtr type, IntPtr selector, IntPtr function, string types);
    [DllImport("/usr/lib/libobjc.A.dylib")] private static extern IntPtr object_getClass(IntPtr thing);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nuint Number(IntPtr target, IntPtr selector);
    private static IntPtr _pretended, _sendEvent;

    [UnmanagedCallersOnly] private static byte Yes(IntPtr self, IntPtr command) => 1;
    [UnmanagedCallersOnly] private static IntPtr Pretended(IntPtr self, IntPtr command) => _pretended;

    /// <summary>What the system does with a key while the window is the active one: ⌘ first to the views, then to the menu bar, all others to the view that has the keys.</summary>
    /// <remarks>WebKit sends a key the page does not want through here a second time and then lets it pass.</remarks>
    [UnmanagedCallersOnly]
    private static unsafe void SendEvent(IntPtr self, IntPtr command, IntPtr e)
    {
        var kind = Number(e, Selector("type"));
        if (kind is not (10 or 11)) ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)_sendEvent)(self, command, e);
        else if (kind == 11 || (Number(e, Selector("modifierFlags")) & 1 << 20) == 0) Send(_pretended, Selector("sendEvent:"), e);
        else if (!Performs(_pretended, Selector("performKeyEquivalent:"), e)) Performs(Send(self, Selector("mainMenu")), Selector("performKeyEquivalent:"), e);
    }

    /// <summary>Behind a locked screen no window is the active one, and only that one has a menu bar and the keys. So the window says that it is, to itself, to WebKit and to Avalonia.</summary>
    /// <remarks>Again with every window that comes to the front.</remarks>
    public static unsafe void Pretend(Window window)
    {
        if (_pretended == window.TryGetPlatformHandle()!.Handle) return;
        var isFirst = _pretended == IntPtr.Zero;
        // Kept for good: a key goes up after the one that went down has closed the window.
        var before = _pretended;
        _pretended = Send(window.TryGetPlatformHandle()!.Handle, Selector("retain"));
        if (!isFirst) window.Closed += (_, _) => _pretended = before;
        var (own, application) = (object_getClass(_pretended), object_getClass(Application));
        delegate* unmanaged<IntPtr, IntPtr, byte> yes = &Yes;
        delegate* unmanaged<IntPtr, IntPtr, IntPtr> pretended = &Pretended;
        delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> sendEvent = &SendEvent;
        if (isFirst) _sendEvent = Method(application, Selector("sendEvent:"));
        class_replaceMethod(application, Selector("sendEvent:"), (IntPtr)sendEvent, "v@:@");
        class_replaceMethod(own, Selector("isKeyWindow"), (IntPtr)yes, "c@:");
        class_replaceMethod(own, Selector("isMainWindow"), (IntPtr)yes, "c@:");
        class_replaceMethod(application, Selector("isActive"), (IntPtr)yes, "c@:");
        class_replaceMethod(application, Selector("keyWindow"), (IntPtr)pretended, "@@:");
        class_replaceMethod(application, Selector("mainWindow"), (IntPtr)pretended, "@@:");
        Send(_pretended, Selector("becomeKeyWindow"));
        Send(Send(Class("NSNotificationCenter"), Selector("defaultCenter")), Selector("postNotificationName:object:"), Text("NSWindowDidBecomeKeyNotification"), _pretended);
    }

    /// <summary>The words of the menu bar of the system, the menu of the program first.</summary>
    public static IReadOnlyList<string> MenuBar()
    {
        var items = Send(Send(Application, Selector("mainMenu")), Selector("itemArray"));
        return [.. Enumerable.Range(0, (int)Send(items, Selector("count"))).Select(i => Words(Send(Send(Send(items, Selector("objectAtIndex:"), i), Selector("submenu")), Selector("title"))) ?? "")];
    }

    /// <summary>True when the window of the program is the one that gets the keys. Behind a locked screen there is none.</summary>
    public static bool HasKeys => !OperatingSystem.IsMacOS() || Send(Application, Selector("keyWindow")) != IntPtr.Zero;
}
