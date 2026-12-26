#if !WINDOWS
using MatPixelDesktop.Core.Imaging;
using static MatPixelDesktop.Browser.ObjectiveC;

namespace MatPixelDesktop.Platform;

/// <summary>Pictures on the clipboard of macOS: as a PNG, as a TIFF and as a copied file.</summary>
internal static class MacClipboard
{
    private const string Png = "public.png", Tiff = "public.tiff", File = "public.file-url";

    private static IntPtr Board => Send(Class("NSPasteboard"), Selector("generalPasteboard"));

    public static bool HasPicture
    {
        get
        {
            var types = Send(Board, Selector("types"));
            return types != IntPtr.Zero && new[] { File, Png, Tiff }.Any(type => SendBool(types, Selector("containsObject:"), Text(type)));
        }
    }

    /// <returns>Null when there is no picture.</returns>
    public static Func<Task<byte[]?>>? Read()
    {
        // With a copied file the Finder also gives the picture of its icon.
        if (Words(Send(Board, Selector("stringForType:"), Text(File))) is { Length: > 0 } link)
        {
            var url = Send(Class("NSURL"), Selector("URLWithString:"), Text(link));
            if (url != IntPtr.Zero && Words(Send(url, Selector("path"))) is { } path && PictureTypes.IsPicture(path)) return () => FileClipboard.ReadAsync(path);
        }
        if (Bytes(Send(Board, Selector("dataForType:"), Text(Png))) is { Length: > 0 } png) return () => Task.FromResult<byte[]?>(png);
        if (Bytes(Send(Board, Selector("dataForType:"), Text(Tiff))) is { Length: > 0 } tiff) return async () => await Pictures.ToPngAsync(tiff, default);
        return null;
    }

    public static void Write(byte[] png)
    {
        var data = Data(png);
        Send(Board, Selector("clearContents"));
        SendBool(Board, Selector("setData:forType:"), data, Text(Png));
        // For the programs that ask for nothing else.
        var bitmap = Send(Class("NSBitmapImageRep"), Selector("imageRepWithData:"), data);
        if (bitmap != IntPtr.Zero && Send(bitmap, Selector("TIFFRepresentation")) is var tiff && tiff != IntPtr.Zero) SendBool(Board, Selector("setData:forType:"), tiff, Text(Tiff));
    }
}
#endif
