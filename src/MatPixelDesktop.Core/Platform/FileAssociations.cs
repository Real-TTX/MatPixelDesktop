using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MatPixelDesktop.Core.Imaging;
using Microsoft.Win32;

namespace MatPixelDesktop.Core.Platform;

/// <summary>
/// The files MatPixel opens on Windows, for one user and without administrator rights. A ".matpixel" is its own; for every other picture MatPixel only stands in "Open with", and what opens
/// them with a double click stays as it is.
/// </summary>
/// <param name="classes">Where Windows keeps them; tests have a key of their own.</param>
[SupportedOSPlatform("windows")]
public sealed partial class FileAssociations(string classes = FileAssociations.OfTheUser)
{
    private const string OfTheUser = @"Software\Classes", Own = "MatPixel.matpixel", Other = "MatPixel.Picture", Program = @"Applications\MatPixel.exe";

    /// <summary>Whether a double click on a ".matpixel" opens MatPixel.</summary>
    public bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{classes}\{PictureTypes.Own}");
            return key?.GetValue("") as string == Own;
        }
    }

    /// <summary>"Open with" for every kind of picture; with <paramref name="isOwn"/> also the double click on a ".matpixel".</summary>
    public void Set(string program, bool isOwn)
    {
        Describe(Own, T("MatPixel-Bild", "MatPixel picture"), program);
        Describe(Other, T("Bild", "Picture"), program);
        Write($@"{Program}\shell\open\command", "", $"\"{program}\" \"%1\"");
        Write(Program, "FriendlyAppName", "MatPixel");
        foreach (var ending in PictureTypes.Others.Append(PictureTypes.Own))
        {
            Write($@"{Program}\SupportedTypes", ending, "");
            using var key = Registry.CurrentUser.CreateSubKey($@"{classes}\{ending}\OpenWithProgids");
            key.SetValue(ending == PictureTypes.Own ? Own : Other, Array.Empty<byte>(), RegistryValueKind.None);
        }
        if (isOwn) Write(PictureTypes.Own, "", Own);
        else TakeOwnAway();
        Tell();
    }

    public void Remove()
    {
        TakeOwnAway();
        foreach (var name in new[] { Own, Other, Program }) Registry.CurrentUser.DeleteSubKeyTree($@"{classes}\{name}", throwOnMissingSubKey: false);
        foreach (var ending in PictureTypes.Others.Append(PictureTypes.Own))
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{classes}\{ending}\OpenWithProgids", writable: true);
            key?.DeleteValue(Own, throwOnMissingValue: false);
            key?.DeleteValue(Other, throwOnMissingValue: false);
        }
        Tell();
    }

    /// <summary>Only when it still leads to MatPixel.</summary>
    private void TakeOwnAway()
    {
        if (!IsOn) return;
        using var key = Registry.CurrentUser.OpenSubKey($@"{classes}\{PictureTypes.Own}", writable: true);
        key?.DeleteValue("", throwOnMissingValue: false);
    }

    private void Describe(string kind, string name, string program)
    {
        Write(kind, "", name);
        Write($@"{kind}\DefaultIcon", "", $"\"{program}\",0");
        Write($@"{kind}\shell\open\command", "", $"\"{program}\" \"%1\"");
    }

    private void Write(string key, string name, string value)
    {
        using var opened = Registry.CurrentUser.CreateSubKey($@"{classes}\{key}");
        opened.SetValue(name, value);
    }

    /// <summary>The Explorer reads them again.</summary>
    private void Tell()
    {
        if (classes == OfTheUser) SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int what, uint flags, IntPtr first, IntPtr second);
}
