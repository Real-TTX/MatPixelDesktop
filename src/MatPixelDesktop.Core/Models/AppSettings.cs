namespace MatPixelDesktop.Core.Models;

/// <summary>What the person has set on this computer.</summary>
public sealed record AppSettings
{
    /// <summary>"de", "en" or empty for the language of the system.</summary>
    public string Language { get; init; } = "";
    /// <summary>"light", "dark" or "system"; the editor gets it from here.</summary>
    public string Theme { get; init; } = "system";
    public bool UpdatesItself { get; init; } = true;
    /// <summary>Closing the window leaves MatPixel in the tray (macOS: the menu bar).</summary>
    public bool MinimizesToTray { get; init; }
    public bool IsMenuFolded { get; init; }
    public WindowPlace? Window { get; init; }
    /// <summary>The column with colour and layers beside the picture.</summary>
    public double SideWidth { get; init; }
    /// <summary>The folders the start page shows, on this computer or on a NAS.</summary>
    public IReadOnlyList<string> Folders { get; init; } = [];
    /// <summary>Where the last file came from or went to: the dialogs begin there.</summary>
    public string LastFolder { get; init; } = "";
    /// <summary>The connection the dialogs of the editor showed last; empty for this computer.</summary>
    public string LastPlace { get; init; } = "";
    /// <summary>Where the editor answers on this computer, chosen at the first start. What the browser keeps of the open pictures belongs to this address.</summary>
    public int Port { get; init; }
}

/// <summary>Where the window was, in the words of MatDesktop.</summary>
public sealed record WindowPlace(int? X, int? Y, double Width, double Height, string Mode = "Normal");

/// <summary>What is open in the editor. Kept over a restart: then the editor comes back with its pictures instead of the start page.</summary>
public sealed record EditorState
{
    /// <summary>The picture in front.</summary>
    public string Name { get; init; } = "";
    public int Pictures { get; init; }
    public int Unsaved { get; init; }
    public bool IsBusy { get; init; }
}
