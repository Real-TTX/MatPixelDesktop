using Avalonia.Media.Imaging;
using MatDesktop;
using MatPixelDesktop.Core.Business;

namespace MatPixelDesktop;

/// <summary>The icon in the notification area of Windows or the menu bar of a Mac. It is only there when the person wants MatPixel to stay.</summary>
internal sealed class Tray : IDisposable
{
    private readonly App _app;
    private readonly MatTrayMenu _menu;
    private readonly MatTray _tray;

    public Tray(App app, MatPixelApp core)
    {
        _app = app;
        _menu = new MatTrayMenu(App.ProductName, App.Version, app.Quit)
        {
            Open = () => app.ShowWindow(), Settings = () => app.ShowWindow().ShowPlace(MainWindow.Place.Settings), LogFolder = () => Ui.OpenExternal(core.Paths.LogFolder), State = MatState.Running, TooltipText = App.ProductName
        };
        _menu.AddOwn(T("Neues Bild", "New picture"), () => _ = app.ShowWindow().NewAsync()).AddOwn(T("Bild öffnen …", "Open picture …"), () => _ = app.ShowWindow().PickToOpenAsync());
        _tray = new MatTray(app, _menu, Mark());
    }

    public static string Title => T("Anwendung ins Tray minimieren", "Minimize to tray");

    public static string Description => OperatingSystem.IsMacOS()
        ? T("Beim Schließen läuft MatPixel in der Menüleiste weiter.", "When closed, MatPixel keeps running in the menu bar.")
        : T("Beim Schließen läuft MatPixel im Infobereich weiter.", "When closed, MatPixel keeps running in the notification area.");

    /// <summary>A Mac colours the icons of its menu bar itself.</summary>
    private static Bitmap Mark() => OperatingSystem.IsMacOS() ? new Bitmap(Ui.Open("tray-macos.png")) : Ui.Logo;

    public void ShowUpdate(bool isThere)
    {
        _menu.InstallUpdate = isThere ? () => _app.ShowWindow().ShowPlace(MainWindow.Place.Settings) : null;
        _tray.Refresh();
    }

    public void Dispose() => _tray.Dispose();
}
