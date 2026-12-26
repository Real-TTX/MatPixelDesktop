using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using static MatPixelDesktop.Browser.ObjectiveC;

namespace MatPixelDesktop.Browser;

/// <summary>What a program with a browser in it needs on macOS: the menu "Edit": without it Cmd+C and Cmd+V reach no web page.</summary>
internal static class Mac
{
    /// <summary>For the fields of the window.</summary>
    public static NativeMenu EditMenu(Window window)
    {
        var edit = new NativeMenu();
        void Add(string text, Key key, Action<TextBox> own, KeyModifiers more = KeyModifiers.None)
        {
            var item = new NativeMenuItem(text) { Gesture = new KeyGesture(key, KeyModifiers.Meta | more) };
            item.Click += (_, _) =>
            {
                if (window.FocusManager?.GetFocusedElement() is TextBox box) own(box);
            };
            edit.Add(item);
        }
        Add(T("Widerrufen", "Undo"), Key.Z, box => box.Undo());
        Add(T("Wiederholen", "Redo"), Key.Z, box => box.Redo(), KeyModifiers.Shift);
        edit.Add(new NativeMenuItemSeparator());
        Add(T("Ausschneiden", "Cut"), Key.X, box => box.Cut());
        Add(T("Kopieren", "Copy"), Key.C, box => box.Copy());
        Add(T("Einsetzen", "Paste"), Key.V, box => box.Paste());
        Add(T("Alles auswählen", "Select All"), Key.A, box => box.SelectAll());
        return new NativeMenu { new NativeMenuItem(T("Bearbeiten", "Edit")) { Menu = edit } };
    }

    /// <summary>"copy:" and the like for whatever has the keys: a field of the page.</summary>
    public static void SendToField(string action) => SendBool(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("sendAction:to:from:"), Selector(action), IntPtr.Zero, IntPtr.Zero);

    /// <summary>In the Dock, or only in the menu bar.</summary>
    public static void ShowInDock(bool isShown)
    {
        var application = Send(Class("NSApplication"), Selector("sharedApplication"));
        // NSApplicationActivationPolicyRegular, …Accessory
        SendBool(application, Selector("setActivationPolicy:"), isShown ? 0 : 1);
        if (isShown) SendVoid(application, Selector("activateIgnoringOtherApps:"), true);
    }
}
