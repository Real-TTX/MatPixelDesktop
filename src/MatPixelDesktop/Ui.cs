using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using MatDesktop;

namespace MatPixelDesktop;

/// <summary>What every page needs: pictures, texts for times, the few building blocks. The look is MatDesktop's.</summary>
internal static class Ui
{
    private static readonly Lazy<WindowIcon> Icon = new(() => new WindowIcon(Open("matpixel.ico")));
    private static readonly Lazy<Bitmap> Mark = new(() => new Bitmap(Open("logo-256.png")));

    public static WindowIcon AppIcon => Icon.Value;
    public static Bitmap Logo => Mark.Value;
    public static Stream Open(string asset) => AssetLoader.Open(new Uri("avares://MatPixelDesktop/Assets/" + asset));
    public static void Post(Action action) => Dispatcher.UIThread.Post(action);

    public static ControlTheme Theme(string key) => Application.Current!.TryGetResource(key, null, out var value) && value is ControlTheme theme
        ? theme : throw new InvalidOperationException($"The control theme {key} is missing.");

    /// <summary>Opens a page, a file or a folder with what the system has for it; replaced in tests.</summary>
    public static Action<string> OpenExternal { get; set; } = OpenAtSystem;

    private static void OpenAtSystem(string target) => Run(new ProcessStartInfo(target) { UseShellExecute = true });

    /// <summary>The Explorer or the Finder with this file chosen.</summary>
    public static void ShowInFolder(string file) => Run(OperatingSystem.IsLinux() ? new ProcessStartInfo("xdg-open", [Path.GetDirectoryName(file) ?? file]) : OperatingSystem.IsWindows() ? new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") : new ProcessStartInfo("/usr/bin/open", ["-R", file]));

    private static void Run(ProcessStartInfo start)
    {
        try { Process.Start(start)?.Dispose(); }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
    }

    /// <summary>How dates and times are written, set with the language.</summary>
    public static CultureInfo Formats { get; set; } = CultureInfo.CurrentCulture;

    /// <summary>As the system writes them while it has the language of the program, else as that language does: German on an English system is not "Heute, 1:48 AM".</summary>
    public static CultureInfo FormatsFor(string language, CultureInfo system) =>
        system.TwoLetterISOLanguageName == language ? system : CultureInfo.GetCultureInfo(language == MatLanguage.German ? "de-DE" : "en-GB");

    public static string When(DateTimeOffset value) => When(value, Formats);

    public static string When(DateTimeOffset value, CultureInfo formats)
    {
        var local = value.LocalDateTime;
        var time = local.ToString("t", formats);
        return (DateTime.Today - local.Date).Days switch
        {
            0 => T("Heute, ", "Today, ") + time,
            1 => T("Gestern, ", "Yesterday, ") + time,
            _ => local.ToString("d", formats) + ", " + time
        };
    }

    /// <summary>Not cut at its edges: the font of a Mac draws the dots of an Ö above its line.</summary>
    public static TextBlock Text(string text, string? theme = null, bool wraps = true)
    {
        var block = new TextBlock { Text = text, TextWrapping = wraps ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wraps ? TextTrimming.None : TextTrimming.CharacterEllipsis, ClipToBounds = false };
        return theme is null ? block : block.Themed(theme);
    }

    public static Button Button(string icon, string text, Action click, bool isPrimary = false, bool isDestructive = false)
    {
        var button = new Button { Content = new MatIconLabel(icon, text), VerticalAlignment = VerticalAlignment.Center };
        if (isPrimary) button.Theme = Theme("MatButton.Primary");
        else if (isDestructive) button.Theme = Theme("MatButton.Danger");
        return button.Named(text).On(click);
    }

    /// <summary>A switch of the settings without the words "on" and "off".</summary>
    public static ToggleSwitch Switch(bool isOn, Action<bool> changed)
    {
        var toggle = new ToggleSwitch { IsChecked = isOn, OnContent = "", OffContent = "" };
        toggle.IsCheckedChanged += (_, _) => changed(toggle.IsChecked == true);
        return toggle;
    }

    public static Button Link(string text, Action click) => new Button { Content = text, VerticalAlignment = VerticalAlignment.Center }.Themed("MatButton.Link").Named(text).On(click);

    /// <summary>A button that is only an icon; the words are its tooltip.</summary>
    public static Button IconButton(string icon, string text, Action? click = null)
    {
        var button = new Button { Content = new MatIcon { Icon = icon, Size = 16 }, VerticalAlignment = VerticalAlignment.Center }.Themed("MatButton.Icon").Named(text);
        ToolTip.SetTip(button, text);
        return click is null ? button : button.On(click);
    }

    public static T Named<T>(this T control, string name) where T : Control
    {
        AutomationProperties.SetName(control, name);
        return control;
    }

    private static Button On(this Button button, Action click)
    {
        button.Click += (_, _) => click();
        return button;
    }

    public static MenuItem MenuItem(string icon, string text, Action click)
    {
        var item = new MenuItem { Header = text, Icon = new MatIcon { Icon = icon, Size = 16 } };
        item.Click += (_, _) => click();
        return item;
    }

    public static Border Card(Control content, double padding = 18) => new Border { Child = content, Padding = new Thickness(padding) }.Themed("MatCard");

    /// <summary>"Mat" and, in the colour of the app, "Pixel".</summary>
    public static TextBlock WordMark()
    {
        var mark = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold }.Use(TextBlock.FontSizeProperty, "Mat.FontSizeXl");
        var second = new Run("Pixel");
        second.Bind(TextElement.ForegroundProperty, mark.GetResourceObservable("Mat.AccentText"));
        mark.Inlines = [new Run("Mat"), second];
        return mark;
    }
}
