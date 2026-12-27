using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>A number in a bar. It counts while somebody types; Enter, Escape or a click elsewhere ends that, the arrows go up and down by a step (with Shift by ten).</summary>
internal sealed class NumberField : TextBox
{
    private readonly ToolOption _option;
    private readonly bool _isInForm;
    private double _value;
    private bool _isChanged, _isShowing;

    /// <param name="isInForm">As large as the other fields of a dialog, whose buttons take Enter and Escape.</param>
    public NumberField(ToolOption option, bool isInForm = false)
    {
        (_option, _isInForm, MaxLength) = (option, isInForm, 8);
        if (!isInForm)
        {
            (MinHeight, Height, Width, Padding, VerticalContentAlignment, VerticalAlignment) = (0, 28, 54, new Thickness(8, 0), VerticalAlignment.Center, VerticalAlignment.Center);
            this.Use(FontSizeProperty, "Mat.FontSizeSm");
        }
        this.Named(option.Label);
        TextChanging += (_, _) => Read();
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    /// <summary>A new value; true while somebody is still typing.</summary>
    public event Action<double, bool>? Changed;

    /// <summary>Somebody begins to type or is done with it.</summary>
    public event Action? Typing;

    /// <summary>The value of the editor. While somebody types the field is theirs.</summary>
    public void Show(double value)
    {
        _value = value;
        if (IsFocused) return;
        Write(value);
    }

    private void Write(double value)
    {
        _isShowing = true;
        Text = Math.Round(value, 2).ToString("0.##", Ui.Formats);
        _isShowing = false;
    }

    /// <summary>With a comma or a point, whatever the language is.</summary>
    internal static double? Parse(string? text) => double.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    private void Read()
    {
        if (_isShowing || !IsFocused || Parse(Text) is not { } value) return;
        _value = Math.Clamp(value, _option.Min, _option.Max);
        _isChanged = true;
        Changed?.Invoke(_value, true);
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod == NavigationMethod.Unspecified && ChoiceBox.IsListOpen) TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
        else Typing?.Invoke();
        if (_isInForm && e.NavigationMethod != NavigationMethod.Pointer) SelectAll();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        Write(_value);
        if (_isChanged)
        {
            _isChanged = false;
            Changed?.Invoke(_value, false);
        }
        Typing?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter or Key.Escape when !_isInForm:
                TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
                break;
            case Key.Up or Key.Down:
                var by = _option.Step * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1);
                var value = Math.Clamp(Math.Round(_value + (e.Key == Key.Up ? by : -by), 6), _option.Min, _option.Max);
                Write(value);
                CaretIndex = Text?.Length ?? 0;
                if (value == _value) break;
                (_value, _isChanged) = (value, true);
                Changed?.Invoke(value, true);
                break;
            default:
                base.OnKeyDown(e);
                return;
        }
        e.Handled = true;
    }
}
