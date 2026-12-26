#if !WINDOWS
using System.Runtime.InteropServices;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Imaging;

/// <summary>HEIC and TIFF on a Mac, with the decoders of the system (ImageIO).</summary>
internal static partial class MacPictures
{
    private const string Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", Graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics",
        ImageIO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    private const uint Utf8 = 0x08000100, PremultipliedLast = 1;
    private const int NumberIsInt32 = 3, NumberIsDouble = 13;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Rectangle(double X, double Y, double Width, double Height);

    public static byte[] ToPng(byte[] content, int? longest)
    {
        // Everything made here is given back in the opposite order.
        var made = new Stack<IntPtr>();
        IntPtr Keep(IntPtr thing)
        {
            if (thing == IntPtr.Zero) throw new HostProblem(HostProblem.Unreadable);
            made.Push(thing);
            return thing;
        }
        try
        {
            var data = Keep(CFDataCreate(IntPtr.Zero, content, content.Length));
            var source = Keep(CGImageSourceCreateWithData(data, IntPtr.Zero));
            var main = CGImageSourceGetPrimaryImageIndex(source);
            var yes = Constant(Foundation, "kCFBooleanTrue");
            // "Thumbnail" is the only way to a picture that is already turned; as large as the picture itself unless a smaller one was asked for.
            var size = Keep(CFNumberCreate(IntPtr.Zero, NumberIsInt32, longest ?? Longest(source, main)));
            var options = Keep(Dictionary((Constant(ImageIO, "kCGImageSourceCreateThumbnailFromImageAlways"), yes), (Constant(ImageIO, "kCGImageSourceCreateThumbnailWithTransform"), yes), (Constant(ImageIO, "kCGImageSourceThumbnailMaxPixelSize"), size)));
            var image = Keep(CGImageSourceCreateThumbnailAtIndex(source, main, options));

            // Drawn once more: 8 bits a colour, in sRGB.
            var (width, height) = (CGImageGetWidth(image), CGImageGetHeight(image));
            var space = Keep(CGColorSpaceCreateWithName(Constant(Graphics, "kCGColorSpaceSRGB")));
            var canvas = Keep(CGBitmapContextCreate(IntPtr.Zero, width, height, 8, 0, space, PremultipliedLast));
            CGContextDrawImage(canvas, new Rectangle(0, 0, width, height), image);
            var drawn = Keep(CGBitmapContextCreateImage(canvas));

            var png = Keep(CFDataCreateMutable(IntPtr.Zero, 0));
            var target = Keep(CGImageDestinationCreateWithData(png, Keep(CFStringCreateWithCString(IntPtr.Zero, "public.png", Utf8)), 1, IntPtr.Zero));
            CGImageDestinationAddImage(target, drawn, IntPtr.Zero);
            if (!CGImageDestinationFinalize(target)) throw new HostProblem(HostProblem.Unreadable);
            var bytes = new byte[CFDataGetLength(png)];
            Marshal.Copy(CFDataGetBytePtr(png), bytes, 0, bytes.Length);
            return bytes;
        }
        finally { while (made.TryPop(out var thing)) CFRelease(thing); }
    }

    private static int Longest(IntPtr source, nint at)
    {
        var properties = CGImageSourceCopyPropertiesAtIndex(source, at, IntPtr.Zero);
        if (properties == IntPtr.Zero) throw new HostProblem(HostProblem.Unreadable);
        try
        {
            double Number(string key) => CFDictionaryGetValue(properties, Constant(ImageIO, key)) is var number && number != IntPtr.Zero && CFNumberGetValue(number, NumberIsDouble, out var value) ? value : 0;
            var longest = (int)Math.Max(Number("kCGImagePropertyPixelWidth"), Number("kCGImagePropertyPixelHeight"));
            return longest > 0 ? longest : throw new HostProblem(HostProblem.Unreadable);
        }
        finally { CFRelease(properties); }
    }

    private static IntPtr Dictionary(params (IntPtr Key, IntPtr Value)[] entries) => CFDictionaryCreate(IntPtr.Zero, [.. entries.Select(entry => entry.Key)], [.. entries.Select(entry => entry.Value)], entries.Length,
        NativeLibrary.GetExport(NativeLibrary.Load(Foundation), "kCFTypeDictionaryKeyCallBacks"), NativeLibrary.GetExport(NativeLibrary.Load(Foundation), "kCFTypeDictionaryValueCallBacks"));

    private static IntPtr Constant(string library, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(library), name));

    [LibraryImport(Foundation)] private static partial void CFRelease(IntPtr thing);
    [LibraryImport(Foundation)] private static partial IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);
    [LibraryImport(Foundation)] private static partial IntPtr CFDataCreateMutable(IntPtr allocator, nint capacity);
    [LibraryImport(Foundation)] private static partial nint CFDataGetLength(IntPtr data);
    [LibraryImport(Foundation)] private static partial IntPtr CFDataGetBytePtr(IntPtr data);
    [LibraryImport(Foundation, StringMarshalling = StringMarshalling.Utf8)] private static partial IntPtr CFStringCreateWithCString(IntPtr allocator, string text, uint encoding);
    [LibraryImport(Foundation)] private static partial IntPtr CFNumberCreate(IntPtr allocator, nint type, in int value);
    [LibraryImport(Foundation)][return: MarshalAs(UnmanagedType.I1)] private static partial bool CFNumberGetValue(IntPtr number, nint type, out double value);
    [LibraryImport(Foundation)] private static partial IntPtr CFDictionaryCreate(IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCalls, IntPtr valueCalls);
    [LibraryImport(Foundation)] private static partial IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);
    [LibraryImport(ImageIO)] private static partial IntPtr CGImageSourceCreateWithData(IntPtr data, IntPtr options);
    [LibraryImport(ImageIO)] private static partial nint CGImageSourceGetPrimaryImageIndex(IntPtr source);
    [LibraryImport(ImageIO)] private static partial IntPtr CGImageSourceCopyPropertiesAtIndex(IntPtr source, nint index, IntPtr options);
    [LibraryImport(ImageIO)] private static partial IntPtr CGImageSourceCreateThumbnailAtIndex(IntPtr source, nint index, IntPtr options);
    [LibraryImport(ImageIO)] private static partial IntPtr CGImageDestinationCreateWithData(IntPtr data, IntPtr type, nint count, IntPtr options);
    [LibraryImport(ImageIO)] private static partial void CGImageDestinationAddImage(IntPtr target, IntPtr image, IntPtr properties);
    [LibraryImport(ImageIO)][return: MarshalAs(UnmanagedType.I1)] private static partial bool CGImageDestinationFinalize(IntPtr target);
    [LibraryImport(Graphics)] private static partial nint CGImageGetWidth(IntPtr image);
    [LibraryImport(Graphics)] private static partial nint CGImageGetHeight(IntPtr image);
    [LibraryImport(Graphics)] private static partial IntPtr CGColorSpaceCreateWithName(IntPtr name);
    [LibraryImport(Graphics)] private static partial IntPtr CGBitmapContextCreate(IntPtr data, nint width, nint height, nint bits, nint rowBytes, IntPtr space, uint info);
    [LibraryImport(Graphics)] private static partial IntPtr CGBitmapContextCreateImage(IntPtr canvas);
    [LibraryImport(Graphics)] private static partial void CGContextDrawImage(IntPtr canvas, Rectangle place, IntPtr image);
}
#endif
