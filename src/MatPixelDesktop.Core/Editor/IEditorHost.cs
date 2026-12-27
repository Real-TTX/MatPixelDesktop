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

    /// <summary>The words and buttons of the right column: once.</summary>
    void Draw(SideSet side);

    /// <param name="layers">Null without a picture.</param>
    void DrawLayers(LayerState? layers);

    void Draw(HistoryState history);

    void Draw(Palette palette);

    /// <summary>A small picture of a layer or a mask.</summary>
    /// <param name="name">As the layers name it.</param>
    void DrawSmall(string name, byte[] png);

    /// <param name="card">The form beside the picture, null for none.</param>
    void DrawCard(EditorForm? card);

    void DrawValues(FormState? values);

    void DrawCounts(FormCounts? counts);

    /// <summary>What the page asks: the window shows a dialog for each.</summary>
    void Draw(FormStack dialogs);

    void Draw(FormAnswers answers);

    /// <summary>The dialog Open with the places and this computer.</summary>
    /// <param name="place">Where it begins; null for where the last one was.</param>
    /// <returns>None when it was cancelled.</returns>
    Task<IReadOnlyList<PictureFile>> BrowseAsync(bool isLayer, string? place);

    /// <summary>Where a picture goes, and its name.</summary>
    /// <param name="isForLink">Only places that can give a link.</param>
    /// <param name="hasComputer">This computer counts, too.</param>
    /// <returns>Nothing is written yet; null when it was cancelled.</returns>
    Task<PictureFile?> PickPlaceAsync(string name, bool isForLink, bool hasComputer);

    /// <summary>The dialog with the link of a picture; ends when it is closed.</summary>
    Task ShareAsync(string file);

    /// <summary>Opens a page of a connection in the browser of the system.</summary>
    void Visit(Uri page);
}
