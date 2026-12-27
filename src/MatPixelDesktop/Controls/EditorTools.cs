using Avalonia.Controls;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Controls;

/// <summary>What stands around the picture in the window: the tools at the left, the row with their options, colour and layers at the right. What they show comes from the editor (docs/HOST.md of MatPixel), what somebody does
/// goes back as an order with a number (<see cref="ToolOrders"/>).</summary>
internal sealed class EditorTools : IOptionOrders
{
    private readonly ToolOrders _orders;
    private ToolState? _state;
    private (bool IsNew, LayerState? State) _layers;
    private HistoryState? _history;
    private (bool IsNew, EditorForm? Form) _card;
    private FormState? _values;
    private FormCounts? _counts;
    private bool _isEditing, _hasPicture, _isAsked, _isNarrow, _isSideOpen;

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
        }, id =>
        {
            _orders.ShowColour(id);
            // Whoever wants another colour wants the wheel.
            if (!_isNarrow || _isSideOpen) return;
            _isSideOpen = true;
            Arrange();
        });
        Options = new OptionBar(this, run);
        Side = new SideColumn(orders, run);
        Options.KeysChanged += () => KeysChanged?.Invoke();
        Side.KeysChanged += () => KeysChanged?.Invoke();
        Arrange();
    }

    public ToolColumn Column { get; }
    public OptionBar Options { get; }
    public SideColumn Side { get; }

    /// <summary>Somebody writes in a field.</summary>
    public bool IsTyping => Options.IsTyping || Side.IsTyping;

    /// <summary>The keys belong to a field, a list or a menu of these parts and not to the page.</summary>
    public bool HasKeys => Options.HasKeys || Side.HasKeys;

    /// <summary>Somebody has begun to type or is done, or a list or menu has closed.</summary>
    public event Action? KeysChanged;

    /// <summary>The window shows the editor and not one of its own pages.</summary>
    public bool IsEditing
    {
        set
        {
            _isEditing = value;
            Arrange();
        }
    }

    /// <summary>There is no room for colour and layers all the time: a button brings them.</summary>
    public bool IsNarrow
    {
        set
        {
            if (_isNarrow == value) return;
            _isNarrow = value;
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
        Side.Show(state.Colours);
        ShowSide();
        Arrange();
    }

    /// <summary>A click in one of the parts: the keys do not stay with the curve.</summary>
    public void LeaveCurve(object? clicked) => Side.Values.Form?.LeaveCurve(clicked);

    /// <summary>The keys belong to a point of the curve; the commands of the editor go on.</summary>
    public bool IsOnCurve => Side.Values.Form?.IsOnCurve == true;

    /// <summary>What is open beside the picture.</summary>
    public void Show(EditorForm? card)
    {
        _card = (true, card);
        ShowSide();
    }

    public void Show(FormState? values)
    {
        _values = values;
        ShowSide();
    }

    public void Show(FormCounts? counts)
    {
        _counts = counts;
        ShowSide();
    }

    /// <summary>The page says these before the state that answers an order: until then they may be older than what somebody has just done.</summary>
    public void Show(LayerState? layers)
    {
        _layers = (true, layers);
        ShowSide();
    }

    public void Show(HistoryState history)
    {
        _history = history;
        ShowSide();
    }

    private void ShowSide()
    {
        if (_orders.IsWaiting) return;
        if (_layers.IsNew) Side.Show(_layers.State);
        if (_history is not null) Side.Show(_history);
        if (_card.IsNew)
        {
            Side.Show(_card.Form);
            Arrange();
        }
        if (_values is not null) Side.Show(_values);
        if (_counts is not null) Side.Show(_counts);
        (_layers, _history, _card, _values, _counts) = (default, null, default, null, null);
    }

    public void Show(HeadMenus menus) => Options.Show(menus);

    public void Show(HeadState state)
    {
        (_hasPicture, _isAsked) = (state.Active is not null, state.Typing == "dialog");
        Options.Show(state);
        Side.Show(state);
        Arrange();
    }

    /// <summary>A page that comes has said nothing yet: what is there stays and waits.</summary>
    public void Forget()
    {
        _orders.Forget();
        Side.Forget();
        Side.Show((EditorForm?)null);
        (_state, _layers, _history, _card, _values, _counts) = (null, default, null, default, null, null);
        Arrange();
    }

    /// <summary>The bars stand there while the page is still coming, too: the picture would jump.</summary>
    private void Arrange()
    {
        Column.IsVisible = Options.IsVisible = _isEditing && _state?.Bare != true;
        // The values of a filter wait for an answer: they are there whatever is hidden.
        Side.IsVisible = (Options.IsVisible && (!_isNarrow || _isSideOpen)) || (_isEditing && Side.Values.Card is not null);
        Options.ShowSide(_isNarrow, _isSideOpen);
        Column.IsEnabled = Options.IsEnabled = Side.IsEnabled = _state is not null && _hasPicture && !_isAsked;
    }

    void IOptionOrders.Set(string tool, string key, object value, bool isMoving) => _orders.Set(tool, key, value, isMoving);
    void IOptionOrders.Press(string tool, string key) => _orders.Press(tool, key);
    void IOptionOrders.ToggleSide()
    {
        _isSideOpen = !_isSideOpen;
        Arrange();
    }
}
