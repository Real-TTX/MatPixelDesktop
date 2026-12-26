using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Core.Editor;

/// <summary>What somebody does with the tools, on its way to the page (docs/HOST.md of MatPixel). Every order has a number and the page answers it with a state that carries it. While something moves only one value is on its way.
/// Used on the thread of the window only.</summary>
/// <param name="tell">Sends an event; false when no page listens.</param>
public sealed class ToolOrders(Func<string, object, bool> tell, TimeProvider? clock = null)
{
    /// <summary>A page that has not answered for so long is not going to.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private int _last, _answered;
    private long _began;
    private Func<int, object>? _next;

    private bool IsWaiting => _last > _answered && _clock.GetElapsedTime(_began) < Patience;

    public void Choose(string tool) => Send("tool", n => new { id = tool, n });

    /// <summary>A button among the options.</summary>
    public void Press(string tool, string key) => Send("set", n => new { tool, key, n });

    /// <param name="isMoving">There is more to come: what the page has no time for is left out. The end of it always arrives.</param>
    public void Set(string tool, string key, object value, bool isMoving = false)
    {
        object Make(int n) => new { tool, key, value, live = isMoving, n };
        if (isMoving && IsWaiting) _next = Make;
        else Send("set", Make);
    }

    public void ShowColour(string id) => Send("colour", n => new { id, n });

    public void ShowPanel(string id) => Send("panel", n => new { id, n });

    /// <summary>The page has said how things are.</summary>
    /// <returns>False when that is older than what somebody has done since.</returns>
    public bool Take(ToolState state)
    {
        _answered = Math.Max(_answered, state.N);
        if (IsWaiting) return false;
        if (_next is not { } next) return true;
        Send("set", next);
        return false;
    }

    /// <summary>A page that comes counts from the beginning.</summary>
    public void Forget() => (_last, _answered, _next) = (0, 0, null);

    private void Send(string name, Func<int, object> make)
    {
        _next = null;
        if (!tell(name, make(_last + 1))) return;
        _last++;
        _began = _clock.GetTimestamp();
    }
}
