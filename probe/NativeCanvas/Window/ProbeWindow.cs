using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MatDesktop;
using MatPixelDesktop;
using NativeCanvas.Core;
using Brush = NativeCanvas.Core.Brush;

namespace NativeCanvas.Window;

internal enum Side { Direct, Control, Web }

/// <summary>To try it with the hand: the same brush in a window of its own, in a control of Avalonia, and in the editor of today.</summary>
internal sealed class ProbeWindow : Avalonia.Controls.Window
{
    private static readonly string[] Colours = ["#1b1b1f", "#ff5470", "#ff9f1c", "#2ec4b6", "#3a86ff", "#8338ec", "#ffffff"];
    private readonly TextBlock _facts = Ui.Text("", wraps: true);
    private readonly Panel _stage = new();
    private readonly string _folder;
    private readonly Dictionary<Side, (Control View, Easel Easel)> _native = [];
    private WebPane? _web;
    private double _slowest;
    private DateTime _since = DateTime.UtcNow;

    public ProbeWindow(string folder)
    {
        _folder = folder;
        Title = "MatPixel Messversuch";
        Icon = Ui.AppIcon;
        (Width, Height, MinWidth, MinHeight) = (1200, 780, 640, 480);
        var first = ProbeApp.First ?? (OperatingSystem.IsWindows() ? Side.Direct : Side.Control);
        RadioButton Way(Side side, string name)
        {
            var button = new RadioButton { Content = name, GroupName = "side", IsChecked = side == first, IsVisible = side != Side.Direct || OperatingSystem.IsWindows() };
            button.IsCheckedChanged += async (_, _) => { if (button.IsChecked == true) await ShowAsync(side); };
            return _ways[side] = button;
        }
        var ways = new StackPanel { Children = { Way(Side.Direct, T("Nativ, eigenes Fenster", "Native, window of its own")), Way(Side.Control, T("Nativ, in Avalonia", "Native, in Avalonia")), Way(Side.Web, T("Web (heute)", "Web (today)")) } };
        Shown = ShowAsync(first);
        var side = new StackPanel
        {
            Spacing = 14, Margin = new Thickness(18),
            Children =
            {
                Ui.Text(T("Zeichenfläche", "Canvas"), "MatText.Heading"), ways, Ui.Text(T("Pinsel", "Brush"), "MatText.Heading"),
                Row(T("Größe", "Size"), 1, 600, _brush.Size, v => Use(_brush with { Size = v })),
                Row(T("Härte", "Hardness"), 0, 100, _brush.Hardness * 100, v => Use(_brush with { Hardness = v / 100 })),
                Row(T("Deckkraft", "Opacity"), 1, 100, _brush.Opacity * 100, v => Use(_brush with { Opacity = v / 100 })),
                Swatches(), new WrapPanel
                {
                    Children = { Ui.Button("undo", T("Rückgängig", "Undo"), () => Easel.Undo()), Ui.Button("image", T("Einpassen", "Fit"), () => Easel.Fit()), Ui.Button("folder-open", T("Bild öffnen", "Open a picture"), async () => await OpenAsync()) }
                }, _facts
            }
        };
        Content = new DockPanel
        {
            Children = { new Border { Width = 260, [DockPanel.DockProperty] = Dock.Left, Child = new ScrollViewer { Content = side } }, _stage }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && _side != Side.Web) Easel.Undo();
        };
    }

    private readonly Dictionary<Side, RadioButton> _ways = [];
    private Brush _brush = new(40, 0.8) { Colour = (1, 0.33f, 0.44f) };
    private Side _side;

    /// <summary>The native canvas in front, or the last one that was.</summary>
    public Easel Easel => _native[_side].Easel;
    public Control View => _side == Side.Web ? _web! : _native[_side].View;
    public WebPane? Web => _web;
    public Task Shown { get; }

    public void Use(Brush brush)
    {
        _brush = brush;
        foreach (var (_, easel) in _native.Values) easel.Brush = brush;
    }

    public async Task ShowAsync(Side side)
    {
        if (side == Side.Web && _web is null)
        {
            _web = new WebPane(_folder);
            _stage.Children.Add(_web);
            await _web.StartAsync();
        }
        if (side != Side.Web && !_native.ContainsKey(side))
        {
            var easel = new Easel { Brush = _brush };
            easel.Drawn += Tell;
            Control view = side == Side.Direct && OperatingSystem.IsWindows() ? new DirectView(easel) : new CanvasView(easel);
            _native[side] = (view, easel);
            _stage.Children.Add(view);
        }
        (_side, _ways[side].IsChecked) = (side, true);
        foreach (var (key, (view, _)) in _native) view.IsVisible = key == side;
        if (_web is not null) _web.IsVisible = side == Side.Web;
    }

    private Control Row(string name, double least, double most, double value, Action<double> changed)
    {
        var number = Ui.Text($"{value:0}", wraps: false);
        var slider = new Slider { Minimum = least, Maximum = most, Value = value, MinWidth = 0 };
        slider.ValueChanged += (_, e) =>
        {
            number.Text = $"{e.NewValue:0}";
            changed(e.NewValue);
        };
        number.HorizontalAlignment = HorizontalAlignment.Right;
        return new StackPanel { Children = { new Panel { Children = { Ui.Text(name, wraps: false), number } }, slider } };
    }

    private Control Swatches()
    {
        var row = new WrapPanel();
        foreach (var colour in Colours.Select(Color.Parse))
        {
            var button = new Button { Width = 28, Height = 28, Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(colour), CornerRadius = new CornerRadius(14) };
            button.Click += (_, _) => Use(_brush with { Colour = (colour.R / 255f, colour.G / 255f, colour.B / 255f), IsErasing = false });
            row.Children.Add(button);
        }
        row.Children.Add(Ui.Button("clear-format", T("Radierer", "Eraser"), () => Use(_brush with { IsErasing = true })));
        return row;
    }

    private async Task OpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        if (files.Count == 0) return;
        await using var stream = await files[0].OpenReadAsync();
        if (Pictures.Load(stream) is { } document) Easel.Show(document);
    }

    private void Tell()
    {
        if (_side == Side.Web) return;
        _slowest = Math.Max(_slowest, Easel.FrameMs);
        if (DateTime.UtcNow - _since < TimeSpan.FromMilliseconds(250)) return;
        var pointer = Easel.Pointer switch { PointerType.Pen => T("Stift", "Pen"), PointerType.Touch => T("Finger", "Finger"), _ => T("Maus", "Mouse") };
        _facts.Text = Easel.Problem ?? $"{Easel.Document.Width} × {Easel.Document.Height}, {Easel.Document.Layers.Length} {T("Ebenen", "layers")}, {Easel.Zoom * 100:0} %\n" +
            $"{T("Bild gerechnet in", "Frame made in")} {_slowest:0.0} ms\n{pointer}, {T("Druck", "pressure")} {Easel.Pressure * 100:0} %, {T("Neigung", "tilt")} {Easel.Tilt.X:0}°/{Easel.Tilt.Y:0}°\n" +
            $"{Easel.PointsPerEvent} {T("Punkte je Ereignis", "points per event")}\n{Easel.Card}";
        (_slowest, _since) = (0, DateTime.UtcNow);
    }
}
