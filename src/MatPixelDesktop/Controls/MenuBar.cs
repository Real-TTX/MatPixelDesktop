using Avalonia.Controls;
using MatPixelDesktop.Browser;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The menu bar of a Mac: the menus of the editor while somebody edits, else only "Edit" for the fields of the window.</summary>
/// <remarks>WebKit shows a key with ⌘ to the page first. The menu gets what the page does not want: everything while nothing of the page has the keys, and what belongs to a field somebody writes in.</remarks>
internal sealed class MenuBar(Window window, Func<bool> isEditing, Action<string> run)
{
    /// <summary>In a field they mean the text, and the system knows how.</summary>
    private static readonly Dictionary<string, string> OfField = new() { ["undo"] = "undo:", ["redo"] = "redo:", ["cut"] = "cut:", ["copy"] = "copy:", ["paste"] = "paste:", ["selectAll"] = "selectAll:" };
    /// <summary>They are in the menu of the program, below its name.</summary>
    private static readonly string[] OfProgram = ["settings", "about"];
    private readonly NativeMenu _own = Mac.EditMenu(window);
    private readonly List<(HeadItem Item, NativeMenuItem Entry)> _entries = [];
    private NativeMenu? _menu;
    private HeadState? _state;

    /// <summary>For tests.</summary>
    internal static Action<string> SendToField { get; set; } = Mac.SendToField;

    public void Show(HeadMenus menus)
    {
        _entries.Clear();
        _menu = new NativeMenu();
        foreach (var menu in menus.Menus)
        {
            var items = new NativeMenu();
            foreach (var item in EditorHead.Tidy([.. menu.Items.Where(item => !OfProgram.Contains(item.Id))]))
            {
                if (item.Line) items.Add(new NativeMenuItemSeparator());
                else items.Add(Make(item));
            }
            _menu.Add(new NativeMenuItem(menu.Text) { Menu = items });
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
        var wanted = isEditing() && _menu is not null ? _menu : _own;
        if (NativeMenu.GetMenu(window) != wanted) NativeMenu.SetMenu(window, wanted);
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
        if (_state?.Typing is not null && OfField.TryGetValue(id, out var action)) SendToField(action);
        else run(id);
    }

    private void ShowEntries()
    {
        foreach (var (item, entry) in _entries)
        {
            var isTyping = _state?.Typing is not null && OfField.ContainsKey(item.Id);
            entry.IsEnabled = isTyping || _state is not null && _state.Typing != "dialog" && !_state.Off.Contains(item.Id);
            if (_state?.Marks.Contains(item.Id) != true) continue;
            entry.ToggleType = NativeMenuItemToggleType.CheckBox;
            entry.IsChecked = _state.On.Contains(item.Id);
        }
    }
}
