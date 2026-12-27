using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using System.Runtime.InteropServices;
using static MatPixelDesktop.Browser.ObjectiveC;

namespace MatPixelDesktop.Browser;

/// <summary>What a program with a browser in it needs on macOS: the menu "Edit": without it Cmd+C and Cmd+V reach no web page.</summary>
internal static class Mac
{
    /// <summary>What the commands of the editor mean in a field of the window.</summary>
    public static readonly IReadOnlyDictionary<string, Action<TextBox>> OfField = new Dictionary<string, Action<TextBox>>
    {
        ["undo"] = box => box.Undo(), ["redo"] = box => box.Redo(), ["cut"] = box => box.Cut(), ["copy"] = box => box.Copy(), ["paste"] = box => box.Paste(), ["selectAll"] = box => box.SelectAll()
    };

    /// <summary>For the fields of the window.</summary>
    public static NativeMenuItem EditMenu(Window window)
    {
        var edit = new NativeMenu();
        void Add(string text, Key key, string id, KeyModifiers more = KeyModifiers.None)
        {
            var item = new NativeMenuItem(text) { Gesture = new KeyGesture(key, KeyModifiers.Meta | more) };
            item.Click += (_, _) =>
            {
                if (window.FocusManager?.GetFocusedElement() is TextBox box) OfField[id](box);
            };
            edit.Add(item);
        }
        Add(T("Widerrufen", "Undo"), Key.Z, "undo");
        Add(T("Wiederholen", "Redo"), Key.Z, "redo", KeyModifiers.Shift);
        edit.Add(new NativeMenuItemSeparator());
        Add(T("Ausschneiden", "Cut"), Key.X, "cut");
        Add(T("Kopieren", "Copy"), Key.C, "copy");
        Add(T("Einsetzen", "Paste"), Key.V, "paste");
        Add(T("Alles auswählen", "Select All"), Key.A, "selectAll");
        return new NativeMenuItem(T("Bearbeiten", "Edit")) { Menu = edit };
    }

    /// <summary>"copy:" and the like for whatever has the keys: a field of the page.</summary>
    public static void SendToField(string action) => SendBool(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("sendAction:to:from:"), Selector(action), IntPtr.Zero, IntPtr.Zero);

    private static Action? _titleBarMoved;
    private static bool _isMoving;

    /// <summary>AppKit lays its title bar out again whenever it likes, not only when the window changes, and puts the traffic lights back into the corner.</summary>
    /// <param name="moved">Puts them into the middle of the bar; nothing happens when they are there.</param>
    public static unsafe void WatchTitleBar(Window window, Action moved)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } handle || handle == IntPtr.Zero) return;
        var close = Send(handle, Selector("standardWindowButton:"), IntPtr.Zero);
        if (close == IntPtr.Zero) return;
        if (_titleBarMoved is null)
        {
            var type = NewClass(Class("NSObject"), "MatPixelTitleBar", 0);
            delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> onMoved = &OnTitleBarMoved;
            AddMethod(type, Selector("moved:"), (IntPtr)onMoved, "v@:@");
            Register(type);
        }
        _titleBarMoved = moved;
        var observer = Send(Send(Class("MatPixelTitleBar"), Selector("alloc")), Selector("init"));
        var center = Send(Class("NSNotificationCenter"), Selector("defaultCenter"));
        // The button itself, and what is around it.
        foreach (var view in new[] { close, Send(Send(close, Selector("superview")), Selector("superview")) })
        {
            if (view == IntPtr.Zero) continue;
            SendVoid(view, Selector("setPostsFrameChangedNotifications:"), true);
            SendVoid(center, Selector("addObserver:selector:name:object:"), observer, Selector("moved:"), Text("NSViewFrameDidChangeNotification"), view);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnTitleBarMoved(IntPtr self, IntPtr command, IntPtr notification)
    {
        // At once, so nobody sees them in the corner; what this moves itself comes in here again.
        if (_isMoving) return;
        _isMoving = true;
        _titleBarMoved?.Invoke();
        _isMoving = false;
    }

    /// <summary>In the Dock, or only in the menu bar.</summary>
    public static void ShowInDock(bool isShown)
    {
        var application = Send(Class("NSApplication"), Selector("sharedApplication"));
        // NSApplicationActivationPolicyRegular, …Accessory
        SendBool(application, Selector("setActivationPolicy:"), isShown ? 0 : 1);
        if (isShown) SendVoid(application, Selector("activateIgnoringOtherApps:"), true);
    }
}
