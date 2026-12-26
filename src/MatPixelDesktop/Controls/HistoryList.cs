using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatDesktop;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The steps, the oldest first. What has been undone is pale.</summary>
/// <param name="go">To a step.</param>
internal sealed class HistoryList : ScrollViewer
{
    private readonly Action<int> _go;
    private readonly StackPanel _list = new();
    private IReadOnlyList<HistoryStep> _steps = [];
    private int _index = -1;

    public HistoryList(Action<int> go)
    {
        _go = go;
        (Content, HorizontalScrollBarVisibility) = (_list, ScrollBarVisibility.Disabled);
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public void Show(HistoryState state)
    {
        // A step more or less: the others stay as they are.
        var same = 0;
        while (same < state.Steps.Count && same < _steps.Count && state.Steps[same] == _steps[same]) same++;
        if (same < _list.Children.Count) _list.Children.RemoveRange(same, _list.Children.Count - same);
        for (var i = same; i < state.Steps.Count; i++) _list.Children.Add(Make(state.Steps[i], i));
        var isNew = _index != state.Index || same < state.Steps.Count;
        (_steps, _index) = (state.Steps, state.Index);
        if (!isNew) return;
        for (var i = 0; i < _list.Children.Count; i++) Paint((Button)_list.Children[i], i);
        Reveal();
    }

    // The list may have been behind the other tab.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Reveal();
    }

    private void Reveal() => Dispatcher.UIThread.Post(() =>
    {
        if (_index >= 0 && _index < _list.Children.Count) _list.Children[_index].BringIntoView();
    }, DispatcherPriority.Background);

    private Button Make(HistoryStep step, int index)
    {
        var button = new Button
        {
            Content = new MatIconLabel(step.Icon, step.Text), Height = 32, MinHeight = 0, Padding = new Thickness(8, 0), CornerRadius = new CornerRadius(8), Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left
        }.Themed("MatButton.Ghost").Named(step.Text);
        button.Click += (_, _) => _go(index);
        return button;
    }

    private void Paint(Button button, int index)
    {
        button.Opacity = index > _index ? 0.45 : 1;
        button.FontWeight = index == _index ? FontWeight.SemiBold : FontWeight.Normal;
        if (index == _index) button.Use(BackgroundProperty, "Mat.AccentSoft");
        else button.ClearValue(BackgroundProperty);
        button.Use(ForegroundProperty, "Mat.Text");
        AutomationProperties.SetItemStatus(button, index == _index ? T("gewählt", "chosen") : "");
    }
}
