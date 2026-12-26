using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Controls;

/// <summary>A picture that is read when it comes on the screen and given back when it leaves.</summary>
internal sealed class Picture : Decorator
{
    private static readonly SemaphoreSlim Readers = new(3);
    private readonly Image _image = new();
    private readonly Control _empty;
    private readonly Func<Task<Bitmap?>> _read;
    private CancellationTokenSource? _reading;

    /// <param name="open">Called on another thread; null when there is no picture.</param>
    /// <param name="empty">Shown until there is one, and for good when there is none.</param>
    public Picture(Func<Task<byte[]?>> open, Control empty)
    {
        _read = async () => await open() is { Length: > 0 } bytes ? new Bitmap(new MemoryStream(bytes)) : null;
        _image.IsVisible = false;
        _empty = empty;
        Child = new Panel { Children = { _image, empty } };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _ = ReadAsync(_reading = new CancellationTokenSource());
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _reading?.Cancel();
        var shown = _image.Source as Bitmap;
        Show(null);
        shown?.Dispose();
    }

    private async Task ReadAsync(CancellationTokenSource reading)
    {
        Bitmap? bitmap = null;
        try
        {
            await Readers.WaitAsync(reading.Token);
            try { bitmap = await Task.Run(_read, reading.Token); }
            finally { Readers.Release(); }
        }
        catch (OperationCanceledException) { }
        // A tile without its picture is still a tile.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or HostProblem) { }
        if (reading.IsCancellationRequested) bitmap?.Dispose();
        else Show(bitmap);
    }

    private void Show(Bitmap? bitmap)
    {
        _image.Source = bitmap;
        (_image.IsVisible, _empty.IsVisible) = (bitmap is not null, bitmap is null);
    }
}
