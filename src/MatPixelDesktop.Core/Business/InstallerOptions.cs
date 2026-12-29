using System.Reflection;
using System.Text.Json;
using MatPixelDesktop.Core.Infrastructure;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Core.Business;

/// <summary>An option of the setup: on or off for whoever chooses nothing.</summary>
public sealed record InstallerSwitch(bool Default);

public sealed record InstallerFileType(string Extension, string Name, bool Default);

/// <summary>installer.json: what the setup offers. The release puts the same file into the update manifest, where MatLauncher reads it and asks the same questions.</summary>
public sealed record InstallerConfig(InstallerSwitch DesktopShortcut, InstallerSwitch Autostart, InstallerSwitch AutomaticUpdates, InstallerSwitch MinimizeToTray, IReadOnlyList<InstallerFileType> FileTypes)
{
    public static InstallerConfig Offered { get; } = Read();

    private static InstallerConfig Read()
    {
        using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream("installer.json")!;
        return JsonSerializer.Deserialize<InstallerConfig>(file, JsonSerializerOptions.Web)!;
    }
}

/// <summary>What somebody has chosen; null leaves an installed MatPixel as it is and takes the default for a new one.</summary>
public sealed record InstallChoices(bool? DesktopShortcut = null, bool? Autostart = null, bool? AutomaticUpdates = null, bool? MinimizeToTray = null, bool? OwnFiles = null)
{
    public static InstallChoices Defaults { get; } = new(InstallerConfig.Offered.DesktopShortcut.Default, InstallerConfig.Offered.Autostart.Default, InstallerConfig.Offered.AutomaticUpdates.Default, InstallerConfig.Offered.MinimizeToTray.Default,
        InstallerConfig.Offered.FileTypes.Any(type => type.Default));

    public InstallChoices Over(InstallChoices other) => new(DesktopShortcut ?? other.DesktopShortcut, Autostart ?? other.Autostart, AutomaticUpdates ?? other.AutomaticUpdates, MinimizeToTray ?? other.MinimizeToTray, OwnFiles ?? other.OwnFiles);

    /// <summary>
    /// The options of a quiet setup, the same words in every program of the family: <c>--desktop-shortcut=yes|no</c>, <c>--autostart=…</c>, <c>--automatic-updates=…</c>,
    /// <c>--minimize-to-tray=…</c>, <c>--file-types=.matpixel|none|default</c>. A setup that nobody watches must not guess: a word it does not know is a <see cref="FormatException"/>.
    /// </summary>
    public static InstallChoices Parse(IEnumerable<string> arguments)
    {
        var choices = new InstallChoices();
        foreach (var argument in arguments)
        {
            if (!argument.StartsWith("--", StringComparison.Ordinal) || argument.IndexOf('=') is var at && at < 0) continue;
            var (name, value) = (argument[..at], argument[(at + 1)..].Trim().ToLowerInvariant());
            bool Switch() => value switch
            {
                "yes" or "true" or "1" => true,
                "no" or "false" or "0" => false,
                _ => throw new FormatException($"{name}: yes or no, not \"{value}\"")
            };
            choices = name switch
            {
                "--desktop-shortcut" => choices with { DesktopShortcut = Switch() },
                "--autostart" => choices with { Autostart = Switch() },
                "--automatic-updates" => choices with { AutomaticUpdates = Switch() },
                "--minimize-to-tray" => choices with { MinimizeToTray = Switch() },
                "--file-types" => choices with { OwnFiles = FileTypes(value) },
                _ => throw new FormatException($"{name} is not an option of MatPixel")
            };
        }
        return choices;
    }

    /// <summary>Makes the choices so that every system has; what is null stays as it is. Shortcuts and the files MatPixel opens belong to the setup of Windows.</summary>
    public void Apply(Autostart autostart, string program, JsonFile<AppSettings> settings)
    {
        if (Autostart is { } starts) autostart.Set(starts, program);
        if (AutomaticUpdates is not null || MinimizeToTray is not null)
            settings.Update(item => item with { UpdatesItself = AutomaticUpdates ?? item.UpdatesItself, MinimizesToTray = MinimizeToTray ?? item.MinimizesToTray });
    }

    private static bool FileTypes(string value)
    {
        if (value is "" or "none") return false;
        if (value == "default") return Defaults.OwnFiles == true;
        var offered = InstallerConfig.Offered.FileTypes.Select(type => type.Extension).ToList();
        var wrong = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(type => !offered.Contains("." + type.TrimStart('.')));
        return wrong is null ? true : throw new FormatException($"--file-types: {string.Join(", ", offered)}, not \"{wrong}\"");
    }
}
