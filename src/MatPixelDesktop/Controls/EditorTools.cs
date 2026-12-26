using Avalonia.Controls;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>The tools of the editor in the window: the column at the left and the row with their options. What they show comes from the editor (docs/HOST.md of MatPixel), what somebody does goes back as an order with a number.</summary>
internal sealed class EditorTools : IOptionOrders
{
    private readonly ToolOrders _orders;
    private ToolState? _state;
    private bool _isEditing, _hasPicture, _isAsked;

    /// <param name="orders">On the way to the page.</param>
    /// <param name="run">A command of the editor.</param>
    public EditorTools(ToolOrders orders, Action<string> run)
    {
        _orders = orders;
        Column = new ToolColumn(tool =>
        {
            // At once, not when the page has answered.
            Column!.ShowActive(tool);
            _orders.Choose(tool);
        }, _orders.ShowColour);
        Options = new OptionBar(this, run);
        Arrange();
    }

    public ToolColumn Column { get; }
    public OptionBar Options { get; }

    /// <summary>The window shows the editor and not one of its own pages.</summary>
    public bool IsEditing
    {
        set
        {
            _isEditing = value;
            Arrange();
        }
    }

    public void Show(ToolSet set)
    {
        Column.Show(set.Tools);
        Options.Show(set.Tools);
    }

    public void Show(ToolState state)
    {
        if (!_orders.Take(state)) return;
        _state = state;
        Column.ShowActive(state.Id);
        Column.Show(state.Colours);
        Options.Show(state);
        Arrange();
    }

    public void Show(HeadMenus menus) => Options.Show(menus);

    public void Show(HeadState state)
    {
        (_hasPicture, _isAsked) = (state.Active is not null, state.Typing == "dialog");
        Options.Show(state);
        Arrange();
    }

    /// <summary>A page that comes has said nothing yet: what is there stays and waits.</summary>
    public void Forget()
    {
        _orders.Forget();
        _state = null;
        Arrange();
    }

    /// <summary>The bars stand there while the page is still coming, too: the picture would jump.</summary>
    private void Arrange()
    {
        Column.IsVisible = Options.IsVisible = _isEditing && _state?.Bare != true;
        Column.IsEnabled = Options.IsEnabled = _state is not null && _hasPicture && !_isAsked;
    }

    void IOptionOrders.Set(string tool, string key, object value, bool isMoving) => _orders.Set(tool, key, value, isMoving);
    void IOptionOrders.Press(string tool, string key) => _orders.Press(tool, key);
    void IOptionOrders.ShowPanel(string id) => _orders.ShowPanel(id);
}
