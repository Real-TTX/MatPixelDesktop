#if WINDOWS
using System.ComponentModel;
using System.Runtime.InteropServices;
using MatPixelDesktop.Core.Imaging;

namespace MatPixelDesktop.Platform;

/// <summary>Pictures on the clipboard of Windows: as a PNG, as a bitmap (CF_DIB) and as a copied file.</summary>
internal static partial class WindowsClipboard
{
    private const uint Bitmap = 8, Files = 15, BitmapV5 = 17, Moveable = 2;
    private static readonly uint Png = RegisterClipboardFormat("PNG");

    public static bool HasPicture => IsClipboardFormatAvailable(Png) || IsClipboardFormatAvailable(Bitmap) || IsClipboardFormatAvailable(BitmapV5) || IsClipboardFormatAvailable(Files);

    /// <summary>On the thread of the window; what is left to do is done with the clipboard closed, on any other one.</summary>
    /// <returns>Null when there is no picture.</returns>
    public static Func<Task<byte[]?>>? Read(IntPtr window)
    {
        if (!HasPicture) return null;
        Open(window);
        try
        {
            if (Copy(Png) is { } png) return () => Task.FromResult<byte[]?>(png);
            // The better one first: a program that only has the old one lets Windows make the other.
            if ((Copy(BitmapV5) ?? Copy(Bitmap)) is { } dib) return () => Task.Run(() => Dib.ToPng(dib));
            return FirstFile() is { } file ? () => FileClipboard.ReadAsync(file) : null;
        }
        finally { CloseClipboard(); }
    }

    public static void Write(IntPtr window, byte[] png, byte[]? dib)
    {
        Open(window);
        try
        {
            if (!EmptyClipboard()) throw new Win32Exception();
            Put(Png, png);
            if (dib is not null) Put(Bitmap, dib);
        }
        finally { CloseClipboard(); }
    }

    /// <summary>One program at a time: another one has it for a moment.</summary>
    private static void Open(IntPtr window)
    {
        for (var attempt = 1; !OpenClipboard(window); attempt++)
        {
            if (attempt == 15) throw new IOException("The clipboard is in use.", new Win32Exception());
            Thread.Sleep(20);
        }
    }

    private static byte[]? Copy(uint format)
    {
        if (!IsClipboardFormatAvailable(format) || GetClipboardData(format) is var handle && handle == IntPtr.Zero) return null;
        var memory = GlobalLock(handle);
        if (memory == IntPtr.Zero) return null;
        try
        {
            var content = new byte[(int)GlobalSize(handle)];
            Marshal.Copy(memory, content, 0, content.Length);
            return content.Length > 0 ? content : null;
        }
        finally { GlobalUnlock(handle); }
    }

    private static void Put(uint format, byte[] content)
    {
        var handle = GlobalAlloc(Moveable, (nuint)content.Length);
        if (handle == IntPtr.Zero) throw new OutOfMemoryException();
        Marshal.Copy(content, 0, GlobalLock(handle), content.Length);
        GlobalUnlock(handle);
        // From here on it belongs to Windows, unless that did not work.
        if (SetClipboardData(format, handle) != IntPtr.Zero) return;
        var problem = new Win32Exception();
        GlobalFree(handle);
        throw problem;
    }

    private static unsafe string? FirstFile()
    {
        if (!IsClipboardFormatAvailable(Files) || GetClipboardData(Files) is var drop && drop == IntPtr.Zero) return null;
        var name = stackalloc char[1024];
        var length = DragQueryFile(drop, 0, name, 1024);
        return length > 0 && new string(name, 0, (int)length) is var file && PictureTypes.IsPicture(file) ? file : null;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint RegisterClipboardFormat(string name);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsClipboardFormatAvailable(uint format);
    [LibraryImport("user32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenClipboard(IntPtr window);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseClipboard();
    [LibraryImport("user32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool EmptyClipboard();
    [LibraryImport("user32.dll")] private static partial IntPtr GetClipboardData(uint format);
    [LibraryImport("user32.dll", SetLastError = true)] private static partial IntPtr SetClipboardData(uint format, IntPtr handle);
    [LibraryImport("kernel32.dll")] private static partial IntPtr GlobalAlloc(uint flags, nuint size);
    [LibraryImport("kernel32.dll")] private static partial IntPtr GlobalFree(IntPtr handle);
    [LibraryImport("kernel32.dll")] private static partial IntPtr GlobalLock(IntPtr handle);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GlobalUnlock(IntPtr handle);
    [LibraryImport("kernel32.dll")] private static partial nuint GlobalSize(IntPtr handle);
    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW")] private static unsafe partial uint DragQueryFile(IntPtr drop, uint index, char* name, uint size);
}
#endif
