using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using MatDesktop;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Places;
using MatPixelDesktop.Pages;

namespace MatPixelDesktop.Controls;

/// <summary>Where a picture may lie: the connections, the folders one has connected, and this computer.</summary>
internal sealed class PlaceColumn : StackPanel
{
    /// <summary>This computer; a folder is <see cref="FolderSign"/> and its path.</summary>
    public const string Computer = "";
    private const string FolderSign = "folder:";
    private readonly Action<string> _choose;

    public PlaceColumn(MatPixelApp core, IEnumerable<PlaceStatus> places, bool hasComputer, Action<string> choose)
    {
        (_choose, Spacing) = (choose, 2);
        this.Named(T("Ort", "Place"));
        foreach (var place in places) Add(place.Connection.Id, ConnectionsPage.IconOf(place.Connection.Kind), place.Name, place.State != PlaceState.Ok);
        if (!hasComputer) return;
        foreach (var folder in core.Folders) Add(FolderSign + folder.Path, "folder", folder.Name, isAlert: false, folder.Path);
        Add(Computer, "monitor", T("Dieser Computer", "This computer"), isAlert: false);
    }

    public string Chosen { get; private set; } = Computer;

    /// <summary>The path of a folder, null for everything else.</summary>
    public static string? FolderOf(string place) => place.StartsWith(FolderSign, StringComparison.Ordinal) ? place[FolderSign.Length..] : null;

    public bool Has(string place) => Children.OfType<ToggleButton>().Any(button => button.Tag as string == place);

    public string First => (string)Children[0].Tag!;

    public void Choose(string place)
    {
        Chosen = place;
        foreach (var button in Children.OfType<ToggleButton>()) button.IsChecked = button.Tag as string == place;
        _choose(place);
    }

    private void Add(string id, string icon, string name, bool isAlert, string? tip = null)
    {
        var words = Ui.Text(name, wraps: false);
        words.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(words, 1);
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10, Children = { new MatIcon { Icon = icon, Size = 17, VerticalAlignment = VerticalAlignment.Center }, words } };
        if (isAlert)
        {
            var alert = new MatIcon { Icon = "alert", Size = 15, VerticalAlignment = VerticalAlignment.Center }.Use(MatIcon.ForegroundProperty, "Mat.WarningText");
            Grid.SetColumn(alert, 2);
            content.Children.Add(alert);
        }
        var button = new ToggleButton { Tag = id, Content = content, Height = 36, MinHeight = 0, Padding = new Thickness(10, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch }.Themed("MatRibbon.Toggle").Named(name);
        ToolTip.SetTip(button, tip ?? name);
        button.Click += (_, _) => Choose(id);
        Children.Add(button);
    }
}
