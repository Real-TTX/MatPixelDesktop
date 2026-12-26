using Avalonia.Controls;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The menu bar of a Mac: the menus of the editor while somebody edits, else only "Edit" for the fields of the window.</summary>
/// <remarks>WebKit shows a key with ⌘ to the page first. The menu gets what the page does not want: everything while nothing of the page has the keys, and what belongs to a field somebody writes in.</remarks>
internal sealed class MenuBar
{
    /// <summary>In a field they mean the text, and the system knows how.</summary>
    private static readonly Dictionary<string, string> OfField = new() { ["undo"] = "undo:", ["redo"] = "redo:", ["cut"] = "cut:", ["copy"] = "copy:", ["paste"] = "paste:", ["selectAll"] = "selectAll:" };
    /// <summary>They are in the menu of the program, below its name.</summary>
    private static readonly string[] OfProgram = ["settings", "about"];
    private readonly Window _window;
    private readonly Func<bool> _isEditing;
    private readonly Action<string> _run;
    /// <summary>There is one for as long as the window lives: Avalonia cannot put another one in its place on a Mac, only change what is in it.</summary>
    private readonly NativeMenu _bar = [];
    private readonly NativeMenuItem _own;
    private readonly List<(HeadItem Item, NativeMenuItem Entry)> _entries = [];
    private List<NativeMenuItem> _menus = [];
    private HeadState? _state;

    public MenuBar(Window window, Func<bool> isEditing, Action<string> run)
    {
        (_window, _isEditing, _run) = (window, isEditing, run);
        _own = Mac.EditMenu(window);
        _bar.Add(_own);
        NativeMenu.SetMenu(window, _bar);
    }

    /// <summary>For tests.</summary>
    internal static Action<string> SendToField { get; set; } = Mac.SendToField;

    /// <summary>Somebody writes in a field of the window, not of the page.</summary>
    public bool IsTyping
    {
        get;
        set
        {
            field = value;
            ShowEntries();
        }
    }

    public void Show(HeadMenus menus)
    {
        _entries.Clear();
        _menus = [];
        foreach (var menu in menus.Menus)
        {
            var items = new NativeMenu();
            foreach (var item in EditorHead.Tidy([.. menu.Items.Where(item => !OfProgram.Contains(item.Id))]))
            {
                if (item.Line) items.Add(new NativeMenuItemSeparator());
                else items.Add(Make(item));
            }
            _menus.Add(new NativeMenuItem(menu.Text) { Menu = items });
        }
        ShowEntries();
        Arrange();
    }

    /// <param name="state">Null: a page that comes has said nothing yet.</param>
    public void Show(HeadState? state)
    {
        _state = state;
        ShowEntries();
    }

    /// <summary>After a change between the editor and the pages of the program.</summary>
    public void Arrange()
    {
        List<NativeMenuItem> wanted = _isEditing() && _menus.Count > 0 ? _menus : [_own];
        if (_bar.Items.SequenceEqual(wanted)) return;
        _bar.Items.Clear();
        foreach (var item in wanted) _bar.Add(item);
    }

    private NativeMenuItem Make(HeadItem item)
    {
        var entry = new NativeMenuItem(item.Text) { Gesture = EditorKeys.GestureOf(item.Key) };
        entry.Click += (_, _) => Choose(item.Id);
        _entries.Add((item, entry));
        return entry;
    }

    internal void Choose(string id)
    {
        if (IsTyping && Mac.OfField.TryGetValue(id, out var own))
        {
            if (_window.FocusManager?.GetFocusedElement() is TextBox box) own(box);
        }
        else if (_state?.Typing is not null && OfField.TryGetValue(id, out var action)) SendToField(action);
        else _run(id);
    }

    private void ShowEntries()
    {
        foreach (var (item, entry) in _entries)
        {
            var isTyping = (IsTyping || _state?.Typing is not null) && OfField.ContainsKey(item.Id);
            entry.IsEnabled = isTyping || _state is not null && _state.Typing != "dialog" && !_state.Off.Contains(item.Id);
            if (_state?.Marks.Contains(item.Id) != true) continue;
            entry.ToggleType = NativeMenuItemToggleType.CheckBox;
            entry.IsChecked = _state.On.Contains(item.Id);
        }
    }
}
