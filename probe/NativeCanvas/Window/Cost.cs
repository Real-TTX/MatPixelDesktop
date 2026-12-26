using System.Diagnostics;

namespace NativeCanvas.Window;

internal static class Cost
{
    public static async Task<string> OfAsync(ProbeWindow window, Side side, bool isEmpty)
    {
        using var self = Process.GetCurrentProcess();
        await window.Shown;
        var first = new TaskCompletionSource();
        if (side != Side.Web)
        {
            if (window.Easel.FrameMs > 0) first.TrySetResult();
            window.Easel.Drawn += () => first.TrySetResult();
            await first.Task;
        }
        var ready = (DateTime.Now - self.StartTime).TotalSeconds;
        if (isEmpty) return $"{side}: ready after {ready:0.00} s";
        // The same picture on both sides: 24 megapixels, four full layers.
        if (side == Side.Web) await window.Web!.SpeedAsync(4, frames: 30);
        else window.Easel.Show(NativeCanvas.Core.Document.Noise(6000, 4000, 4, "normal", "multiply", "overlay", "softLight"));
        await Task.Delay(4000);
        self.Refresh();
        var mine = self.PrivateMemorySize64;
        var browser = 0L;
        // Only the browser of this program: it is started by it, and its helpers by it.
        if (OperatingSystem.IsWindows() && side == Side.Web)
            foreach (var process in Process.GetProcessesByName("msedgewebview2"))
                using (process)
                    try { if (process.StartTime >= self.StartTime) browser += process.PrivateMemorySize64; }
                    catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return $"{side}: ready after {ready:0.00} s, memory {mine >> 20} MB + browser {browser >> 20} MB";
    }
}
