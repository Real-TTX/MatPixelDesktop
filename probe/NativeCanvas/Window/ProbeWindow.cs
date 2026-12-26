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

namespace NativeCanvas.Window;

/// <summary>To try it with the hand: the same brush native and, on the other side of the switch, in the editor of today.</summary>
internal sealed class ProbeWindow : Avalonia.Controls.Window
{
    private static readonly string[] Colours = ["#1b1b1f", "#ff5470", "#ff9f1c", "#2ec4b6", "#3a86ff", "#8338ec", "#ffffff"];
    private readonly TextBlock _facts = Ui.Text("", wraps: true);
    private readonly Panel _stage = new();
    private readonly string _folder;
    private WebPane? _web;
    private double _slowest;
    private DateTime _since = DateTime.UtcNow;

    public ProbeWindow(string folder)
    {
        _folder = folder;
        Title = "MatPixel Messversuch";
        Icon = Ui.AppIcon;
        (Width, Height, MinWidth, MinHeight) = (1200, 780, 640, 480);
        _stage.Children.Add(Canvas);
        Canvas.Drawn += Tell;
        var native = new RadioButton { Content = T("Nativ", "Native"), GroupName = "side", IsChecked = true };
        var web = new RadioButton { Content = T("Web (heute)", "Web (today)"), GroupName = "side" };
        web.IsCheckedChanged += async (_, _) => await ShowWebAsync(web.IsChecked == true);
        var side = new StackPanel
        {
            Spacing = 14, Margin = new Thickness(18),
            Children =
            {
                Ui.Text(T("Zeichenfläche", "Canvas"), "MatText.Heading"), native, web, Ui.Text(T("Pinsel", "Brush"), "MatText.Heading"),
                Row(T("Größe", "Size"), 1, 600, Canvas.Brush.Size, v => Canvas.Brush = Canvas.Brush with { Size = v }),
                Row(T("Härte", "Hardness"), 0, 100, Canvas.Brush.Hardness * 100, v => Canvas.Brush = Canvas.Brush with { Hardness = v / 100 }),
                Row(T("Deckkraft", "Opacity"), 1, 100, Canvas.Brush.Opacity * 100, v => Canvas.Brush = Canvas.Brush with { Opacity = v / 100 }),
                Swatches(), new WrapPanel
                {
                    Children = { Ui.Button("undo", T("Rückgängig", "Undo"), Canvas.Undo), Ui.Button("maximize", T("Einpassen", "Fit"), Canvas.Fit), Ui.Button("folder-open", T("Bild öffnen", "Open a picture"), async () => await OpenAsync()) }
                }, _facts
            }
        };
        Content = new DockPanel
        {
            Children = { new Border { Width = 260, [DockPanel.DockProperty] = Dock.Left, Child = new ScrollViewer { Content = side } }, _stage }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0) Canvas.Undo();
        };
    }

    public CanvasView Canvas { get; } = new();
    public WebPane? Web => _web;

    public async Task ShowWebAsync(bool isWeb)
    {
        if (isWeb && _web is null)
        {
            _web = new WebPane(_folder);
            _stage.Children.Add(_web);
            await _web.StartAsync();
        }
        if (_web is not null) _web.IsVisible = isWeb;
        Canvas.IsVisible = !isWeb;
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
            button.Click += (_, _) => Canvas.Brush = Canvas.Brush with { Colour = (colour.R / 255f, colour.G / 255f, colour.B / 255f), IsErasing = false };
            row.Children.Add(button);
        }
        row.Children.Add(Ui.Button("eraser", T("Radierer", "Eraser"), () => Canvas.Brush = Canvas.Brush with { IsErasing = true }));
        return row;
    }

    private async Task OpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        if (files.Count == 0) return;
        await using var stream = await files[0].OpenReadAsync();
        if (Pictures.Load(stream) is { } document) Canvas.Show(document);
    }

    private void Tell()
    {
        _slowest = Math.Max(_slowest, Canvas.FrameMs);
        if (DateTime.UtcNow - _since < TimeSpan.FromMilliseconds(250)) return;
        var pointer = Canvas.Pointer switch { PointerType.Pen => T("Stift", "Pen"), PointerType.Touch => T("Finger", "Finger"), _ => T("Maus", "Mouse") };
        _facts.Text = Canvas.Problem ?? $"{Canvas.Document.Width} × {Canvas.Document.Height}, {Canvas.Document.Layers.Length} {T("Ebenen", "layers")}, {Canvas.Zoom * 100:0} %\n" +
            $"{T("Bild gerechnet in", "Frame made in")} {_slowest:0.0} ms\n{pointer}, {T("Druck", "pressure")} {Canvas.Pressure * 100:0} %, {T("Neigung", "tilt")} {Canvas.Tilt.X:0}°/{Canvas.Tilt.Y:0}°\n" +
            $"{Canvas.PointsPerEvent} {T("Punkte je Ereignis", "points per event")}\n{Canvas.Card}";
        (_slowest, _since) = (0, DateTime.UtcNow);
    }
}
