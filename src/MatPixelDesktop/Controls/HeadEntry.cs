using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>An entry of the editor in a menu: icon, words and keys; a tick takes the place of the icon.</summary>
internal sealed class HeadEntry : MenuItem
{
    private readonly HeadItem _item;
    private readonly MatIcon _icon;
    private readonly TextBlock _keys;

    public HeadEntry(HeadItem item, Action<string> run)
    {
        _item = item;
        _icon = new MatIcon { Icon = item.Icon, Size = 16 };
        // Fluent leaves room for its own key text, which knows only English.
        _keys = new TextBlock { Text = item.Keys ?? "", Margin = new Thickness(32, 0, -18, 0), HorizontalAlignment = HorizontalAlignment.Right }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        Grid.SetColumn(_keys, 1);
        (Header, Icon, FocusAdorner) = (new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { new TextBlock { Text = item.Text }, _keys } }, _icon, null);
        this.Named(item.Text);
        Click += (_, _) => run(item.Id);
    }

    protected override Type StyleKeyOverride => typeof(MenuItem);

    public void Show(HeadState state)
    {
        IsEnabled = !state.Off.Contains(_item.Id);
        _icon.Opacity = _keys.Opacity = IsEnabled ? 1 : 0.4;
        if (state.Marks.Contains(_item.Id)) _icon.Icon = state.On.Contains(_item.Id) ? "check" : _item.Icon;
    }

    /// <summary>A whole menu as it is now, with its lines.</summary>
    public static IEnumerable<Control> Menu(IReadOnlyList<HeadItem> items, HeadState? state, Action<string> run)
    {
        foreach (var item in Tidy(items))
        {
            if (item.Line)
            {
                yield return new Separator().Use(BackgroundProperty, "Mat.Border");
                continue;
            }
            var entry = new HeadEntry(item, run);
            if (state is not null) entry.Show(state);
            yield return entry;
        }
    }

    /// <summary>No line at the ends and never two of them.</summary>
    internal static IEnumerable<HeadItem> Tidy(IReadOnlyList<HeadItem> items)
    {
        HeadItem? line = null;
        var hasBegun = false;
        foreach (var item in items)
        {
            if (item.Line)
            {
                line = item;
                continue;
            }
            if (line is not null && hasBegun) yield return line;
            (line, hasBegun) = (null, true);
            yield return item;
        }
    }
}
