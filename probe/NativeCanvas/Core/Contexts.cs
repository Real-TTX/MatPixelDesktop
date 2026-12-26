using System.Runtime.InteropServices;

namespace NativeCanvas.Core;

/// <summary>A graphics card without a window: for the measurements. In the window the context comes from Avalonia.</summary>
public abstract class Offscreen : IDisposable
{
    public abstract nint Find(string name);
    public abstract void Dispose();

    public static Offscreen Start() => OperatingSystem.IsWindows() ? new Angle() : OperatingSystem.IsMacOS() ? new Cgl() : throw new PlatformNotSupportedException();

    /// <summary>ANGLE on Direct3D 11: the same layer Avalonia and WebView2 draw through.</summary>
    private sealed unsafe class Angle : Offscreen
    {
        private const string Library = "av_libglesv2.dll";
        private readonly nint _display, _context, _surface;

        [DllImport(Library, CharSet = CharSet.Ansi)] private static extern nint EGL_GetProcAddress(string name);

        private static nint Need(string name) => EGL_GetProcAddress(name) is var at && at != 0 ? at : throw new InvalidOperationException(name);

        public Angle()
        {
            int* platform = stackalloc int[] { 0x3203, 0x3208, 0x3038 };
            _display = ((delegate* unmanaged<int, nint, int*, nint>)Need("eglGetPlatformDisplayEXT"))(0x3202, 0, platform);
            int major, minor, found;
            if (((delegate* unmanaged<nint, int*, int*, int>)Need("eglInitialize"))(_display, &major, &minor) == 0) throw new InvalidOperationException("eglInitialize");
            int* wanted = stackalloc int[] { 0x3024, 8, 0x3023, 8, 0x3022, 8, 0x3021, 8, 0x3033, 1, 0x3040, 0x40, 0x3038 };
            nint config;
            ((delegate* unmanaged<nint, int*, nint*, int, int*, int>)Need("eglChooseConfig"))(_display, wanted, &config, 1, &found);
            int* version = stackalloc int[] { 0x3098, 3, 0x3038 };
            _context = ((delegate* unmanaged<nint, nint, nint, int*, nint>)Need("eglCreateContext"))(_display, config, 0, version);
            int* size = stackalloc int[] { 0x3057, 16, 0x3056, 16, 0x3038 };
            _surface = ((delegate* unmanaged<nint, nint, int*, nint>)Need("eglCreatePbufferSurface"))(_display, config, size);
            if (_context == 0 || ((delegate* unmanaged<nint, nint, nint, nint, int>)Need("eglMakeCurrent"))(_display, _surface, _surface, _context) == 0) throw new InvalidOperationException("eglMakeCurrent");
        }

        public override nint Find(string name) => EGL_GetProcAddress(name);
        public override void Dispose() => ((delegate* unmanaged<nint, int>)Need("eglTerminate"))(_display);
    }

    /// <summary>OpenGL 4.1 of macOS, which Apple draws with Metal.</summary>
    private sealed unsafe class Cgl : Offscreen
    {
        private const string Library = "/System/Library/Frameworks/OpenGL.framework/OpenGL";
        private readonly nint _library = NativeLibrary.Load(Library), _context;

        [DllImport(Library)] private static extern int CGLChoosePixelFormat(int* wanted, nint* format, int* count);
        [DllImport(Library)] private static extern int CGLCreateContext(nint format, nint share, nint* context);
        [DllImport(Library)] private static extern int CGLSetCurrentContext(nint context);
        [DllImport(Library)] private static extern int CGLDestroyContext(nint context);

        public Cgl()
        {
            int* wanted = stackalloc int[] { 99, 0x4100, 73, 8, 24, 0 };
            nint format, context;
            int count;
            if (CGLChoosePixelFormat(wanted, &format, &count) is not 0 and var a || format == 0) throw new InvalidOperationException("CGLChoosePixelFormat");
            if (CGLCreateContext(format, 0, &context) != 0) throw new InvalidOperationException("CGLCreateContext");
            CGLSetCurrentContext(_context = context);
        }

        public override nint Find(string name) => NativeLibrary.TryGetExport(_library, name, out var at) ? at : 0;
        public override void Dispose() { CGLSetCurrentContext(0); CGLDestroyContext(_context); }
    }
}
