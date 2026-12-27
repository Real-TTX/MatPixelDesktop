using System.Runtime.InteropServices;

namespace MatPixelDesktop.Browser;

/// <summary>The few calls into macOS that Avalonia does not offer.</summary>
internal static class ObjectiveC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";

    [StructLayout(LayoutKind.Sequential)]
    public readonly record struct Rectangle(double X, double Y, double Width, double Height);

    public static void Load(string framework) => NativeLibrary.Load(framework);

    public static IntPtr Text(string text)
    {
        var pointer = Marshal.StringToCoTaskMemUTF8(text);
        try { return Send(Class("NSString"), Selector("stringWithUTF8String:"), pointer); }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    public static string? Words(IntPtr text) => text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(text, Selector("UTF8String")));

    public static unsafe IntPtr Data(byte[] content)
    {
        fixed (byte* bytes = content) return Send(Class("NSData"), Selector("dataWithBytes:length:"), (IntPtr)bytes, (nuint)content.Length);
    }

    public static byte[]? Bytes(IntPtr data)
    {
        if (data == IntPtr.Zero) return null;
        var content = new byte[(int)Send(data, Selector("length"))];
        if (content.Length > 0) Marshal.Copy(Send(data, Selector("bytes")), content, 0, content.Length);
        return content;
    }

    public static bool Knows(IntPtr thing, string selector) => SendBool(thing, Selector("respondsToSelector:"), Selector(selector));

    [DllImport(Library, EntryPoint = "objc_getClass")] public static extern IntPtr Class(string name);
    [DllImport(Library, EntryPoint = "sel_registerName")] public static extern IntPtr Selector(string name);
    [DllImport(Library, EntryPoint = "objc_allocateClassPair")] public static extern IntPtr NewClass(IntPtr parent, string name, nuint extra);
    [DllImport(Library, EntryPoint = "objc_registerClassPair")] public static extern void Register(IntPtr type);
    [DllImport(Library, EntryPoint = "class_addMethod")][return: MarshalAs(UnmanagedType.I1)] public static extern bool AddMethod(IntPtr type, IntPtr selector, IntPtr method, string types);
    [DllImport(Library, EntryPoint = "class_getMethodImplementation")] public static extern IntPtr Method(IntPtr type, IntPtr selector);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern float SendFloat(IntPtr receiver, IntPtr selector);
    [DllImport(Library, EntryPoint = "objc_autoreleasePoolPush")] public static extern IntPtr PushPool();
    [DllImport(Library, EntryPoint = "objc_autoreleasePoolPop")] public static extern void PopPool(IntPtr pool);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr bytes, nuint length);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector, Rectangle frame);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector, Rectangle frame, IntPtr argument);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern void SendVoid(IntPtr receiver, IntPtr selector, IntPtr observer, IntPtr action, IntPtr name, IntPtr sender);
    [DllImport(Library, EntryPoint = "objc_msgSend")] public static extern void SendVoid(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool argument);
    [DllImport(Library, EntryPoint = "objc_msgSend")][return: MarshalAs(UnmanagedType.I1)] public static extern bool SendBool(IntPtr receiver, IntPtr selector);
    [DllImport(Library, EntryPoint = "objc_msgSend")][return: MarshalAs(UnmanagedType.I1)] public static extern bool SendBool(IntPtr receiver, IntPtr selector, IntPtr argument);
    [DllImport(Library, EntryPoint = "objc_msgSend")][return: MarshalAs(UnmanagedType.I1)] public static extern bool SendBool(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);
    [DllImport(Library, EntryPoint = "objc_msgSend")][return: MarshalAs(UnmanagedType.I1)] public static extern bool SendBool(IntPtr receiver, IntPtr selector, IntPtr action, IntPtr target, IntPtr sender);
}
