using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using MatDesktop;
using MatPixelDesktop.Core.Imaging;

namespace MatPixelDesktop.Controls;

/// <summary>A colour in digits. Six of them count at once; Enter or a click elsewhere also takes three.</summary>
internal sealed class HexField : TextBox
{
    private string _colour = "";
    private bool _isShowing;

    public HexField()
    {
        (MinHeight, Height, Padding, VerticalContentAlignment, MaxLength) = (0, 28, new Thickness(8, 0), VerticalAlignment.Center, 7);
        this.Use(FontSizeProperty, "Mat.FontSizeSm");
        TextChanging += (_, _) => Read(isDone: false);
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    public event Action<string>? Changed;

    /// <summary>Somebody begins to type or is done with it.</summary>
    public event Action? Typing;

    /// <summary>The colour of the editor. While somebody types the field is theirs.</summary>
    public void Show(string colour)
    {
        _colour = colour;
        if (!IsFocused) Write();
    }

    private void Write()
    {
        _isShowing = true;
        Text = _colour.ToUpperInvariant();
        _isShowing = false;
    }

    private void Read(bool isDone)
    {
        if (_isShowing || (!isDone && (!IsFocused || Text?.TrimStart('#').Length != 6)) || Hsv.Hex(Text) is not { } colour || colour == _colour) return;
        _colour = colour;
        Changed?.Invoke(colour);
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod == NavigationMethod.Unspecified && ChoiceBox.IsListOpen) TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
        else Typing?.Invoke();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        Read(isDone: true);
        Write();
        Typing?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape))
        {
            base.OnKeyDown(e);
            return;
        }
        e.Handled = true;
        TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
    }
}
