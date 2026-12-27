using Avalonia.Controls;

using MatDesktop;

namespace MatPixelDesktop.Controls;

/// <summary>A line of text of a form. It counts while somebody types.</summary>
internal sealed class TextField : TextBox
{
    private bool _isShowing;

    public TextField(string label, int most, string? placeholder)
    {
        (MaxLength, Watermark) = (most, placeholder);
        this.Named(label);
        TextChanging += (_, _) =>
        {
            if (!_isShowing) Changed?.Invoke(Text ?? "");
        };
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    public event Action<string>? Changed;

    /// <summary>The text of the editor. While somebody types the field is theirs.</summary>
    public void Show(string text)
    {
        if (IsFocused || Text == text) return;
        _isShowing = true;
        Text = text;
        _isShowing = false;
    }

    protected override void OnGotFocus(Avalonia.Input.GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod != Avalonia.Input.NavigationMethod.Pointer) SelectAll();
    }

}
