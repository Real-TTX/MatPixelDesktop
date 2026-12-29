using MatPixelDesktop.Core.Business;
using MatPixelDesktop.Core.Imaging;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;
using MatPixelDesktop.Core.Platform;
using Microsoft.Win32;
using Xunit;

namespace MatPixelDesktop.Tests;

public sealed class InstallTests
{
    [Fact]
    public void The_options_of_a_quiet_setup()
    {
        Assert.Equal(new InstallChoices(true, false, true, false, true), InstallChoices.Defaults);
        Assert.Equal(new InstallChoices(false, true, false, true, false), InstallChoices.Parse(["--quiet", "--desktop-shortcut=no", "--autostart=yes", "--automatic-updates=no", "--minimize-to-tray=yes", "--file-types=none"]));
        Assert.Equal(new InstallChoices(OwnFiles: true), InstallChoices.Parse(["--update", "--file-types=.matpixel", "--start"]));
        Assert.Equal(new InstallChoices(OwnFiles: true), InstallChoices.Parse(["--file-types=default"]));
        // The start at sign-in and the name of a file are no options.
        Assert.Equal(new InstallChoices(), InstallChoices.Parse(["--autostart", @"C:\a=b.png"]));
        foreach (var wrong in new[] { "--autostart=maybe", "--colour=red", "--file-types=.png" }) Assert.Throws<FormatException>(() => InstallChoices.Parse([wrong]));
    }

    [Fact]
    public async Task The_start_at_sign_in()
    {
        await using var app = new TestApp();
        var key = @"Software\MatPixelTest\" + Guid.NewGuid().ToString("N");
        var autostart = new Autostart(OperatingSystem.IsWindows() ? key : app.Folder("agents"));
        try
        {
            Assert.False(autostart.IsOn);
            autostart.Set(true, "/Programme/Mat & Pixel");
            Assert.True(autostart.IsOn);
            if (!OperatingSystem.IsWindows()) Assert.Contains("<string>/Programme/Mat &amp; Pixel</string><string>--autostart</string>", File.ReadAllText(Path.Combine(app.Folder("agents"), "info.schmoldt.matpixel.desktop.plist")));
            autostart.Set(false, "");
            autostart.Set(false, "");
            Assert.False(autostart.IsOn);
        }
        finally { if (OperatingSystem.IsWindows()) Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false); }
    }

    /// <summary>What MatLauncher passes on after it has installed MatPixel on a Mac or under Linux ("--configure").</summary>
    [Fact]
    public async Task The_choices_without_a_setup()
    {
        await using var app = new TestApp();
        var key = @"Software\MatPixelTest\" + Guid.NewGuid().ToString("N");
        var autostart = new Autostart(OperatingSystem.IsWindows() ? key : app.Folder("agents"));
        var settings = new JsonFile<AppSettings>(app.Core.Paths.SettingsFile);
        void Configure(params string[] options) => InstallChoices.Parse(["--configure", .. options]).Apply(autostart, "/opt/MatPixel/MatPixel", settings);
        try
        {
            Configure("--autostart=yes", "--automatic-updates=no", "--minimize-to-tray=yes", "--file-types=default");
            Assert.True(autostart.IsOn);
            Assert.Equal((false, true), (settings.Read().UpdatesItself, settings.Read().MinimizesToTray));
            // What is not said stays.
            Configure("--autostart=no");
            Assert.False(autostart.IsOn);
            Assert.Equal((false, true), (settings.Read().UpdatesItself, settings.Read().MinimizesToTray));
        }
        finally { if (OperatingSystem.IsWindows()) Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false); }
    }

    [Fact]
    public async Task Install_update_and_remove_on_Windows()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var app = new TestApp();
        var root = @"Software\MatPixelTest\" + Guid.NewGuid().ToString("N");
        string? Value(string key, string name = "")
        {
            using var opened = Registry.CurrentUser.OpenSubKey($@"{root}\{key}");
            return opened?.GetValue(name)?.ToString();
        }
        try
        {
            // Somebody else opens the pictures here.
            using (var png = Registry.CurrentUser.CreateSubKey($@"{root}\classes\.png")) png.SetValue("", "Other.Program");
            var places = new InstallPlaces(app.Folder("Programme"), app.Folder("Start"), app.Folder("Desktop"), root + @"\uninstall", new Autostart(root + @"\run"), new FileAssociations(root + @"\classes"));
            var settings = new JsonFile<AppSettings>(app.Core.Paths.SettingsFile);
            var installation = new Installation(places, "0.1.1", () => false);
            var setup = app.Put("MatPixelSetup.exe", [1]);
            installation.Install(setup, new InstallChoices(MinimizeToTray: true), settings, _ => { });
            Assert.Equal("0.1.1", installation.InstalledVersion);
            Assert.True(File.Exists(Path.Combine(app.Folder("Start"), "MatPixel.lnk")) && File.Exists(Path.Combine(app.Folder("Desktop"), "MatPixel.lnk")));
            Assert.Equal((true, true, false), (settings.Read().MinimizesToTray, settings.Read().UpdatesItself, places.Autostart.IsOn));
            Assert.Equal("MatPixel.matpixel", Value(@"classes\.matpixel"));
            Assert.Equal($"\"{installation.Executable}\" \"%1\"", Value(@"classes\MatPixel.matpixel\shell\open\command"));
            Assert.Equal("Other.Program", Value(@"classes\.png"));
            foreach (var ending in PictureTypes.Others)
            {
                using var openWith = Registry.CurrentUser.OpenSubKey($@"{root}\classes\{ending}\OpenWithProgids");
                Assert.Contains("MatPixel.Picture", openWith!.GetValueNames());
                Assert.Equal(ending == ".png" ? "Other.Program" : null, Value($@"classes\{ending}"));
            }

            // An update keeps what somebody has changed since.
            File.Delete(Path.Combine(app.Folder("Desktop"), "MatPixel.lnk"));
            places.Files.Set(installation.Executable, isOwn: false);
            settings.Update(item => item with { UpdatesItself = false });
            new Installation(places, "0.1.2", () => false).Install(app.Put("MatPixelSetup.exe", [2]), new InstallChoices(), settings, _ => { });
            Assert.Equal(("0.1.2", 2), (installation.InstalledVersion, File.ReadAllBytes(installation.Executable)[0]));
            Assert.False(File.Exists(Path.Combine(app.Folder("Desktop"), "MatPixel.lnk")));
            Assert.False(places.Files.IsOn);
            Assert.False(settings.Read().UpdatesItself);
            installation.Apply(new InstallChoices(DesktopShortcut: true, Autostart: true, OwnFiles: true), settings);
            Assert.True(File.Exists(Path.Combine(app.Folder("Desktop"), "MatPixel.lnk")) && places.Files.IsOn && places.Autostart.IsOn);

            installation.Remove(null, _ => { });
            Assert.Null(installation.InstalledVersion);
            Assert.False(Directory.Exists(app.Folder("Programme")) || File.Exists(Path.Combine(app.Folder("Start"), "MatPixel.lnk")) || places.Autostart.IsOn);
            Assert.True(File.Exists(app.Core.Paths.SettingsFile));
            Assert.Null(Value(@"classes\.matpixel"));
            Assert.Null(Value(@"classes\MatPixel.Picture"));
            Assert.Equal("Other.Program", Value(@"classes\.png"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); }
    }
}
