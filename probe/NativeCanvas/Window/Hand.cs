using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NativeCanvas.Window;

/// <summary>A hand for the measurements: a mouse that is posted to one window, or a pen the system believes in.</summary>
internal abstract class Hand : IDisposable
{
    public abstract void Hover(int x, int y);
    public abstract void Down(int x, int y, double pressure = 1);
    public abstract void Move(int x, int y, double pressure = 1);
    public abstract void Up(int x, int y);
    public virtual void Dispose() { }

    /// <summary>The messages of Windows go to the window itself: the pointer of the person stays where it is.</summary>
    [SupportedOSPlatform("windows")]
    internal sealed class Mouse(nint window) : Hand
    {
        [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint w, nint l);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window, ref Spot point);

        private void Send(uint message, int x, int y, nint held)
        {
            var point = new Spot { X = x, Y = y };
            ScreenToClient(window, ref point);
            PostMessageW(window, message, held, point.Y << 16 | point.X & 0xFFFF);
        }

        public override void Hover(int x, int y) => Send(0x200, x, y, 0);
        public override void Down(int x, int y, double pressure) => Send(0x201, x, y, 1);
        public override void Move(int x, int y, double pressure) => Send(0x200, x, y, 1);
        public override void Up(int x, int y) => Send(0x202, x, y, 0);
    }

    /// <summary>A pen of the system itself: it moves the pointer of the person, so only where nobody works (the CI).</summary>
    [SupportedOSPlatform("windows")]
    internal sealed unsafe class Pen : Hand
    {
        [StructLayout(LayoutKind.Explicit, Size = 152)]
        private struct Info
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public uint PointerType;
            [FieldOffset(12)] public uint Id;
            [FieldOffset(20)] public uint Flags;
            [FieldOffset(40)] public int X;
            [FieldOffset(44)] public int Y;
            [FieldOffset(108)] public uint Mask;
            [FieldOffset(112)] public uint Pressure;
            [FieldOffset(120)] public int TiltX;
            [FieldOffset(124)] public int TiltY;
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern nint CreateSyntheticPointerDevice(uint type, uint count, uint feedback);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool InjectSyntheticPointerInput(nint device, Info* info, uint count);
        [DllImport("user32.dll")] private static extern void DestroySyntheticPointerDevice(nint device);
        private readonly nint _device = CreateSyntheticPointerDevice(3, 1, 3);

        private void Send(uint flags, int x, int y, double pressure)
        {
            var info = new Info { Type = 3, PointerType = 3, Flags = flags, X = x, Y = y, Mask = 1 | 4 | 8, Pressure = (uint)Math.Round(pressure * 1024), TiltX = 30, TiltY = -20 };
            if (!InjectSyntheticPointerInput(_device, &info, 1)) throw new System.ComponentModel.Win32Exception();
        }

        public override void Hover(int x, int y) => Send(0x20002, x, y, 0);
        public override void Down(int x, int y, double pressure) => Send(0x10006, x, y, pressure);
        public override void Move(int x, int y, double pressure) => Send(0x20006, x, y, pressure);
        public override void Up(int x, int y) => Send(0x40002, x, y, 0);
        public override void Dispose() => DestroySyntheticPointerDevice(_device);
    }
}
