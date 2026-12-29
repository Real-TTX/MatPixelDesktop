using MatCloud.Contract;

namespace MatPixelDesktop.Core.Places;

/// <summary>What MatCloud calls this computer in the list of the devices.</summary>
internal static class CloudName
{
    public static string OfDevice => Environment.MachineName is { Length: > CloudContract.MaxDeviceNameLength } name ? name[..CloudContract.MaxDeviceNameLength] : Environment.MachineName;
    public static string OfPlatform => OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "Windows";
    public static string OfVersion => PlaceHttp.ProgramVersion;
}
