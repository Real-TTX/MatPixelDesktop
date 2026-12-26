using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NativeCanvas.Window;

/// <summary>Watches one pixel of the screen of Windows: what the desktop shows, whoever drew it. The time is the one of the composition, when the system tells it.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class ScreenEye : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FrameInfo { public long Present, Mouse; public uint Frames; public int Coalesced, Masked, X, Y, Visible; public uint Meta, Shape; }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDesc { public fixed char Name[32]; public int Left, Top, Right, Bottom, Attached, Rotation; public nint Monitor; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDesc { public uint W, H, Mips, Array, Format, Count, Quality, Usage, Bind, Cpu, Misc; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped { public byte* Data; public uint Row, Depth; }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(Guid* id, nint* factory);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint count, uint version, nint* device, int* level, nint* context);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);

    private readonly nint _device, _context, _copy, _look, _desktop;
    private readonly int _left, _top;

    public ScreenEye(int x, int y)
    {
        _desktop = GetDC(0);
        Guid factoryId = new("770aae78-f26f-4dba-a829-253c83d1b387"), outputId = new("00cddea8-939b-4b83-a340-a685226666cc");
        nint factory, adapter, output;
        if (CreateDXGIFactory1(&factoryId, &factory) != 0) return;
        for (uint a = 0; Call<uint, nint>(factory, 12, a, &adapter) == 0; a++)
            for (uint o = 0; Call<uint, nint>(adapter, 7, o, &output) == 0; o++)
            {
                OutputDesc desc;
                ((delegate* unmanaged<nint, OutputDesc*, int>)Slot(output, 7))(output, &desc);
                if (x < desc.Left || x >= desc.Right || y < desc.Top || y >= desc.Bottom) continue;
                nint device, context, better, copy;
                int level;
                if (D3D11CreateDevice(adapter, 0, 0, 0x20, 0, 0, 7, &device, &level, &context) != 0) continue;
                if (((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(output, 0))(output, &outputId, &better) != 0) continue;
                var code = ((delegate* unmanaged<nint, nint, nint*, int>)Slot(better, 22))(better, device, &copy);
                if (code != 0) { Problem = $"DuplicateOutput {code:x8}"; continue; }
                (_device, _context, _copy, _left, _top) = (device, context, copy, desc.Left, desc.Top);
                var small = new TextureDesc { W = 1, H = 1, Mips = 1, Array = 1, Format = 87, Count = 1, Usage = 3, Cpu = 0x20000 };
                nint look;
                if (((delegate* unmanaged<nint, TextureDesc*, nint, nint*, int>)Slot(device, 5))(device, &small, 0, &look) == 0) _look = look;
                return;
            }
        Problem ??= "no screen";
    }

    public string? Problem { get; }

    /// <summary>True when the system tells when a picture was shown.</summary>
    public bool IsExact => _look != 0;

    public string Name => IsExact ? "Desktop Duplication" : "GetPixel";

    private static nint Slot(nint self, int index) => (*(nint**)self)[index];
    private static int Call<TA, TB>(nint self, int index, TA a, TB* b) where TA : unmanaged where TB : unmanaged => ((delegate* unmanaged<nint, TA, TB*, int>)Slot(self, index))(self, a, b);
    private static void Release(nint self) { if (self != 0) ((delegate* unmanaged<nint, uint>)Slot(self, 2))(self); }

    /// <returns>The colour (0xRRGGBB) and when it was shown; null when nothing new came in time.</returns>
    public (int Colour, long Ticks)? Next(int x, int y, int timeout)
    {
        if (_look == 0)
        {
            var bgr = GetPixel(_desktop, x, y);
            return bgr == 0xFFFFFFFF ? null : ((int)((bgr & 0xFF) << 16 | bgr & 0xFF00 | bgr >> 16 & 0xFF), Stopwatch.GetTimestamp());
        }
        FrameInfo info;
        nint resource, texture;
        if (((delegate* unmanaged<nint, uint, FrameInfo*, nint*, int>)Slot(_copy, 8))(_copy, (uint)timeout, &info, &resource) != 0) return null;
        try
        {
            Guid textureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            if (info.Present == 0 || ((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(resource, 0))(resource, &textureId, &texture) != 0) return null;
            uint* box = stackalloc uint[] { (uint)(x - _left), (uint)(y - _top), 0, (uint)(x - _left + 1), (uint)(y - _top + 1), 1 };
            ((delegate* unmanaged<nint, nint, uint, uint, uint, uint, nint, uint, uint*, void>)Slot(_context, 46))(_context, _look, 0, 0, 0, 0, texture, 0, box);
            Release(texture);
            Mapped mapped;
            if (((delegate* unmanaged<nint, nint, uint, uint, uint, Mapped*, int>)Slot(_context, 14))(_context, _look, 0, 1, 0, &mapped) != 0) return null;
            var colour = mapped.Data[2] << 16 | mapped.Data[1] << 8 | mapped.Data[0];
            ((delegate* unmanaged<nint, nint, uint, void>)Slot(_context, 15))(_context, _look, 0);
            return (colour, info.Present);
        }
        finally
        {
            Release(resource);
            ((delegate* unmanaged<nint, int>)Slot(_copy, 14))(_copy);
        }
    }

    public void Dispose()
    {
        foreach (var one in (nint[])[_look, _copy, _context, _device]) Release(one);
    }
}
