using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SkiaSharp;

namespace NativeCanvas.Window;

/// <summary>A picture of the own window, also while nobody looks at the screen.</summary>
internal static class Photo
{
    public static void Save(nint window, string file)
    {
        if (OperatingSystem.IsWindows()) SaveOnWindows(window, file);
        else if (OperatingSystem.IsMacOS()) MacEye.Save(window, file);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box box);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint thing);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint thing);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, int[] info, uint usage, out nint bits, nint section, uint offset);

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int what);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dc, int x, int y, int w, int h, nint from, int fx, int fy, uint how);

    /// <summary>The whole screen, with the menus that lie above a window.</summary>
    [SupportedOSPlatform("windows")]
    public static void SaveScreen(string file) => Keep(GetSystemMetrics(0), GetSystemMetrics(1), file, (dc, w, h) => BitBlt(dc, 0, 0, w, h, GetDC(0), 0, 0, 0x40CC0020));

    [SupportedOSPlatform("windows")]
    private static void SaveOnWindows(nint window, string file)
    {
        GetWindowRect(window, out var box);
        Keep(box.Right - box.Left, box.Bottom - box.Top, file, (dc, _, _) => PrintWindow(window, dc, 2));
    }

    [SupportedOSPlatform("windows")]
    private static void Keep(int w, int h, string file, Action<nint, int, int> draw)
    {
        var dc = CreateCompatibleDC(0);
        var map = CreateDIBSection(dc, [40, w, -h, 1 | 32 << 16, 0, 0, 0, 0, 0, 0], 0, out var bits, 0, 0);
        SelectObject(dc, map);
        draw(dc, w, h);
        using (var picture = SKImage.FromPixelCopy(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque), bits, w * 4))
        using (var data = picture.Encode(SKEncodedImageFormat.Png, 90))
        using (var stream = File.Create(file)) data.SaveTo(stream);
        DeleteDC(dc);
        DeleteObject(map);
    }
}
