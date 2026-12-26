namespace MatPixelDesktop.Core.Models;

// The head of the editor, which this program draws itself: docs/HOST.md of MatPixel, "Parts the app draws". The editor sends all of it; nothing is made up here.

/// <summary>An entry of a menu, or the line between two groups.</summary>
/// <param name="Icon">A name of MatPixel's sprites.</param>
/// <param name="Key">"ctrl+z" (⌘ on a Mac); null for an entry without a key.</param>
/// <param name="Keys">The same as it is written on this keyboard.</param>
/// <param name="Items">A button that opens a menu has these.</param>
public sealed record HeadItem(string Id = "", string Text = "", string Icon = "", string? Key = null, string? Keys = null, bool Line = false, IReadOnlyList<HeadItem>? Items = null)
{
    /// <summary>"Rückgängig (Strg+Z)", for a button without words.</summary>
    public string Hint => Keys is null ? Text : $"{Text} ({Keys})";
}

public sealed record HeadMenu(string Id, string Text, IReadOnlyList<HeadItem> Items);

/// <param name="Keys">Every key of the editor and the command it means.</param>
public sealed record HeadMenus(IReadOnlyList<HeadMenu> Menus, IReadOnlyDictionary<string, string> Keys)
{
    public HeadItem? Find(string id) => Menus.SelectMany(menu => menu.Items).FirstOrDefault(item => item.Id == id);
}

public sealed record HeadPicture(string Id, string Name, bool Unsaved);

/// <summary>The button on the right: export, or back to the app a photo came from.</summary>
public sealed record HeadButton(string Id, string Text, string Hint);

/// <param name="Off">The commands that cannot run now.</param>
/// <param name="Marks">The entries that can have a tick, and <paramref name="On"/> those that have it.</param>
/// <param name="Active">The picture in front.</param>
/// <param name="Saving">none, busy, saving, saved, failed or off; <paramref name="Text"/> says it.</param>
/// <param name="Typing">"dialog" while a question of the page waits, "field" while somebody writes, else null.</param>
public sealed record HeadState(IReadOnlyList<string> Off, IReadOnlyList<string> Marks, IReadOnlyList<string> On, IReadOnlyList<HeadPicture> Pictures, string? Active, HeadButton Main, string Saving, string Text, string? Typing);
