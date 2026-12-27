using Avalonia;
using Avalonia.Controls;
using MatDesktop;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Dialogs;

/// <summary>"Open" with everything MatPixel is connected to. A click on a picture opens it, one on this computer leads to the dialog of the system.</summary>
internal sealed class BrowseDialog : DialogWindow
{
    private readonly MatPixelApp _core;
    private readonly PlaceColumn _places;
    private readonly Shelf _shelf;
    private readonly MatInfoBar _problem = new() { Margin = new Thickness(0, 0, 0, 12) };
    private bool _isOpening;

    /// <param name="place">Where it begins; null for where the last one was.</param>
    public BrowseDialog(MatPixelApp core, string title, string? place) : base(title, 900)
    {
        _core = core;
        (SizeToContent, Height, MinWidth, MinHeight, CanResize) = (SizeToContent.Manual, 620, 640, 420, true);
        _shelf = new Shelf(core, item => _ = OpenAsync(item)) { ShowConnect = id => { Close(); ShowConnect?.Invoke(id); } };
        _places = new PlaceColumn(core, core.Connections.All, hasComputer: true, Choose);
        _problem.Hide();
        DockPanel.SetDock(_problem, Dock.Top);
        var right = new DockPanel { Children = { _problem, _shelf } };
        Grid.SetColumn(right, 1);
        var cancel = new Button { Content = T("Abbrechen", "Cancel"), IsCancel = true };
        cancel.Click += (_, _) => Close();
        Arrange(new Grid { ColumnDefinitions = new ColumnDefinitions("200,*"), ColumnSpacing = 20, Margin = new Thickness(Edge - 8, 0, Edge - 14, 0), Children = { new ScrollViewer { Content = _places }, right } }, [cancel]);
        var last = core.Settings.Read().LastPlace;
        _places.Choose(new[] { place, last }.OfType<string>().FirstOrDefault(id => core.Connections.Find(id) is not null) ?? _places.First);
    }

    public Action<string>? ShowConnect { get; init; }

    public IReadOnlyList<PictureFile> Files { get; private set; } = [];

    /// <summary>The dialog of the system is wanted, perhaps in this <see cref="Folder"/>.</summary>
    public bool WantsComputer { get; private set; }

    public string? Folder { get; private set; }

    private void Choose(string id)
    {
        _problem.Hide();
        if (_core.Connections.Find(id) is not { } place)
        {
            (WantsComputer, Folder) = (true, PlaceColumn.FolderOf(id));
            Close();
            return;
        }
        _core.Settings.Update(settings => settings with { LastPlace = id });
        _shelf.Show(place);
    }

    private async Task OpenAsync(PlaceItem item)
    {
        if (_isOpening) return;
        (_isOpening, _shelf.IsEnabled) = (true, false);
        _problem.Hide();
        try
        {
            var place = _places.Chosen;
            Files = await Task.Run(() => _core.Files.OpenAsync(place, [item.Key], CancellationToken.None));
            Close();
        }
        catch (HostProblem problem) { _problem.Show($"{item.Name}: {problem.Text}", MatInfoSeverity.Error); }
        finally { (_isOpening, _shelf.IsEnabled) = (false, true); }
    }
}
