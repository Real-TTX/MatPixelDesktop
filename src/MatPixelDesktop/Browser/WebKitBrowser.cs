using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform;
using static MatPixelDesktop.Browser.ObjectiveC;

namespace MatPixelDesktop.Browser;

/// <summary>WKWebView (Safari's engine) as a native view, without a binding library.</summary>
internal sealed class WebKitBrowser(BrowserOptions options) : NativeControlHost, IBrowser
{
    private static IntPtr _delegateType, _frameType, _viewType;
    /// <summary>There is one editor, and macOS calls a function without an object of .NET.</summary>
    private static WebKitBrowser? _only;
    private readonly TaskCompletionSource _isMade = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IntPtr _view, _delegate;
    /// <summary>A pen is near, and it is the end that wipes.</summary>
    private bool _isPen, _isWiping;

    public Control Control => this;
    public event Action? Crashed;
    /// <summary>WebKit ends a page by itself that uses too much; it never tells of one that only takes long.</summary>
    public event Action? Stuck { add { } remove { } }
    public Func<char?, bool>? OpensMenu { get; set; }

    public async Task StartAsync()
    {
        await _isMade.Task;
        // From macOS 13.3 on Safari's inspector opens only what allows it.
        if (options.IsDeveloper && Knows(_view, "setInspectable:")) SendVoid(_view, Selector("setInspectable:"), true);
    }

    public void Navigate(Uri address)
    {
        if (_view == IntPtr.Zero) return;
        var url = Send(Class("NSURL"), Selector("URLWithString:"), Text(address.AbsoluteUri));
        Send(_view, Selector("loadRequest:"), Send(Class("NSURLRequest"), Selector("requestWithURL:"), url));
    }

    public void TakeFocus()
    {
        var window = _view == IntPtr.Zero ? IntPtr.Zero : Send(_view, Selector("window"));
        if (window != IntPtr.Zero) Send(window, Selector("makeFirstResponder:"), _view);
    }

    /// <summary>The menus of a Mac take no keys from the page.</summary>
    public void GiveFocus() { }

    /// <summary>The page follows the look of the window, and that one MatDesktop sets.</summary>
    public void UseTheme(string theme) { }

    /// <summary>Without an answer: that would need a block.</summary>
    public Task RunAsync(string script)
    {
        if (_view != IntPtr.Zero) Send(_view, Selector("evaluateJavaScript:completionHandler:"), Text(script), IntPtr.Zero);
        return Task.CompletedTask;
    }

    /// <summary>For tests/RealWindow: the page draws also while the screen is locked, as if somebody saw it.</summary>
    internal void CountAsSeen()
    {
        if (Knows(_view, "_setWindowOcclusionDetectionEnabled:")) SendVoid(_view, Selector("_setWindowOcclusionDetectionEnabled:"), false);
    }

    /// <summary>For tests/RealWindow: the process of the page, 0 when this WebKit does not tell.</summary>
    internal int PageProcess => Knows(_view, "_webProcessIdentifier") ? (int)Send(_view, Selector("_webProcessIdentifier")) : 0;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        Load("/System/Library/Frameworks/WebKit.framework/WebKit");
        _only = this;
        var configuration = Send(Send(Class("WKWebViewConfiguration"), Selector("alloc")), Selector("init"));
        // The start page may lie over the editor for hours, and it still has to hear a file that comes in and the end (WKInactiveSchedulingPolicyNone).
        const int NeverPaused = 2;
        var preferences = Send(configuration, Selector("preferences"));
        if (Knows(preferences, "setInactiveSchedulingPolicy:")) Send(preferences, Selector("setInactiveSchedulingPolicy:"), NeverPaused);
        if (options.IsSeparate && Knows(Class("WKWebsiteDataStore"), "dataStoreForIdentifier:"))
        {
            var id = new Guid(MD5.HashData(Encoding.UTF8.GetBytes(options.DataFolder))).ToString();
            Send(configuration, Selector("setWebsiteDataStore:"), Send(Class("WKWebsiteDataStore"), Selector("dataStoreForIdentifier:"), Send(Send(Class("NSUUID"), Selector("alloc")), Selector("initWithUUIDString:"), Text(id))));
        }
        var size = new Rectangle(0, 0, 800, 600);
        _view = Send(Send(ViewType(), Selector("alloc")), Selector("initWithFrame:configuration:"), size, configuration);
        Send(configuration, Selector("release"));
        _delegate = Send(Send(DelegateType(), Selector("alloc")), Selector("init"));
        Send(_view, Selector("setNavigationDelegate:"), _delegate);
        Send(_view, Selector("setUIDelegate:"), _delegate);
        var frame = Send(Send(FrameType(), Selector("alloc")), Selector("initWithFrame:"), size);
        const int GrowsWithIt = 2 | 16;
        Send(_view, Selector("setAutoresizingMask:"), GrowsWithIt);
        Send(frame, Selector("addSubview:"), _view);
        _isMade.TrySetResult();
        return new PlatformHandle(frame, "NSView");
    }

    /// <summary>The view between the browser and the window. Without it no key with ⌘ that the page leaves alone reaches the menu bar.</summary>
    /// <remarks>WebKit asks the views above it whether they want the command of a key, and sends the key on when none does. The view of Avalonia takes every command and does nothing with it, so they go around it to the window.
    /// Plain keys end here: the window would only beep.</remarks>
    private static unsafe IntPtr FrameType()
    {
        if (_frameType != IntPtr.Zero) return _frameType;
        var type = NewClass(Class("NSView"), "MatPixelBrowserFrame", 0);
        AddMethod(type, Selector("doCommandBySelector:"), (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)&OnCommand, "v@::");
        AddMethod(type, Selector("keyDown:"), (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)&OnKey, "v@:@");
        Register(type);
        return _frameType = type;
    }

    [UnmanagedCallersOnly]
    private static void OnCommand(IntPtr self, IntPtr command, IntPtr wanted) => Send(Send(self, Selector("window")), command, wanted);

    [UnmanagedCallersOnly]
    private static void OnKey(IntPtr self, IntPtr command, IntPtr key) { }

    // ---------------------------------------------------------------------------------------- a pen

    /// <summary>The web view that also tells the page how hard a pen presses: to WebKit it is a mouse (docs/HOST.md of MatPixel, "A pen on a Mac").</summary>
    private static unsafe IntPtr ViewType()
    {
        if (_viewType != IntPtr.Zero) return _viewType;
        var type = NewClass(Class("WKWebView"), "MatPixelWebView", 0);
        delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> onMouse = &OnMouse;
        foreach (var name in new[] { "mouseDown:", "mouseDragged:", "mouseMoved:", "mouseUp:", "tabletProximity:" }) AddMethod(type, Selector(name), (IntPtr)onMouse, "v@:@");
        Register(type);
        return _viewType = type;
    }

    [UnmanagedCallersOnly]
    private static unsafe void OnMouse(IntPtr self, IntPtr command, IntPtr e)
    {
        const int Up = 2, Proximity = 24;
        var type = (int)Send(e, Selector("type"));
        // The end of a touch is one with the last pressure, not with none.
        if (type != Up) _only?.TellPen(e, type == Proximity);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Method(Class("WKWebView"), command))(self, command, e);
        if (type == Up) _only?.TellPen(e, isProximity: false);
    }

    /// <summary>Before the browser hears of the same movement.</summary>
    private void TellPen(IntPtr e, bool isProximity)
    {
        // Of a mouse, a point of a pen, or a pen that comes or goes.
        const int Point = 1, ComesOrGoes = 2, Eraser = 3;
        var kind = isProximity ? ComesOrGoes : (int)Send(e, Selector("subtype"));
        if (kind == ComesOrGoes) _isWiping = (int)Send(e, Selector("pointingDeviceType")) == Eraser;
        var isPen = kind == Point || (kind == ComesOrGoes && SendBool(e, Selector("isEnteringProximity")));
        if (!isPen && !_isPen) return;
        _isPen = isPen;
        var pressure = kind == Point ? SendFloat(e, Selector("pressure")) : 0;
        _ = RunAsync($"window.matpixel?.takePen({(isPen ? pressure.ToString("0.####", CultureInfo.InvariantCulture) : "null")}, {(_isWiping ? "true" : "false")})");
    }

    /// <summary>A class of Objective-C with the two calls that matter here.</summary>
    private static unsafe IntPtr DelegateType()
    {
        if (_delegateType != IntPtr.Zero) return _delegateType;
        var type = NewClass(Class("NSObject"), "MatPixelBrowserDelegate", 0);
        AddMethod(type, Selector("webViewWebContentProcessDidTerminate:"), (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)&OnTerminated, "v@:@");
        AddMethod(type, Selector("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:"), (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr>)&OnNewWindow, "@@:@@@@");
        Register(type);
        return _delegateType = type;
    }

    /// <summary>The page has crashed or used too much memory.</summary>
    [UnmanagedCallersOnly]
    private static void OnTerminated(IntPtr self, IntPtr command, IntPtr view) => Ui.Post(() => _only?.Crashed?.Invoke());

    /// <summary>A link that opens beside the editor: that is for the browser of the system.</summary>
    [UnmanagedCallersOnly]
    private static IntPtr OnNewWindow(IntPtr self, IntPtr command, IntPtr view, IntPtr configuration, IntPtr action, IntPtr features)
    {
        var address = Words(Send(Send(Send(action, Selector("request")), Selector("URL")), Selector("absoluteString")));
        if (Uri.TryCreate(address, UriKind.Absolute, out var link) && link.Scheme is "https" or "http" && link.Host != "127.0.0.1") Ui.Post(() => Ui.OpenExternal(address!));
        return IntPtr.Zero;
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Send(_view, Selector("stopLoading"));
        Send(_view, Selector("setNavigationDelegate:"), IntPtr.Zero);
        Send(_view, Selector("setUIDelegate:"), IntPtr.Zero);
        Send(_view, Selector("removeFromSuperview"));
        Send(_view, Selector("release"));
        Send(control.Handle, Selector("release"));
        Send(_delegate, Selector("release"));
        _view = _delegate = IntPtr.Zero;
    }
}
