using System.Runtime.Versioning;
using MatDesktop;
using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Setup;

/// <summary>Install, update and remove in MatDesktop's setup window. The downloaded program is its own setup.</summary>
[SupportedOSPlatform("windows")]
internal static class SetupWindow
{
    public static MatSetupWindow Create(MatSetupMode mode, string folder, string? installed, Func<MatSetupRun, Task> work)
    {
        var offered = InstallerConfig.Offered;
        IReadOnlyList<MatSetupStep> steps = mode switch
        {
            MatSetupMode.Uninstall => [MatSetupStep.Uninstall(T("MatPixel wird von diesem Computer entfernt. Deine Bilder bleiben.", "MatPixel is removed from this computer. Your pictures stay."))],
            MatSetupMode.Update => [MatSetupStep.Welcome(T("Ein laufendes MatPixel sichert deine offenen Bilder und wird beendet.", "A running MatPixel keeps your open pictures and is closed."))],
            _ =>
            [
                MatSetupStep.Welcome(T("Bilder mit Ebenen bearbeiten, auch ohne Internet.", "Edit pictures with layers, also without the internet."), Ui.Text(F("Für dein Benutzerkonto, ohne Administratorrechte, nach\n{0}", "For your user account, without administrator rights, to\n{0}", folder), "MatText.Muted")),
                MatSetupStep.WithOptions(null,
                    MatSetupOption.DesktopShortcut(T("Im Startmenü steht MatPixel immer.", "MatPixel is always in the Start menu.")) with { IsOn = offered.DesktopShortcut.Default },
                    new MatSetupOption("files", T("MatPixel-Dateien öffnen", "Open MatPixel files"), T("Ein Doppelklick auf .matpixel öffnet das Bild hier.", "A double click on .matpixel opens the picture here."), InstallChoices.Defaults.OwnFiles == true),
                    MatSetupOption.AutomaticUpdates(T("Beim Beenden, nie während der Arbeit.", "When MatPixel closes, never while you work.")) with { IsOn = offered.AutomaticUpdates.Default },
                    MatSetupOption.Autostart() with { IsOn = offered.Autostart.Default },
                    new MatSetupOption("tray", Tray.Title, Tray.Description, offered.MinimizeToTray.Default))
            ]
        };
        return new MatSetupWindow(new MatSetup(App.ProductName, App.Version, App.Channel, mode, steps, work)
        {
            Logo = Ui.Logo, WordMark = Ui.WordMark(), InstalledVersion = installed,
            Finish = mode == MatSetupMode.Uninstall ? MatSetupStep.Finish(T("MatPixel wurde entfernt.", "MatPixel was removed."), offersStart: false) : MatSetupStep.Finish(T("MatPixel ist installiert.", "MatPixel is installed.")),
            DeleteDataText = T("Auch die Einstellungen löschen", "Also delete the settings"),
            DeleteDataDescription = T("Damit gehen auch offene Bilder verloren, die du nicht gespeichert hast.", "Open pictures that you have not saved are lost with them.")
        });
    }

    /// <summary>What the switches of the window say.</summary>
    public static InstallChoices ChoicesOf(IReadOnlyDictionary<string, bool> options) => new(options.GetValueOrDefault("shortcut"), options.GetValueOrDefault("autostart"), options.GetValueOrDefault("updates"), options.GetValueOrDefault("tray"), options.GetValueOrDefault("files"));

    public static void Show(Installation installation, AppPaths paths, JsonFile<AppSettings> settings, bool isUninstall, Action done)
    {
        var installed = installation.InstalledVersion;
        MatSetupWindow window = null!;
        window = Create(isUninstall ? MatSetupMode.Uninstall : installed is null ? MatSetupMode.Setup : MatSetupMode.Update, installation.ProgramFolder, installed, run => Task.Run(() =>
        {
            void Report(string step) => run.Progress.Report(new MatSetupReport(step, MatSetupStepState.Done));
            if (isUninstall) installation.Remove(run.DeleteData ? paths : null, Report);
            else installation.Install(Environment.ProcessPath!, installed is null ? ChoicesOf(run.Options) : new InstallChoices(), settings, Report);
        }));
        var isDone = false;
        void End()
        {
            if (isDone) return;
            isDone = true;
            if (window.StartNow) installation.StartInstalled();
            done();
        }
        window.Finished += (_, _) => End();
        window.Closed += (_, _) => End();
        window.Show();
        window.Activate();
    }
}
