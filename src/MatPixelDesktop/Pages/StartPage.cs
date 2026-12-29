using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MatDesktop;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Pages;

/// <summary>What to begin with: a new picture, a file, the clipboard, the last pictures, the connections and the newest of the connected folders.</summary>
internal sealed class StartPage : Page
{
    private const int Recent = 12, Newest = 8;
    private readonly TilePanel _recent = new(), _places = new() { MinTileWidth = 220 };
    private readonly StackPanel _recentPart, _placePart, _folders = new() { Spacing = 30 };
    private string _shown = "", _shownPlaces = "";

    public StartPage(MainWindow window) : base(window, T("Womit möchtest du beginnen?", "What do you want to begin with?"))
    {
        var control = OperatingSystem.IsMacOS() ? "⌘ " : T("Strg+", "Ctrl+");
        var beginnings = new TilePanel { MinTileWidth = 220 };
        beginnings.Children.Add(Beginning("file-new", T("Neues Bild", "New picture"), control + "N", () => _ = Window.NewAsync()));
        beginnings.Children.Add(Beginning("folder-open", T("Öffnen", "Open"), control + "O", () => _ = Window.PickToOpenAsync()));
        beginnings.Children.Add(Beginning("paste", T("Aus der Zwischenablage", "From the clipboard"), control + "V", () => _ = Window.PasteAsync()));
        _recentPart = Part(T("Zuletzt verwendet", "Recently used"), Ui.Link(T("Liste leeren", "Clear the list"), window.Core.Files.LeaveAll), _recent);
        _recentPart.IsVisible = false;
        _placePart = Part(T("Verbindungen", "Connections"), Ui.Link(T("Verwalten", "Manage"), () => window.ShowPlace(MainWindow.Place.Connections)), _places);
        _placePart.IsVisible = false;
        // The tiles scroll up to the edges of the window: the room the page leaves there lies inside. (A negative margin does not do it, the body of a page is cut at its edges.)
        var edge = Frame.Padding;
        Frame.Padding = new Thickness(edge.Left, edge.Top, 0, 0);
        Frame.Message.Margin = new Thickness(0, 12, edge.Right, 0);
        Frame.Body = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new StackPanel { Spacing = 30, Margin = new Thickness(2, 2, edge.Right, edge.Bottom), Children = { beginnings, _recentPart, _placePart, _folders } }
        };
        DragDrop.SetAllowDrop(this, true);
        Background = Brushes.Transparent;
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) => _ = Window.OpenAsync([.. (e.DataTransfer.TryGetFiles() ?? []).Select(file => file.TryGetLocalPath()).OfType<string>()]));
    }

    private static Tile Beginning(string icon, string name, string key, Action begin) =>
        new(name, key, new MatIcon { Icon = icon, Size = 30 }.Use(MatIcon.ForegroundProperty, "Mat.AccentText"), begin) { PictureHeight = 92 };

    private static StackPanel Part(string title, Control? right, Control content)
    {
        var heading = Ui.Text(title, "MatText.SectionTitle", wraps: false);
        heading.VerticalAlignment = VerticalAlignment.Center;
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { heading } };
        if (right is not null)
        {
            Grid.SetColumn(right, 1);
            line.Children.Add(right);
        }
        return new StackPanel { Spacing = 12, Children = { line, content } };
    }

    public override void Refresh()
    {
        var files = Window.Core.Files;
        var recent = files.Recent(Recent);
        var isGerman = IsGerman;
        // The same tiles are not made anew: their pictures would flicker.
        var now = string.Join('\n', recent.Select(file => $"{file.Id} {file.Used} {file.Stamp} {(File.Exists(files.PreviewOf(file.Id)) ? File.GetLastWriteTimeUtc(files.PreviewOf(file.Id)).Ticks : 0)}")) + isGerman;
        if (now != _shown)
        {
            _shown = now;
            _recentPart.IsVisible = recent.Count > 0;
            _recent.Children.Clear();
            _recent.Children.AddRange(recent.Select(TileOf));
        }
        var places = Window.Core.Connections.All;
        now = string.Join('\n', places.Select(place => $"{place.Connection.Id} {place.Name} {place.State} {place.Connection.Account}")) + isGerman;
        if (now != _shownPlaces)
        {
            _shownPlaces = now;
            _placePart.IsVisible = places.Count > 0;
            _places.Children.Clear();
            _places.Children.AddRange(places.Select(TileOf));
        }
        var folders = Window.Core.Folders;
        var parts = _folders.Children.OfType<FolderPart>().ToList();
        if (!parts.Select(part => part.Folder).SequenceEqual(folders))
        {
            _folders.Children.Clear();
            _folders.Children.AddRange(parts = [.. folders.Select(folder => new FolderPart(this, folder))]);
        }
        foreach (var part in parts) _ = part.FillAsync();
    }

    /// <summary>A connection: a click shows its pictures in the Open dialog of the editor.</summary>
    private Tile TileOf(PlaceStatus place)
    {
        var connection = place.Connection;
        var isUsable = place.State != PlaceState.SignIn;
        var detail = place.State switch
        {
            PlaceState.SignIn => T("Neu verbinden", "Connect again"),
            PlaceState.Away => T("Nicht erreichbar", "Not reachable"),
            _ => connection.Account.Length > 0 ? connection.Account : ConnectionsPage.NameOf(connection.Kind)
        };
        return Beginning(ConnectionsPage.IconOf(connection.Kind), place.Name, detail, () =>
        {
            if (isUsable) _ = Window.BrowseAsync(connection.Id);
            else Window.ShowConnect(connection.Kind, connection.Address);
        });
    }

    /// <summary>One of the last pictures; its small picture is the one the editor has made, else one of the file or the place.</summary>
    private Tile TileOf(KnownFile file)
    {
        var files = Window.Core.Files;
        var kept = files.PreviewOf(file.Id);
        var leave = Ui.MenuItem("x", T("Aus der Liste nehmen", "Take from the list"), () => files.Leave(file.Id));
        if (file.Place is not { } place) return TileOf(file.Path, Ui.When(file.Used!.Value), async () => File.Exists(kept) ? await File.ReadAllBytesAsync(kept) : Window.Core.Previews.Of(file.Path), leave);
        var name = Window.Core.Connections.Find(place.Connection)?.Name ?? "";
        return TileOf(place.Name, $"{Ui.When(file.Used!.Value)} · {name}", string.Join(" / ", new[] { name, place.Folder, place.Name }.Where(step => step.Length > 0)), async () => File.Exists(kept) ? await File.ReadAllBytesAsync(kept) : await files.PictureThereAsync(file.Id),
            () => _ = Window.OpenKnownAsync(file), place.Page is { } page ? [Ui.MenuItem("external", T("Im Browser zeigen", "Show in the browser"), () => Ui.OpenExternal(page)), leave] : [leave]);
    }

    private Tile TileOf(string path, string detail, Func<Task<byte[]?>> preview, params MenuItem[] more) =>
        TileOf(Path.GetFileName(path), detail, path, preview, () => _ = Window.OpenAsync([path]), [Ui.MenuItem("folder-open", OperatingSystem.IsMacOS() ? T("Im Finder zeigen", "Show in Finder") : OperatingSystem.IsLinux() ? T("Im Dateimanager zeigen", "Show in the file manager") : T("Im Explorer zeigen", "Show in Explorer"), () => Ui.ShowInFolder(path)), .. more]);

    private static Tile TileOf(string name, string detail, string where, Func<Task<byte[]?>> preview, Action open, IReadOnlyList<MenuItem> menu)
    {
        var empty = new MatIcon { Icon = "image", Size = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.TextFaint");
        var tile = new Tile(name, detail, new Picture(preview, empty), open, () => menu);
        ToolTip.SetTip(tile, where);
        return tile;
    }

    /// <summary>The newest pictures of one connected folder, or why there are none.</summary>
    private sealed class FolderPart : StackPanel
    {
        private readonly StartPage _page;
        private readonly TilePanel _tiles = new();
        private readonly TextBlock _sentence = Ui.Text("", "MatText.Muted");
        private IReadOnlyList<FolderPicture>? _shown;

        public FolderPart(StartPage page, PictureFolder folder)
        {
            (_page, Folder) = (page, folder);
            _sentence.IsVisible = false;
            Children.Add(Part(folder.Name, Ui.Link(T("Mehr aus diesem Ordner", "More from this folder"), () => _ = page.Window.PickToOpenAsync(folder.Path)), new Panel { Children = { _tiles, _sentence } }));
        }

        public PictureFolder Folder { get; }

        public async Task FillAsync()
        {
            try
            {
                var pictures = await Folder.NewestAsync(Newest);
                Say(pictures.Count == 0 ? T("Hier sind noch keine Bilder.", "There are no pictures here yet.") : null);
                if (_shown is not null && _shown.SequenceEqual(pictures)) return;
                _shown = pictures;
                _tiles.Children.Clear();
                _tiles.Children.AddRange(pictures.Select(picture => _page.TileOf(picture.Path, Ui.When(picture.Changed), () => Task.FromResult(_page.Window.Core.Previews.Of(picture.Path)))));
            }
            catch (HostProblem problem)
            {
                _shown = null;
                _tiles.Children.Clear();
                Say(problem.Code == HostProblem.Gone ? T("Diesen Ordner gibt es nicht mehr.", "This folder is no longer there.") : problem.Text);
            }
        }

        private void Say(string? sentence)
        {
            _sentence.Text = sentence;
            _sentence.IsVisible = sentence is not null;
        }
    }
}
