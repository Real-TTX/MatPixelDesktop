using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Core.Editor;

public enum HostPage { Home, Settings, About }

/// <summary>What the editor asks of the window: dialogs, the clipboard, another page. Called on any thread.</summary>
public interface IEditorHost
{
    /// <returns>The paths, none when it was cancelled.</returns>
    Task<IReadOnlyList<string>> PickToOpenAsync(bool isLayer);

    /// <param name="name">Without an ending.</param>
    /// <param name="type">One of <see cref="Imaging.PictureTypes.Written"/>.</param>
    /// <returns>Null when it was cancelled.</returns>
    Task<string?> PickToSaveAsync(string name, string type);

    /// <returns>A PNG, or null when there is no picture on the clipboard.</returns>
    Task<byte[]?> ReadClipboardAsync();

    Task WriteClipboardAsync(byte[] png);

    void Report(EditorState state);

    void Show(HostPage page);

    /// <summary>What the head of the editor shows (docs/HOST.md of MatPixel, "Parts the app draws"): the window draws it. The menus come once and when one of them changes, the state whenever something of it does.</summary>
    void Draw(HeadMenus menus);

    void Draw(HeadState state);

    /// <summary>The tools and their options: once, and again when the fonts of this computer are there.</summary>
    void Draw(ToolSet tools);

    /// <summary>The tool in the hand, its values, the colours, the zoom.</summary>
    void Draw(ToolState state);

    /// <summary>A small picture of an open one.</summary>
    void Draw(string picture, byte[] png);

    /// <summary>Opens a page of a connection in the browser of the system.</summary>
    void Visit(Uri page);
}
