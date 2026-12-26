using System.Text.Encodings.Web;
using System.Text.Json;
using NativeCanvas.Core;
using NativeCanvas.Window;

namespace NativeCanvas;

internal static class Program
{
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // NativeCanvas                          the window, to try it with a mouse or a pen
    // NativeCanvas speed [layers …]         how long a frame takes with 24 megapixels, without a window
    // NativeCanvas latency [native-mouse|web-mouse|native-pen|web-pen|native-pressure|web-pressure …]   from the hand to the screen, in a window (Windows); a pen moves the pointer of the person
    // NativeCanvas pixels <folder>          pictures to compare with the web editor (web/pixels.mjs)
    [STAThread]
    public static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "speed":
                using (var card = Offscreen.Start())
                    foreach (var layers in args.Skip(1).Select(int.Parse).DefaultIfEmpty(4)) Console.WriteLine(JsonSerializer.Serialize(Measure.Speed(new Gl(card.Find), layers), Readable));
                return 0;
            case "pixels":
                using (var card = Offscreen.Start()) Measure.Pixels(new Gl(card.Find), args[1]);
                return 0;
            case "latency" when OperatingSystem.IsWindows():
                ProbeApp.Work = async window =>
                {
                    foreach (var what in args.Skip(1).DefaultIfEmpty("native-mouse"))
                        if (what.EndsWith("-pressure", StringComparison.Ordinal)) Console.WriteLine(await Latency.PressureAsync(window, what.StartsWith("web", StringComparison.Ordinal)));
                        else Console.WriteLine(await Latency.RunAsync(window, what.StartsWith("web", StringComparison.Ordinal), what.EndsWith("-pen", StringComparison.Ordinal)));
                };
                return ProbeApp.Run(args);
            default:
                return ProbeApp.Run(args);
        }
    }
}
