using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;

namespace NativeCanvas.Window;

/// <summary>
/// The second native way: a window of its own inside the window, with a picture of its own (Direct3D 11 through ANGLE). What the hand does is drawn and shown at once,
/// without a frame of Avalonia in between. The points of a pen come from the system, all of them. Nothing of Avalonia can lie above it, as with a browser.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class DirectView : NativeControlHost
{
    private const string Library = "av_libglesv2.dll", ClassName = "MatPixelCanvas";

    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public Spot At; public uint More; }

    [StructLayout(LayoutKind.Explicit, Size = 120)]
    private struct PenInfo
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(32)] public Spot At;
        [FieldOffset(68)] public uint History;
        [FieldOffset(96)] public uint PenFlags;
        [FieldOffset(104)] public uint Pressure;
        [FieldOffset(112)] public int TiltX;
        [FieldOffset(116)] public int TiltY;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass { public uint Size, Style; public nint Proc; public int A, B; public nint Instance, Icon, Cursor, Brush; public string? Menu; public string Name; public nint Small; }

    private delegate nint Procedure(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WindowClass kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint more, string kind, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint value);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Box box);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window, ref Spot point);
    [DllImport("user32.dll")] private static extern bool ValidateRect(nint window, nint box);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint SetFocus(nint window);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);
    [DllImport("user32.dll")] private static extern bool GetPointerPenInfoHistory(uint id, ref uint count, PenInfo* list);
    [DllImport("user32.dll")] private static extern bool GetPointerType(uint id, out uint type);
    [DllImport(Library, CharSet = CharSet.Ansi)] private static extern nint EGL_GetProcAddress(string name);

    private static readonly Dictionary<nint, DirectView> Views = [];
    private static readonly Procedure Dispatch = (window, message, w, l) => Views.TryGetValue(window, out var view) && view.On(message, w, l) ? 0 : DefWindowProcW(window, message, w, l);
    private static bool _isRegistered;

    private readonly Easel _easel;
    private readonly DispatcherTimer _reading;
    private readonly PenInfo[] _pen = new PenInfo[512];
    private readonly delegate* unmanaged<nint, nint, nint, nint, int> _makeCurrent = (delegate* unmanaged<nint, nint, nint, nint, int>)Need("eglMakeCurrent");
    private readonly delegate* unmanaged<nint, nint, int> _swap = (delegate* unmanaged<nint, nint, int>)Need("eglSwapBuffers");
    private nint _display, _context, _surface;
    private (int W, int H) _size;

    public DirectView(Easel easel)
    {
        _easel = easel;
        // What was painted comes back into memory while nobody moves.
        _reading = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Background, (_, _) => Show());
        _reading.Stop();
        easel.Changed += Show;
    }

    /// <summary>The window that takes the mouse.</summary>
    public nint Handle { get; private set; }

    private static nint Need(string name) => EGL_GetProcAddress(name) is var at && at != 0 ? at : throw new InvalidOperationException(name);

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!_isRegistered)
        {
            var kind = new WindowClass { Size = (uint)Marshal.SizeOf<WindowClass>(), Style = 0x20, Proc = Marshal.GetFunctionPointerForDelegate(Dispatch), Cursor = LoadCursorW(0, 32515), Name = ClassName };
            _isRegistered = RegisterClassExW(ref kind) != 0;
        }
        Handle = CreateWindowExW(0, ClassName, null, 0x56000000, 0, 0, 16, 16, parent.Handle, 0, 0, 0);
        Views[Handle] = this;
        int* platform = stackalloc int[] { 0x3203, 0x3208, 0x3038 };
        _display = ((delegate* unmanaged<int, nint, int*, nint>)Need("eglGetPlatformDisplayEXT"))(0x3202, 0, platform);
        int major, minor, found;
        ((delegate* unmanaged<nint, int*, int*, int>)Need("eglInitialize"))(_display, &major, &minor);
        int* wanted = stackalloc int[] { 0x3024, 8, 0x3023, 8, 0x3022, 8, 0x3021, 8, 0x3033, 4, 0x3040, 0x40, 0x3038 };
        nint config;
        ((delegate* unmanaged<nint, int*, nint*, int, int*, int>)Need("eglChooseConfig"))(_display, wanted, &config, 1, &found);
        int* version = stackalloc int[] { 0x3098, 3, 0x3038 };
        _context = ((delegate* unmanaged<nint, nint, nint, int*, nint>)Need("eglCreateContext"))(_display, config, 0, version);
        // Its own picture in the composition of Windows, as a browser has one.
        int* own = stackalloc int[] { 0x33A5, 1, 0x3038 };
        var make = (delegate* unmanaged<nint, nint, nint, int*, nint>)Need("eglCreateWindowSurface");
        _surface = make(_display, config, Handle, own);
        if (_surface == 0) _surface = make(_display, config, Handle, null);
        if (_makeCurrent(_display, _surface, _surface, _context) == 0) throw new InvalidOperationException("eglMakeCurrent");
        ((delegate* unmanaged<nint, int, int>)Need("eglSwapInterval"))(_display, 0);
        _easel.Start(EGL_GetProcAddress);
        _makeCurrent(_display, 0, 0, 0);
        return new PlatformHandle(Handle, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _reading.Stop();
        _easel.Changed -= Show;
        _makeCurrent(_display, _surface, _surface, _context);
        _easel.Stop();
        _makeCurrent(_display, 0, 0, 0);
        ((delegate* unmanaged<nint, nint, int>)Need("eglDestroySurface"))(_display, _surface);
        ((delegate* unmanaged<nint, nint, int>)Need("eglDestroyContext"))(_display, _context);
        Views.Remove(Handle);
        DestroyWindow(Handle);
    }

    /// <summary>Draws now and shows it now. More of the same movement that already waits comes first, so nothing piles up.</summary>
    private void Show()
    {
        if (Handle == 0 || PeekMessageW(out _, Handle, 0x245, 0x245, 0) || PeekMessageW(out _, Handle, 0x200, 0x200, 0)) return;
        GetClientRect(Handle, out var box);
        if (box.Right < 1 || box.Bottom < 1) return;
        _makeCurrent(_display, _surface, _surface, _context);
        // The picture gets the new size of the window when it is shown, and is empty then: after a change it is drawn once more.
        for (var times = _size == (box.Right, box.Bottom) ? 1 : 2; times > 0; times--)
        {
            _easel.Draw(0, box.Right, box.Bottom, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
            _swap(_display, _surface);
        }
        _size = (box.Right, box.Bottom);
        _makeCurrent(_display, 0, 0, 0);
        _reading.IsEnabled = _easel.IsReading;
    }

    private static Easel.Point Of(nint l) => new((short)(l & 0xFFFF), (short)(l >> 16 & 0xFFFF));

    private bool On(uint message, nint w, nint l)
    {
        switch (message)
        {
            case 0x0F:
                ValidateRect(Handle, 0);
                Show();
                return true;
            case 0x14: return true;
            case 0x05:
                Show();
                return false;
            case 0x201:
                SetFocus(Handle);
                SetCapture(Handle);
                _easel.Down(Of(l), PointerType.Mouse, false);
                return true;
            case 0x204 or 0x207:
                SetCapture(Handle);
                _easel.Grab(Of(l).X, Of(l).Y);
                return true;
            case 0x200:
                _easel.Move([Of(l)], PointerType.Mouse);
                return true;
            case 0x202 or 0x205 or 0x208:
                ReleaseCapture();
                _easel.Up(Of(l));
                return true;
            case 0x20A:
                var at = new Spot { X = (short)(l & 0xFFFF), Y = (short)(l >> 16 & 0xFFFF) };
                ScreenToClient(Handle, ref at);
                _easel.ZoomAt(Math.Pow(1.25, (short)(w >> 16) / 120.0), at.X, at.Y);
                return true;
            case 0x245 or 0x246 or 0x247:
                var id = (uint)(w & 0xFFFF);
                if (!GetPointerType(id, out var type) || type != 3) return false;
                var count = (uint)_pen.Length;
                fixed (PenInfo* list = _pen) if (!GetPointerPenInfoHistory(id, ref count, list) || count == 0) return false;
                var points = new Easel.Point[Math.Min(count, _pen.Length)];
                // The newest comes first.
                for (var i = 0; i < points.Length; i++)
                {
                    var info = _pen[points.Length - 1 - i];
                    ScreenToClient(Handle, ref info.At);
                    points[i] = new Easel.Point(info.At.X, info.At.Y, info.Pressure / 1024.0, info.TiltX, info.TiltY);
                }
                if (message == 0x246) _easel.Down(points[^1], PointerType.Pen, (_pen[0].PenFlags & 6) != 0);
                else if (message == 0x247) _easel.Up(points[^1]);
                else _easel.Move(points, PointerType.Pen);
                return true;
            default: return false;
        }
    }
}
