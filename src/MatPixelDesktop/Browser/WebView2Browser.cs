#if WINDOWS
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using MatDesktop;
using Microsoft.Web.WebView2.Core;

namespace MatPixelDesktop.Browser;

/// <summary>WebView2 (Edge's engine, a part of Windows 10 and 11) in a child window.</summary>
internal sealed class WebView2Browser : NativeControlHost, IBrowser
{
    private const int WsChild = 0x40000000, WsVisible = 0x10000000, WsClipChildren = 0x02000000;
    private readonly TaskCompletionSource<IntPtr> _window = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IntPtr _hwnd;
    private readonly BrowserOptions _options;
    private CoreWebView2Controller? _controller;
    private TopLevel? _topLevel;
    private string? _origin;
    private string _theme = "system";

    public WebView2Browser(BrowserOptions options)
    {
        _options = options;
        SizeChanged += (_, _) => Fit();
        ActualThemeVariantChanged += (_, _) => UseColours();
    }

    public Control Control => this;
    public event Action? Crashed;
    public event Action? Stuck;
    public Func<char?, bool>? OpensMenu { get; set; }

    public async Task StartAsync()
    {
        var hwnd = await _window.Task;
        try
        {
            Directory.CreateDirectory(_options.DataFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, _options.DataFolder, new CoreWebView2EnvironmentOptions { Language = Code });
            _controller = await environment.CreateCoreWebView2ControllerAsync(hwnd);
        }
        catch (Exception exception) when (exception is WebView2RuntimeNotFoundException or COMException or ArgumentException or InvalidOperationException)
        {
            throw new BrowserMissingException(exception.Message, exception);
        }
        var core = _controller.CoreWebView2;
        core.Settings.IsStatusBarEnabled = core.Settings.IsZoomControlEnabled = core.Settings.IsPasswordAutosaveEnabled = core.Settings.IsGeneralAutofillEnabled = false;
        // Two fingers zoom the picture, not the page.
        core.Settings.IsPinchZoomEnabled = core.Settings.IsSwipeNavigationEnabled = core.Settings.IsReputationCheckingRequired = false;
        // F5, Ctrl+P and the like belong to the editor.
        core.Settings.AreBrowserAcceleratorKeysEnabled = core.Settings.AreDevToolsEnabled = _options.IsDeveloper;
        core.NavigationStarting += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) && address.Authority == _origin) return;
            e.Cancel = true;
            if (address?.Scheme is "https" or "http") Ui.OpenExternal(address.ToString());
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) && address.Scheme is "https" or "http" && address.Authority != _origin) Ui.OpenExternal(e.Uri);
        };
        // "Back", "Reload" and "Print" have no place in a program; in a field the menu is useful.
        core.ContextMenuRequested += (_, e) => e.Handled = !_options.IsDeveloper && !e.ContextMenuTarget.IsEditable;
        // Only the page of this program is ever in here.
        core.PermissionRequested += (_, e) => e.State = e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
        core.ProcessFailed += (_, e) => Ui.Post(() => OnFailed(e.ProcessFailedKind));
        _controller.AcceleratorKeyPressed += OnAcceleratorKey;
        UseTheme(_theme);
        UseColours();
        Fit();
        // Also while the start page lies over it: the editor may still be keeping its pictures.
        _controller.IsVisible = true;
    }

    /// <summary>Alt with a letter and F10 belong to the menus of a window; the page has the keys, so it is asked here. With Ctrl it is AltGr, which writes characters.</summary>
    private void OnAcceleratorKey(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
    {
        const uint F10 = 0x79;
        const int Shift = 0x10, Control = 0x11;
        if (e.KeyEventKind != CoreWebView2KeyEventKind.SystemKeyDown || GetKeyState(Control) < 0 || GetKeyState(Shift) < 0) return;
        char? letter = e.VirtualKey is >= 'A' and <= 'Z' ? (char)e.VirtualKey : null;
        if ((letter is null && e.VirtualKey != F10) || OpensMenu?.Invoke(letter) != true) return;
        e.Handled = true;
    }

    /// <summary>The pictures wait in the browser's own store: the editor brings them back as soon as there is a page again.</summary>
    private async void OnFailed(CoreWebView2ProcessFailedKind kind)
    {
        if (_hwnd == IntPtr.Zero) return;
        switch (kind)
        {
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                Stuck?.Invoke();
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
                Crashed?.Invoke();
                break;
            // With this one everything is gone: only a new browser helps.
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                _controller = null;
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt));
                        if (_hwnd == IntPtr.Zero) return;
                        await StartAsync();
                        break;
                    }
                    // The old process still holds its folder for a moment.
                    catch (BrowserMissingException) when (attempt < 5) { }
                    catch (BrowserMissingException) { return; }
                }
                Crashed?.Invoke();
                break;
        }
    }

    public void Navigate(Uri address)
    {
        _origin = address.Authority;
        _controller?.CoreWebView2.Navigate(address.AbsoluteUri);
    }

    public void TakeFocus() => _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);

    public void GiveFocus()
    {
        if (_topLevel?.TryGetPlatformHandle() is { } handle) SetFocus(handle.Handle);
    }

    public void UseTheme(string theme)
    {
        _theme = theme;
        if (_controller is not null)
            _controller.CoreWebView2.Profile.PreferredColorScheme = theme switch { "light" => CoreWebView2PreferredColorScheme.Light, "dark" => CoreWebView2PreferredColorScheme.Dark, _ => CoreWebView2PreferredColorScheme.Auto };
    }

    public Task RunAsync(string script) => _controller?.CoreWebView2.ExecuteScriptAsync(script) ?? Task.CompletedTask;

    /// <summary>For tests/RealWindow.</summary>
    internal Task CrashPageAsync() => _controller!.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.crash", "{}");

    /// <summary>For tests/RealWindow.</summary>
    internal uint BrowserProcess => _controller?.CoreWebView2.BrowserProcessId ?? 0;

    /// <summary>Before a page has drawn anything it is as light or as dark as the window.</summary>
    private void UseColours()
    {
        if (_controller is null) return;
        var colour = MatTheme.ToColor(MatTheme.ColorOf("--mat-surface"));
        _controller.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, colour.R, colour.G, colour.B);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is Window window) window.PositionChanged += OnMoved;
        if (_topLevel is not null) _topLevel.ScalingChanged += OnScaled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is Window window) window.PositionChanged -= OnMoved;
        if (_topLevel is not null) _topLevel.ScalingChanged -= OnScaled;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnMoved(object? sender, PixelPointEventArgs e) => _controller?.NotifyParentWindowPositionChanged();
    private void OnScaled(object? sender, EventArgs e) => Fit();

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _hwnd = CreateWindowEx(0, "Static", "", WsChild | WsVisible | WsClipChildren, 0, 0, 100, 100, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        _window.TrySetResult(_hwnd);
        return new PlatformHandle(_hwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _controller?.Close();
        _controller = null;
        DestroyWindow(control.Handle);
        _hwnd = IntPtr.Zero;
    }

    private void Fit()
    {
        if (_controller is null || _hwnd == IntPtr.Zero || Bounds.Width < 1) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        _controller.Bounds = new System.Drawing.Rectangle(0, 0, (int)Math.Round(Bounds.Width * scale), (int)Math.Round(Bounds.Height * scale));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);
}
#endif
