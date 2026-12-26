using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Threading;
using MatPixelDesktop.Browser;
using static MatPixelDesktop.Browser.ObjectiveC;

namespace NativeCanvas.Window;

/// <summary>What watches one pixel.</summary>
internal interface IEye : IDisposable
{
    /// <summary>True when the system tells when a picture was shown.</summary>
    bool IsExact { get; }
    string Name { get; }
    string? Problem { get; }
    (int Colour, long Ticks)? Next(int x, int y, int timeout);
}

/// <summary>A mouse or a pen for the own window of a Mac: the events go into the window itself, the pointer of the person stays where it is.</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacHand(nint window, bool isPen, bool isPage) : Hand
{
    private const string Graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [StructLayout(LayoutKind.Sequential)] private struct Spot { public double X, Y; }
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint MouseEvent(nint type, nint selector, nuint kind, Spot at, nuint flags, double time, nint window, nint context, nint number, nint clicks, float pressure);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern Rectangle Frame(nint window, nint selector);
    [DllImport(Graphics)] private static extern void CGEventSetIntegerValueField(nint e, uint field, long value);
    [DllImport(Graphics)] private static extern void CGEventSetDoubleValueField(nint e, uint field, double value);
    [DllImport(Graphics)] private static extern Rectangle CGDisplayBounds(uint display);
    [DllImport(Graphics)] private static extern uint CGMainDisplayID();

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint Hit(nint view, nint selector, Spot at);
    private nint _view;

    private void Post(nuint kind, int x, int y, double pressure) => Dispatcher.UIThread.Post(() =>
    {
        var frame = Frame(window, Selector("frame"));
        // The screen counts from above, a window from below.
        var at = new Spot { X = x - frame.X, Y = CGDisplayBounds(CGMainDisplayID()).Height - y - frame.Y };
        var type = Class("NSEvent");
        var e = MouseEvent(type, Selector("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"), kind, at, 0, Environment.TickCount64 / 1000.0,
            Send(window, Selector("windowNumber")), 0, 0, 1, (float)pressure);
        if (isPen)
        {
            var raw = Send(e, Selector("CGEvent"));
            CGEventSetIntegerValueField(raw, 7, 1);
            CGEventSetDoubleValueField(raw, 2, pressure);
            CGEventSetDoubleValueField(raw, 19, pressure);
            CGEventSetDoubleValueField(raw, 20, 0.33);
            CGEventSetDoubleValueField(raw, 21, -0.22);
            e = Send(type, Selector("eventWithCGEvent:"), raw);
        }
        if (!isPage)
        {
            Send(window, Selector("sendEvent:"), e);
            return;
        }
        // Straight to the page: a window that is not the active one would keep the click for itself, and behind a locked screen none is active.
        if (kind is 1 or 5) _view = Hit(Send(window, Selector("contentView")), Selector("hitTest:"), at);
        Send(_view, Selector(kind switch { 1 => "mouseDown:", 2 => "mouseUp:", 5 => "mouseMoved:", _ => "mouseDragged:" }), e);
    }, DispatcherPriority.Send);

    public override void Hover(int x, int y) => Post(5, x, y, 0);
    public override void Down(int x, int y, double pressure) => Post(1, x, y, pressure);
    public override void Move(int x, int y, double pressure) => Post(6, x, y, pressure);
    public override void Up(int x, int y) => Post(2, x, y, 0);
}

/// <summary>Takes pictures of one point of the own window, as the window server has it, one after the other.</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacEye(nint window) : IEye
{
    private const string Graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [DllImport(Graphics)] private static extern nint CGWindowListCreateImage(Rectangle bounds, uint option, uint window, uint image);
    [DllImport(Graphics)] private static extern nint CGImageGetDataProvider(nint image);
    [DllImport(Graphics)] private static extern nint CGDataProviderCopyData(nint provider);
    [DllImport(Foundation)] private static extern nint CFDataGetBytePtr(nint data);
    [DllImport(Foundation)] private static extern void CFRelease(nint thing);
    private readonly uint _id = (uint)Send(window, Selector("windowNumber"));
    private readonly List<double> _costs = [];

    public bool IsExact => false;
    public string Name => $"pictures of the window, one every {(_costs.Count == 0 ? 0 : _costs.Order().ElementAt(_costs.Count / 2)):0.0} ms";
    public string? Problem => null;

    public (int Colour, long Ticks)? Next(int x, int y, int timeout)
    {
        var start = Stopwatch.GetTimestamp();
        var image = CGWindowListCreateImage(new Rectangle(x, y, 1, 1), 8, _id, 1);
        var end = Stopwatch.GetTimestamp();
        if (image == 0) return null;
        _costs.Add(Stopwatch.GetElapsedTime(start, end).TotalMilliseconds);
        var data = CGDataProviderCopyData(CGImageGetDataProvider(image));
        var colour = Marshal.ReadInt32(CFDataGetBytePtr(data));
        CFRelease(data);
        CFRelease(image);
        // Between two pictures of a view there may be nothing at all for a moment.
        return colour >>> 24 == 0 ? null : (colour & 0xFFFFFF, end);
    }

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint Representation(nint bitmap, nint selector, nuint kind, nint properties);

    public static void Save(nint window, string file)
    {
        var image = CGWindowListCreateImage(new Rectangle(double.PositiveInfinity, double.PositiveInfinity, 0, 0), 8, (uint)Send(window, Selector("windowNumber")), 1);
        if (image == 0) return;
        var bitmap = Send(Send(Class("NSBitmapImageRep"), Selector("alloc")), Selector("initWithCGImage:"), image);
        if (Bytes(Representation(bitmap, Selector("representationUsingType:properties:"), 4, Send(Class("NSDictionary"), Selector("dictionary")))) is { } png) File.WriteAllBytes(file, png);
    }

    public void Dispose() { }
}
