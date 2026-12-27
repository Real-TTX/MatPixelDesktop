using Avalonia.Threading;
using MatPixelDesktop.Core.Editor;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop;

/// <summary>What the editor asks of the window, from the threads of its service to the one of the window.</summary>
internal sealed class EditorHost(MainWindow window) : IEditorHost
{
    public Task<IReadOnlyList<string>> PickToOpenAsync(bool isLayer) => Dispatcher.UIThread.InvokeAsync(() => window.PickAsync(isLayer ? T("Als Ebene einfügen", "Insert as a layer") : T("Bild öffnen", "Open picture"), isMultiple: true));

    public Task<string?> PickToSaveAsync(string name, string type) => Dispatcher.UIThread.InvokeAsync(() => window.PickToSaveAsync(name, type));

    public async Task<byte[]?> ReadClipboardAsync() => await Dispatcher.UIThread.InvokeAsync(window.ReadClipboard) is { } rest ? await rest() : null;

    public async Task WriteClipboardAsync(byte[] png)
    {
        // Only Windows needs the old kind of bitmap.
        var dib = OperatingSystem.IsWindows() ? await Task.Run(() => Core.Imaging.Dib.FromPng(png)) : null;
        await Dispatcher.UIThread.InvokeAsync(() => window.WriteClipboard(png, dib));
    }

    public void Report(EditorState state) => Ui.Post(() => window.OnState(state));

    public void Show(HostPage page) => Ui.Post(() => window.OnShow(page));

    public void Draw(HeadMenus menus) => Ui.Post(() => window.OnHead(menus));

    public void Draw(HeadState state) => Ui.Post(() => window.OnHead(state));

    public void Draw(ToolSet tools) => Ui.Post(() => window.OnTools(tools));

    public void Draw(ToolState state) => Ui.Post(() => window.OnTools(state));

    public void Draw(string picture, byte[] png) => Ui.Post(() => window.OnSmall(picture, png));

    public void Draw(SideSet side) => Ui.Post(() => window.OnSide(side));

    public void DrawLayers(LayerState? layers) => Ui.Post(() => window.OnSide(layers));

    public void Draw(HistoryState history) => Ui.Post(() => window.OnSide(history));

    public void Draw(Palette palette) => Ui.Post(() => window.OnSide(palette));

    public void DrawSmall(string name, byte[] png) => Ui.Post(() => window.OnSideSmall(name, png));

    public void DrawCard(EditorForm? card) => Ui.Post(() => window.OnCard(card));

    public void DrawValues(FormState? values) => Ui.Post(() => window.OnCard(values));

    public void DrawCounts(FormCounts? counts) => Ui.Post(() => window.OnCard(counts));

    public void Draw(FormStack dialogs) => Ui.Post(() => window.OnDialogs(dialogs));

    public void Draw(FormAnswers answers) => Ui.Post(() => window.OnDialogs(answers));

    public Task<IReadOnlyList<PictureFile>> BrowseAsync(bool isLayer, string? place) => Dispatcher.UIThread.InvokeAsync(() => window.PickPicturesAsync(isLayer, place));

    public Task<PictureFile?> PickPlaceAsync(string name, bool isForLink, bool hasComputer) => Dispatcher.UIThread.InvokeAsync(() => window.PickPlaceAsync(name, isForLink, hasComputer));

    public Task ShareAsync(string file) => Dispatcher.UIThread.InvokeAsync(() => window.ShareAsync(file));

    public void Visit(Uri page) => Ui.Post(() => Ui.OpenExternal(page.AbsoluteUri));
}
