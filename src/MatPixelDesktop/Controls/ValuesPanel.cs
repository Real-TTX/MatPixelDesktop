using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using MatDesktop;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The values of an adjustment, of effects, of a filling or of a filter at the top of the right column, as long as the editor has them open.</summary>
internal sealed class ValuesPanel : DockPanel
{
    private readonly ToolOrders _orders;
    private readonly MatIcon _icon = new() { Size = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = Ui.Text("", wraps: false);
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Border _foot;
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public ValuesPanel(ToolOrders orders)
    {
        _orders = orders;
        IsVisible = false;
        _icon.Use(MatIcon.ForegroundProperty, "Mat.TextMuted");
        (_title.FontWeight, _title.VerticalAlignment) = (Avalonia.Media.FontWeight.SemiBold, VerticalAlignment.Center);
        var close = Ui.IconButton("x", T("Schließen", "Close"), () => Press("close"));
        (close.Focusable, close.Width, close.Height, close.MinHeight, close.Padding) = (false, 32, 32, 0, default);
        Grid.SetColumn(_title, 1);
        Grid.SetColumn(close, 2);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 9, Margin = new Thickness(12, 8, 8, 4), Children = { _icon, _title, close } };
        _foot = new Border { Padding = new Thickness(12, 4, 12, 12), Child = _buttons };
        SetDock(head, Dock.Top);
        SetDock(_foot, Dock.Bottom);
        Children.AddRange([head, _foot, _scroll]);
    }

    public FormView? Form { get; private set; }
    public EditorForm? Card { get; private set; }

    /// <summary>Somebody has begun to type or is done.</summary>
    public event Action? KeysChanged;

    public void Show(EditorForm? card)
    {
        if (card is not null && card.Id == Card?.Id) return;
        (Card, IsVisible, Form) = (card, card is not null, null);
        _buttons.Children.Clear();
        _scroll.Content = null;
        if (card is null)
        {
            KeysChanged?.Invoke();
            return;
        }
        (_icon.Icon, _title.Text) = (card.Icon, card.Title);
        this.Named(card.Title);
        Form = new FormView(card, _orders, isDialog: false) { Margin = new Thickness(12, 2, 12, 8), IsVisible = false };
        Form.KeysChanged += () => KeysChanged?.Invoke();
        (_scroll.Content, _scroll.Offset) = (Form, default);
        foreach (var item in card.Buttons)
        {
            var button = new Button { Content = item.Text, Focusable = false, Height = 30, MinHeight = 0, Padding = new Thickness(12, 0) }.Named(item.Text);
            if (item.Look == "main") button.Theme = Ui.Theme("MatButton.Primary");
            button.Click += (_, _) => Press(item.Id);
            _buttons.Children.Add(button);
        }
        _foot.IsVisible = card.Buttons.Count > 0;
    }

    public void Show(FormState? values)
    {
        if (values is null || values.Id != Card?.Id) return;
        Form!.Show(values);
        Form.IsVisible = true;
    }

    public void Show(FormCounts? counts)
    {
        if (counts is not null && counts.Id == Card?.Id) Form!.Show(counts);
    }

    private void Press(string button)
    {
        if (Card is not { } card) return;
        Form!.Flush();
        _orders.PressIn(card.Id, button);
    }
}
