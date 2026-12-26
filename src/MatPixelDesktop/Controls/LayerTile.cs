using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>A layer in the list. It stays the same while its row changes, so nothing under the pointer is ever replaced.</summary>
internal sealed class LayerItem(LayerRow row)
{
    private bool _isActive, _isOnMask, _isDragged, _hasGroups;
    private Bitmap? _picture, _mask;

    public LayerRow Row { get; private set; } = row;
    public event Action? Changed;

    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    /// <summary>Its mask is what somebody paints on.</summary>
    public bool IsOnMask { get => _isOnMask; set => Set(ref _isOnMask, value); }
    public bool IsDragged { get => _isDragged; set => Set(ref _isDragged, value); }
    /// <summary>Some layer of the list can be folded: then every row leaves room for the arrow, and what lies in a group stands behind its sign.</summary>
    public bool HasGroups { get => _hasGroups; set => Set(ref _hasGroups, value); }
    /// <summary>The last one there was, until the new one comes.</summary>
    public Bitmap? Picture { get => _picture; set => Set(ref _picture, value); }
    public Bitmap? Mask { get => _mask; set => Set(ref _mask, value); }

    public void Show(LayerRow row)
    {
        if (Row == row) return;
        Row = row;
        Changed?.Invoke();
    }

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed?.Invoke();
    }
}

/// <summary>What one sees of a <see cref="LayerItem"/>. The list makes only those that have room and gives them another layer when it moves.</summary>
internal sealed class LayerTile : Border
{
    private readonly Func<string, string> _say;
    private readonly Border _room = new(), _mark;
    private readonly Button _fold, _effects, _lock, _eye, _mask;
    private readonly SmallPicture _maskPicture = new() { IsMask = true, Width = 34, Height = 28 };
    private readonly MatIcon _sign = new() { Size = 17 };
    private readonly TextBlock _info = Ui.Text("", "MatText.Muted", wraps: false).Use(TextBlock.FontSizeProperty, "Mat.FontSizeXs");
    private LayerItem? _item;

    /// <param name="say">The words of the editor.</param>
    /// <param name="act">What a button of a layer does.</param>
    public LayerTile(Func<string, string> say, Action<LayerItem, string> act)
    {
        _say = say;
        (Height, CornerRadius) = (LayerList.RowHeight, new CornerRadius(8));
        _fold = Small("chevron-down", 18, 14, "fold");
        _effects = Small("sparkles", 22, 13, "effects");
        _lock = Small("lock", 22, 13, "unlock");
        _eye = Small("eye", 30, 16, "eye");
        _mask = Small("", 34, 13, "mask");
        (_mask.Content, _mask.Height, _mask.Margin) = (_maskPicture, 28, new Thickness(4, 0));
        _sign.Use(MatIcon.ForegroundProperty, "Mat.TextMuted");
        _mark = new Border { Width = 46, Height = 36, CornerRadius = new CornerRadius(6), Child = _sign }.Use(BackgroundProperty, "Mat.Surface3");
        (Picture.Width, Picture.Height) = (46, 36);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0), Children = { NameText, _info } };
        Control[] parts = [_room, _fold, new Panel { Margin = new Thickness(4, 0, 0, 0), Children = { Picture, _mark } }, words, _mask, _effects, _lock, _eye];
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto,Auto,Auto"), Background = Brushes.Transparent };
        for (var i = 0; i < parts.Length; i++) Grid.SetColumn(parts[i], i);
        grid.Children.AddRange(parts);
        Child = grid;

        Button Small(string icon, double width, double size, string what)
        {
            var button = Ui.IconButton(icon, "");
            (button.Focusable, button.MinHeight, button.MinWidth, button.Width, button.Height, button.Padding, button.CornerRadius) = (false, 0, 0, width, 30, default, new CornerRadius(6));
            ((MatIcon)button.Content!).Size = size;
            button.Click += (_, _) =>
            {
                if (_item is { } item) act(item, what);
            };
            return button;
        }
    }

    public LayerItem? Item => _item;
    public SmallPicture Picture { get; } = new();
    public TextBlock NameText { get; } = Ui.Text("", wraps: false);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(DataContext as LayerItem);
    }

    // Avalonia throws tiles away without saying so: one that is not in the window hears nothing.
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as LayerItem);
    }

    private void Follow(LayerItem? item)
    {
        if (_item == item) return;
        if (_item is not null) _item.Changed -= Show;
        _item = item;
        if (item is null) return;
        item.Changed += Show;
        Show();
    }

    private void Show()
    {
        if (_item is not { Row: var row } item) return;
        _room.Width = row.Depth * LayerList.Indent + (item.HasGroups && row.Folded is null ? _fold.Width : 0);
        _fold.IsVisible = row.Folded is not null;
        ((MatIcon)_fold.Content!).Icon = row.Folded == true ? "chevron-right" : "chevron-down";
        Say(_fold, row.Folded == true ? "unfold" : "fold");
        (_mark.IsVisible, Picture.IsVisible) = (row.Icon is not null, row.Icon is null);
        _sign.Icon = row.Icon ?? "";
        (Picture.Source, Picture.IsChosen) = (item.Picture, item.IsActive && !item.IsOnMask);
        this.Use(BackgroundProperty, item.IsActive ? "Mat.AccentSoft" : IsPointerOver ? "Mat.Surface2" : "Mat.Surface");
        (NameText.Text, NameText.FontWeight, _info.Text, _info.IsVisible) = (row.Name, item.IsActive ? FontWeight.SemiBold : FontWeight.Normal, row.Info, row.Info.Length > 0);
        (_mask.IsVisible, _maskPicture.Source, _maskPicture.IsChosen, _maskPicture.Opacity) = (row.Mask is not null, item.Mask, item.IsOnMask, row.Mask?.On == false ? 0.4 : 1);
        Say(_mask, "mask");
        _effects.IsVisible = row.Effects;
        Say(_effects, "effects");
        _lock.IsVisible = row.Locked;
        Say(_lock, "unlock");
        ((MatIcon)_eye.Content!).Icon = row.Visible ? "eye" : "eye-off";
        Say(_eye, row.Visible ? "hide" : "show");
        Picture.Opacity = _mark.Opacity = ((Control)NameText.Parent!).Opacity = row.Shown ? 1 : 0.45;
        Opacity = item.IsDragged ? 0.5 : 1;
        this.Named(row.Name);
        AutomationProperties.SetItemStatus(this, item.IsActive ? T("gewählt", "chosen") : "");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty) Show();
    }

    private void Say(Button button, string what)
    {
        var words = _say(what);
        if (AutomationProperties.GetName(button) == words) return;
        button.Named(words);
        ToolTip.SetTip(button, words);
    }
}
