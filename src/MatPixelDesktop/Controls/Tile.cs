using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using MatDesktop;

namespace MatPixelDesktop.Controls;

/// <summary>A picture with a name below it: a file, or something to begin with. A click opens it; a file has a menu as well.</summary>
internal sealed class Tile : Button
{
    private static readonly Lazy<ControlTheme> Look = new(MakeLook);
    private readonly Panel _stage;

    /// <param name="menu">The entries of its menu; made when it opens.</param>
    public Tile(string name, string detail, Control picture, Action open, Func<IEnumerable<Control>>? menu = null)
    {
        Theme = Look.Value;
        (TileName, MakeMenu) = (name, menu);
        this.Named(detail.Length > 0 ? $"{name}, {detail}" : name);
        Click += (_, _) => open();
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        picture.VerticalAlignment = VerticalAlignment.Center;
        _stage = new Panel { Height = 150, Children = { new Border { Child = picture, Padding = new Thickness(12) } } };
        var title = Ui.Text(name, wraps: false);
        title.FontWeight = FontWeight.Medium;
        var words = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { title, Ui.Text(detail, "MatText.Faint", wraps: false) } };
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 9, 6, 9), Children = { words } };
        if (menu is not null)
        {
            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            flyout.Opening += (_, _) =>
            {
                flyout.Items.Clear();
                foreach (var entry in menu()) flyout.Items.Add(entry);
            };
            var more = Ui.IconButton("more-horizontal", T("Aktionen", "Actions"));
            more.Flyout = flyout;
            Grid.SetColumn(more, 1);
            foot.Children.Add(more);
            ContextRequested += (_, e) =>
            {
                flyout.ShowAt(more);
                e.Handled = true;
            };
        }
        var top = new Border { Child = _stage, CornerRadius = new CornerRadius(9, 9, 0, 0), ClipToBounds = true }.Use(Border.BackgroundProperty, "Mat.Surface2");
        Content = new StackPanel { Children = { top, foot } };
    }

    /// <summary>For tests.</summary>
    public string TileName { get; }
    /// <summary>For tests.</summary>
    public Func<IEnumerable<Control>>? MakeMenu { get; }

    public double PictureHeight { set => _stage.Height = value; }

    protected override Type StyleKeyOverride => typeof(Button);

    private static ControlTheme MakeLook()
    {
        static Setter Colour(AvaloniaProperty property, string key) => new(property, new DynamicResourceExtension(key));
        return new ControlTheme(typeof(Button))
        {
            Setters =
            {
                new Setter(TemplateProperty, new FuncControlTemplate<Button>((button, scope) => new Border
                {
                    CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                    [!Border.BackgroundProperty] = button[!BackgroundProperty], [!Border.BorderBrushProperty] = button[!BorderBrushProperty], [!Border.BoxShadowProperty] = button[!Border.BoxShadowProperty],
                    Child = new ContentPresenter { Name = "PART_ContentPresenter", [!ContentPresenter.ContentProperty] = button[!ContentProperty] }.RegisterInNameScope(scope)
                })),
                Colour(BackgroundProperty, "Mat.Surface"), Colour(BorderBrushProperty, "Mat.Border"), Colour(ForegroundProperty, "Mat.Text"),
                new Setter(CursorProperty, new Cursor(StandardCursorType.Hand)), new Setter(FocusAdornerProperty, null),
                new Setter(HorizontalAlignmentProperty, HorizontalAlignment.Stretch), new Setter(VerticalAlignmentProperty, VerticalAlignment.Stretch)
            },
            Children =
            {
                new Style(tile => tile.Nesting().Class(":pointerover")) { Setters = { Colour(BorderBrushProperty, "Mat.BorderStrong") } },
                new Style(tile => tile.Nesting().Class(":focus-visible")) { Setters = { Colour(BorderBrushProperty, "Mat.Accent"), new Setter(Border.BoxShadowProperty, BoxShadows.Parse("0 0 0 2 #66ff5470")) } }
            }
        };
    }
}
