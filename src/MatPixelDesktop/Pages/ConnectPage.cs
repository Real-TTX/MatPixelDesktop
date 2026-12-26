using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Places;

namespace MatPixelDesktop.Pages;

/// <summary>Connects a server, MatCloud or a MatPhoto: the address here, the sign-in in the browser.</summary>
internal sealed class ConnectPage : Page
{
    private readonly string _kind;
    private readonly TextBox _address = new TextBox { MaxLength = 300 }.Named(T("Adresse", "Address"));
    private readonly MatFormField _field;
    private readonly Border _card = Ui.Card(new Panel());
    private CancellationTokenSource? _connecting;

    /// <param name="address">Of a connection that is there already: then it begins at once.</param>
    public ConnectPage(MainWindow window, string kind, string? address) : base(window, kind == ConnectionKind.Server ? T("Server verbinden", "Connect a server") : F("{0} verbinden", "Connect {0}", ConnectionsPage.NameOf(kind)), kind switch
    {
        ConnectionKind.Cloud => T("Deine Bilder und Einstellungen auf jedem Computer.", "Your pictures and settings on every computer."),
        ConnectionKind.Photo => T("Bearbeite die Fotos aus deinem MatPhoto.", "Edit the photos of your MatPhoto."),
        _ => T("Öffne und speichere die Bilder auf deinem MatPixel-Server.", "Open and save the pictures on your MatPixel server.")
    })
    {
        _kind = kind;
        Frame.AddHeaderButton(Ui.Button("back", T("Zurück", "Back"), () => window.ShowPlace(MainWindow.Place.Connections)));
        _address.Watermark = kind == ConnectionKind.Photo ? "photo.example.com" : "pixel.example.com";
        _address.Text = address ?? (kind == ConnectionKind.Cloud ? PlaceAddress.MatCloud : "");
        _address.KeyDown += (_, e) => { if (e.Key == Key.Enter) Connect(); };
        _field = new MatFormField { Label = T("Adresse", "Address"), Hint = T("Du meldest dich dort im Browser an und erlaubst diesen Computer.", "You sign in there in the browser and allow this computer."), Content = _address };
        _card.VerticalAlignment = VerticalAlignment.Top;
        Frame.Body = MatPage.FormBody(_card);
        AskForAddress();
        AttachedToVisualTree += (_, _) => Ui.Post(() =>
        {
            if (address is null) _address.Focus();
            else Connect();
        });
        DetachedFromVisualTree += (_, _) => _connecting?.Cancel();
    }

    /// <summary>For tests.</summary>
    public string Address { get => _address.Text ?? ""; set => _address.Text = value; }
    /// <summary>What is wrong with the address; for tests.</summary>
    public string? Error => _field.Error;

    private void AskForAddress()
    {
        // A control has one parent at a time.
        (_field.Parent as Panel)?.Children.Remove(_field);
        _card.Child = new StackPanel { Spacing = 14, Children = { _field, Row(Ui.Button("plug", T("Verbinden", "Connect"), Connect, isPrimary: true)) } };
    }

    private static StackPanel Row(params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(buttons);
        return row;
    }

    public void Connect() => _ = TryAsync(async () =>
    {
        if (_connecting is not null) return;
        _field.Error = null;
        try { PlaceAddress.Parse(_address.Text); }
        catch (ConnectException wrong)
        {
            _field.Error = wrong.Message;
            _address.Focus();
            return;
        }
        using var connecting = _connecting = new CancellationTokenSource();
        try
        {
            _card.Child = Ui.Text(T("Verbindung wird aufgebaut …", "Connecting …"), "MatText.Muted");
            var connection = await Window.Core.Connections.ConnectAsync(_kind, _address.Text, ShowCode, Ui.OpenExternal, connecting.Token);
            Window.ShowConnected(connection);
        }
        finally
        {
            _connecting = null;
            AskForAddress();
        }
    });

    private void ShowCode(SignInCode start)
    {
        var code = new SelectableTextBlock { Text = start.Code, FontSize = 30, FontWeight = FontWeight.SemiBold, LetterSpacing = 3 }.Named(T("Code: ", "Code: ") + start.Code);
        _card.Child = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                Ui.Text(T("Erlaube es im Browser", "Allow it in the browser"), "MatText.SectionTitle"),
                Ui.Text(T("Melde dich dort an und vergleiche diesen Code.", "Sign in there and compare this code."), "MatText.Muted"), code,
                Row(Ui.Button("external", T("Browser noch einmal öffnen", "Open the browser again"), () => Ui.OpenExternal(start.Page)), Ui.Button("x", T("Abbrechen", "Cancel"), () => _connecting?.Cancel()))
            }
        };
    }
}
