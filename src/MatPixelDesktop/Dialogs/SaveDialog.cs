using Avalonia;
using Avalonia.Controls;
using MatDesktop;
using MatPixelDesktop.Controls;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Dialogs;

/// <summary>"Save as" with everything a picture can be put into: its name, the place and there a folder.</summary>
internal sealed class SaveDialog : DialogWindow
{
    private readonly MatPixelApp _core;
    private readonly TextBox _name = new TextBox { MaxLength = 120 }.Named(T("Name", "Name"));
    private readonly PlaceColumn _places;
    private readonly Shelf _shelf;
    private readonly TextBlock _computer = Ui.Text(T("Den Ordner wählst du im nächsten Schritt.", "You choose the folder in the next step."), "MatText.Muted");
    private readonly TextBlock _top = Ui.Text("", "MatText.Muted");
    private readonly MatInfoBar _problem = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button _save;

    public SaveDialog(MatPixelApp core, string name, bool isForLink, bool hasComputer) : base(T("Speichern unter", "Save as"), 760)
    {
        _core = core;
        (SizeToContent, Height, MinWidth, MinHeight, CanResize) = (SizeToContent.Manual, 520, 560, 400, true);
        _name.Text = name;
        _shelf = new Shelf(core, choose: null) { ShowConnect = id => { Close(); ShowConnect?.Invoke(id); } };
        _places = new PlaceColumn(core, core.Connections.All.Where(place => Fits(place, isForLink)), hasComputer, Choose);
        _save = new Button { Content = T("Speichern", "Save"), IsDefault = true, Theme = Ui.Theme("MatButton.Primary") };
        _save.Click += (_, _) => _ = SaveAsync();
        var cancel = new Button { Content = T("Abbrechen", "Cancel"), IsCancel = true };
        cancel.Click += (_, _) => Close();
        _problem.Hide();
        var field = new MatFormField { Label = T("Name", "Name"), Content = _name, Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(field, Dock.Top);
        DockPanel.SetDock(_problem, Dock.Bottom);
        var right = new Panel { Children = { _shelf, _computer, _top } };
        Grid.SetColumn(right, 1);
        Arrange(new DockPanel { Margin = new Thickness(Edge, 0), Children = { field, _problem, new Grid { ColumnDefinitions = new ColumnDefinitions("190,*"), ColumnSpacing = 20, Children = { new ScrollViewer { Content = _places }, right } } } }, [cancel, _save]);
        var last = core.Settings.Read().LastPlace;
        _places.Choose(_places.Has(last) ? last : _places.First);
        Opened += (_, _) =>
        {
            _name.Focus();
            _name.SelectAll();
        };
    }

    public Action<string>? ShowConnect { get; init; }

    /// <summary>Where it goes; nothing is written yet. Null when somebody changed their mind.</summary>
    public PictureFile? File { get; private set; }

    /// <summary>The dialog of the system is wanted, perhaps in this <see cref="Folder"/>.</summary>
    public bool WantsComputer { get; private set; }

    public string? Folder { get; private set; }

    public string PictureName { get; private set; } = "";

    /// <summary>A picture can be put there.</summary>
    public static bool Fits(PlaceStatus place, bool isForLink) => place.Ability.Saves && (!isForLink || place.Ability.Links);

    private void Choose(string id)
    {
        _problem.Hide();
        var place = _core.Connections.Find(id);
        (_shelf.IsVisible, _computer.IsVisible, _top.IsVisible) = (place?.Ability.Folders == true, place is null, place?.Ability.Folders == false);
        if (place is null) return;
        if (place.Ability.Folders) _shelf.Show(place);
        else _top.Text = F("Das Bild kommt zu deinen Bildern bei {0}.", "The picture goes to your pictures at {0}.", place.Name);
    }

    private async Task SaveAsync()
    {
        var (id, name) = (_places.Chosen, Core.Editor.EditorService.FileName(_name.Text));
        _core.Settings.Update(settings => settings with { LastPlace = id });
        PictureName = name;
        if (_core.Connections.Find(id) is null)
        {
            (WantsComputer, Folder) = (true, PlaceColumn.FolderOf(id));
            Close();
            return;
        }
        _save.IsEnabled = false;
        _problem.Hide();
        try
        {
            var folder = _shelf.IsVisible ? _shelf.Folder : null;
            File = await Task.Run(() => _core.Files.AnnounceAsync(id, name, folder, CancellationToken.None));
            Close();
        }
        catch (HostProblem problem) { _problem.Show(problem.Text, MatInfoSeverity.Error); }
        finally { _save.IsEnabled = true; }
    }
}
