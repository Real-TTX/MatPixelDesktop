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
    // NativeCanvas web-speed [layers …]     the same for the page in the browser of the system
    // NativeCanvas latency (direct|control|web)-(mouse|pen|pressure) …   from the hand to the screen, in a window (Windows); a pen moves the pointer of the person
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
            case "web-speed":
                ProbeApp.Work = async window =>
                {
                    await window.ShowAsync(Side.Web);
                    foreach (var layers in args.Skip(1)) Console.WriteLine(await window.Web!.SpeedAsync(int.Parse(layers)));
                };
                return ProbeApp.Run(args);
            case "pixels":
                using (var card = Offscreen.Start()) Measure.Pixels(new Gl(card.Find), args[1]);
                return 0;
            case "latency" when OperatingSystem.IsWindows():
                ProbeApp.Work = async window =>
                {
                    // direct-mouse, control-pen, web-pressure …
                    foreach (var what in args.Skip(1).Select(name => name.Split((char)45)))
                    {
                        var side = Enum.Parse<Side>(what[0], ignoreCase: true);
                        Console.WriteLine(what[1] == "pressure" ? await Latency.PressureAsync(window, side) : (await Latency.RunAsync(window, side, what[1] == "pen")).ToString());
                    }
                };
                return ProbeApp.Run(args);
            default:
                return ProbeApp.Run(args);
        }
    }
}
