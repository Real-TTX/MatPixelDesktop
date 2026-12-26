using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>An open picture in the head: small, the one in front with its name. A dot means that something is not saved; under the pointer it becomes the button that closes the picture.</summary>
internal sealed class HeadTile : Button
{
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock _name = Ui.Text("", wraps: false);
    private readonly Ellipse _dot = Dot(), _corner = Dot();
    private readonly Button _close;
    private readonly Panel _end;
    private bool _isActive, _isUnsaved, _isTight;

    public HeadTile(Action show, Action rename, Action close)
    {
        Theme = Ui.Theme("MatButton.Ghost");
        (Focusable, Padding, MinHeight, Height, CornerRadius) = (false, new Thickness(4, 0), 0, 34, new CornerRadius(8));
        _image.Width = 42;
        _image.Height = 26;
        var picture = new Border { Width = 42, Height = 26, CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = _image }.Use(Border.BackgroundProperty, "Mat.Surface3");
        (_corner.HorizontalAlignment, _corner.VerticalAlignment, _corner.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, -2, -2, 0));
        (_name.MaxWidth, _name.VerticalAlignment, _name.FontWeight, _name.Margin) = (150, VerticalAlignment.Center, FontWeight.Medium, new Thickness(8, 0, 2, 0));
        _name.Use(TextBlock.ForegroundProperty, "Mat.Text");
        _close = Ui.IconButton("x", "", close);
        (_close.Focusable, _close.MinHeight, _close.Width, _close.Height, _close.CornerRadius) = (false, 0, 22, 22, new CornerRadius(5));
        ((MatIcon)_close.Content!).Size = 13;
        _end = new Panel { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center, Children = { _dot, _close } };
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Panel { Children = { picture, _corner } }, _name, _end } };
        Click += (_, _) => show();
        DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            if (_isActive) rename();
        };
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Middle) return;
            e.Handled = true;
            close();
        }, handledEventsToo: true);
        PointerEntered += (_, _) => Arrange();
        PointerExited += (_, _) => Arrange();
    }

    protected override Type StyleKeyOverride => typeof(Button);

    public Bitmap? Small { set => _image.Source = value; }

    /// <param name="isTight">Without the name: there is no room for it.</param>
    public void Show(HeadPicture picture, bool isActive, bool isTight)
    {
        (_isActive, _isUnsaved, _isTight) = (isActive, picture.Unsaved, isTight);
        _name.Text = picture.Name;
        this.Named(picture.Unsaved ? F("{0}, nicht gespeichert", "{0}, not saved", picture.Name) : picture.Name);
        ToolTip.SetTip(this, picture.Name);
        var close = F("{0} schließen", "Close {0}", picture.Name);
        _close.Named(close);
        ToolTip.SetTip(_close, close);
        AutomationProperties.SetItemStatus(this, isActive ? T("im Vordergrund", "in front") : "");
        if (isActive) this.Use(BackgroundProperty, "Mat.Surface2");
        else Background = Brushes.Transparent;
        Arrange();
    }

    private void Arrange()
    {
        _name.IsVisible = _isActive && !_isTight;
        _end.IsVisible = _isActive;
        _corner.IsVisible = _isUnsaved && !_isActive;
        // Always there, or the tile would become wider under the pointer; the button can be reached without a pointer, too.
        _dot.Opacity = _isUnsaved && !IsPointerOver ? 1 : 0;
        _close.Opacity = _isUnsaved && !IsPointerOver ? 0 : 1;
    }

    private static Ellipse Dot() => new Ellipse { Width = 7, Height = 7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false }.Use(Shape.FillProperty, "Mat.Accent");
}
