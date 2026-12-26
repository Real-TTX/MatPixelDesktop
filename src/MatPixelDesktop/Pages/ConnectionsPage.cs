using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using MatDesktop;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;
using MatPixelDesktop.Dialogs;

namespace MatPixelDesktop.Pages;

/// <summary>Everything MatPixel is connected to: servers, MatCloud, MatPhotos, the NAS and folders.</summary>
internal sealed class ConnectionsPage : Page
{
    /// <param name="Id">The id of the connection, or the path of the folder.</param>
    private sealed record Entry(string Id, string Name, string? Detail, string Icon, string Kind, string Account, string State)
    {
        public PictureFolder? Folder { get; init; }
        public bool IsPlace => Folder is null;
    }

    private const string Gone = "gone", Checking = "checking";
    private readonly MatTable<Entry> _table = new(T("Verbindungen", "Connections"));
    private readonly MatEmptyState _empty;
    private readonly Button _open, _check, _again, _disconnect;
    private readonly HashSet<string> _checking = [];
    /// <summary>What is known of the folders: whether they are on a NAS, and how they stand.</summary>
    private readonly Dictionary<string, (bool IsOnNas, string State)> _folders = [];

    public ConnectionsPage(MainWindow window) : base(window, T("Verbindungen", "Connections"))
    {
        _table.AddColumn(T("Name", "Name"), "3*", entry => new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12, Children = { MatLayout.IconTile(entry.Icon, 34, 18, MatTone.Accent), InColumn(MatTable.TwoLineCell(entry.Name, entry.Detail), 1) }
        });
        _table.AddColumn(T("Art", "Kind"), "110", entry => MatTable.TextCell(entry.Kind, "Mat.TextMuted"));
        _table.AddColumn(T("Konto", "Account"), "2*", entry => MatTable.TextCell(entry.Account, "Mat.TextMuted"));
        _table.AddColumn(T("Zustand", "State"), "170", entry => PillOf(entry.State));
        _table.SelectionChanged += (_, _) => ShowActions();
        _table.ItemActivated += (_, _) => Open();
        _open = Ui.Button("folder-open", T("Öffnen", "Open"), Open);
        _check = Ui.Button("refresh", T("Prüfen", "Check"), () => _ = CheckAsync());
        _again = Ui.Button("key", T("Neu verbinden", "Connect again"), () => { if (_table.SelectedItem is { } entry && window.Core.Connections.Find(entry.Id) is { } place) window.ShowConnect(place.Connection.Kind, place.Connection.Address); });
        _disconnect = Ui.Button("x", T("Trennen", "Disconnect"), () => _ = DisconnectAsync());
        MatActionBar.SetSeparated(_disconnect, true);
        Frame.SetFooter(new MatActionBar { Children = { _open, _check, _again, _disconnect } });
        Frame.AddHeaderButton(ConnectButton());
        _empty = new MatEmptyState("plug", T("Noch nichts verbunden", "Nothing is connected yet"), T("Verbinde den Ort, an dem deine Bilder liegen.", "Connect the place where your pictures are."), ConnectButton());
    }

    /// <summary>"Verbinden" offers what there is to connect; there is one MatCloud.</summary>
    private Button ConnectButton()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var button = new Button { Content = new MatIconLabel("plug", T("Verbinden", "Connect")), VerticalAlignment = VerticalAlignment.Center, Flyout = menu, Theme = Ui.Theme("MatButton.Primary") }.Named(T("Verbinden", "Connect"));
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            foreach (var item in Choices()) menu.Items.Add(item);
        };
        return button;
    }

    /// <summary>What the button offers; internal for tests.</summary>
    internal IEnumerable<Control> Choices()
    {
        foreach (var kind in ConnectionKind.All)
            if (kind != ConnectionKind.Cloud || Window.Core.Connections.All.All(place => place.Connection.Kind != kind)) yield return Ui.MenuItem(IconOf(kind), NameOf(kind), () => Window.ShowConnect(kind));
        yield return new Separator();
        yield return Ui.MenuItem("hard-drive", T("NAS oder Ordner", "NAS or folder"), () => _ = ConnectFolderAsync());
    }

    public static string NameOf(string kind) => kind switch { ConnectionKind.Cloud => "MatCloud", ConnectionKind.Photo => "MatPhoto", _ => "Server" };
    public static string IconOf(string kind) => kind switch { ConnectionKind.Cloud => "cloud", ConnectionKind.Photo => "image", _ => "server" };

    private static Control InColumn(Control control, int column)
    {
        Grid.SetColumn(control, column);
        return control;
    }

    private static MatStatePill PillOf(string state)
    {
        var (text, icon, tone) = state switch
        {
            Checking => (T("Wird geprüft …", "Checking …"), "refresh", MatTone.Muted),
            PlaceState.Away => (T("Nicht erreichbar", "Not reachable"), "alert", MatTone.Warning),
            PlaceState.SignIn => (T("Neu verbinden", "Connect again"), "key", MatTone.Danger),
            Gone => (T("Nicht mehr da", "No longer there"), "x-circle", MatTone.Danger),
            _ => (T("Verbunden", "Connected"), "check-circle", MatTone.Success)
        };
        return new MatStatePill(text, icon, tone) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    }

    // ---------------------------------------------------------------------------------------- the list

    public override void Refresh()
    {
        Window.Core.Connections.LookAgain();
        Show();
        foreach (var folder in Window.Core.Folders) _ = LookAsync(folder);
    }

    /// <param name="chosen">The one that has just been connected.</param>
    public void Show(string? chosen = null)
    {
        List<Entry> entries = [.. Window.Core.Connections.All.Select(EntryOf), .. Window.Core.Folders.Select(EntryOf)];
        Frame.ShowTools(entries.Count > 0);
        Frame.Body = entries.Count > 0 ? _table : _empty;
        _table.SetItems(entries, entry => entry.Id, preferredKey: chosen);
        ShowActions();
    }

    private Entry EntryOf(PlaceStatus place)
    {
        var (connection, address) = (place.Connection, new Uri(place.Connection.Address).Authority);
        return new Entry(connection.Id, place.Name, address == place.Name || connection.Address == PlaceAddress.MatCloud ? null : address, IconOf(connection.Kind), NameOf(connection.Kind), connection.Account, _checking.Contains(connection.Id) ? Checking : place.State);
    }

    private Entry EntryOf(PictureFolder folder)
    {
        var (isOnNas, state) = _folders.GetValueOrDefault(folder.Path, (false, Checking));
        return new Entry(folder.Path, folder.Name, folder.Path, isOnNas ? "hard-drive" : "folder", isOnNas ? "NAS" : T("Ordner", "Folder"), "", _checking.Contains(folder.Path) ? Checking : state) { Folder = folder };
    }

    private void ShowActions()
    {
        var entry = _table.SelectedItem;
        (_open.IsEnabled, _check.IsEnabled, _disconnect.IsEnabled) = (entry is not null && entry.State != PlaceState.SignIn, entry is not null && entry.State != Checking, entry is not null);
        _again.IsVisible = entry is { IsPlace: true };
    }

    /// <summary>How a folder stands; null when it is there.</summary>
    private async Task<HostProblem?> LookAsync(PictureFolder folder)
    {
        var isOnNas = await Task.Run(() => folder.IsOnNas);
        HostProblem? problem = null;
        try { await folder.NewestAsync(1); }
        catch (HostProblem found) { problem = found; }
        var now = (isOnNas, problem is null ? PlaceState.Ok : problem.Code == HostProblem.Gone ? Gone : PlaceState.Away);
        if (_folders.GetValueOrDefault(folder.Path) == now && _folders.ContainsKey(folder.Path)) return problem;
        _folders[folder.Path] = now;
        Show();
        return problem;
    }

    // ---------------------------------------------------------------------------------------- what the buttons do

    private void Open()
    {
        if (_table.SelectedItem is not { } entry || !_open.IsEnabled) return;
        if (entry.Folder is { } folder) Ui.OpenExternal(folder.Path);
        else _ = Window.BrowseAsync(entry.Id);
    }

    private Task CheckAsync() => TryAsync(async () =>
    {
        if (_table.SelectedItem is not { } entry || !_checking.Add(entry.Id)) return;
        Show();
        try
        {
            if (entry.Folder is null) await Window.Core.Connections.CheckAsync(entry.Id);
            else if (await LookAsync(entry.Folder) is { } problem) throw problem;
            Say(F("{0} ist verbunden.", "{0} is connected.", entry.Name));
        }
        finally
        {
            _checking.Remove(entry.Id);
            Show();
        }
    });

    private Task DisconnectAsync() => TryAsync(async () =>
    {
        if (_table.SelectedItem is not { } entry) return;
        if (entry.Folder is { } folder) Window.Core.Disconnect(folder.Path);
        else if (await Dialog.AskAsync(Window, F("{0} trennen?", "Disconnect {0}?", entry.Name), T("Deine Bilder bleiben dort.", "Your pictures stay there."), T("Trennen", "Disconnect")))
            await Window.Core.Connections.DisconnectAsync(entry.Id);
        Show();
    });

    private Task ConnectFolderAsync() => TryAsync(async () =>
    {
        var picked = await Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("NAS oder Ordner verbinden", "Connect a NAS or folder") });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
        if (Window.Core.Connect(folder)) Refresh();
        else Say(T("Dieser Ordner ist schon verbunden.", "This folder is connected already."), MatInfoSeverity.Info);
    });
}
