using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Core.Editor;

/// <summary>What somebody does with the tools, the colours, the layers and the history, on its way to the page (docs/HOST.md of MatPixel). Every order has a number and the page answers it with a state that carries it. While something moves only one value is on its way.
/// Used on the thread of the window only.</summary>
/// <param name="tell">Sends an event; false when no page listens.</param>
public sealed class ToolOrders(Func<string, object, bool> tell, TimeProvider? clock = null)
{
    /// <summary>A page that has not answered for so long is not going to.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private int _last, _answered;
    private long _began;
    private (string Name, Func<int, object> Make)? _next;

    /// <summary>The page has not answered the last order yet: what it says of layers and history may be older than that.</summary>
    public bool IsWaiting => _last > _answered && _clock.GetElapsedTime(_began) < Patience;

    public void Choose(string tool) => Send("tool", n => new { id = tool, n });

    /// <summary>A button among the options.</summary>
    public void Press(string tool, string key) => Send("set", n => new { tool, key, n });

    /// <param name="isMoving">There is more to come: what the page has no time for is left out. The end of it always arrives.</param>
    public void Set(string tool, string key, object value, bool isMoving = false) => Follow("set", n => new { tool, key, value, live = isMoving, n }, isMoving);

    /// <summary>One of the two colours, "fore" or "back".</summary>
    public void Paint(string id, string colour, bool isMoving = false) => Follow("paint", n => new { id, colour, n }, isMoving);

    /// <summary>The opacity of a layer, or how it is mixed.</summary>
    public void Mix(string id, string key, object value, bool isMoving = false) => Follow("mix", n => new { id, key, value, live = isMoving, n }, isMoving);

    /// <param name="act">activate, mask, open, name, eye, unlock, effects or fold.</param>
    public void Layer(string id, string act) => Send("layer", n => new { id, act, n });

    /// <param name="where">above, below or into.</param>
    public void Move(string id, string to, string where) => Send("move", n => new { id, to, where, n });

    /// <summary>To a step of the history.</summary>
    public void Step(int index) => Send("step", n => new { index, n });

    /// <summary>Asks for the small pictures that are about to be seen; no order, and it takes the place of the one before.</summary>
    /// <returns>False when no page listens.</returns>
    public bool Ask(IReadOnlyCollection<string> names) => tell("small", new { names });

    public void ShowColour(string id) => Send("colour", n => new { id, n });

    /// <summary>A value of a form.</summary>
    public void Fill(string form, string key, object value, bool isMoving = false) => Follow("value", n => new { form, key, value, live = isMoving, n }, isMoving);

    /// <summary>A button of a form; "close" and "drop" (the hand let go without a value) every form beside the picture knows.</summary>
    public void PressIn(string form, string button) => Send("press", n => new { form, button, n });

    /// <summary>The page has said how things are.</summary>
    /// <returns>False when that is older than what somebody has done since.</returns>
    public bool Take(ToolState state)
    {
        _answered = Math.Max(_answered, state.N);
        if (IsWaiting) return false;
        if (_next is not { } next) return true;
        Send(next.Name, next.Make);
        return false;
    }

    /// <summary>A page that comes counts from the beginning.</summary>
    public void Forget() => (_last, _answered, _next) = (0, 0, null);

    private void Follow(string name, Func<int, object> make, bool isMoving)
    {
        if (isMoving && IsWaiting) _next = (name, make);
        else Send(name, make);
    }

    private void Send(string name, Func<int, object> make)
    {
        _next = null;
        if (!tell(name, make(_last + 1))) return;
        _last++;
        _began = _clock.GetTimestamp();
    }
}
