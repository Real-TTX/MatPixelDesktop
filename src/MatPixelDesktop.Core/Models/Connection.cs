namespace MatPixelDesktop.Core.Models;

/// <summary>The kinds of a connection, in the words of docs/HOST.md of MatPixel.</summary>
public static class ConnectionKind
{
    public const string Server = "server", Cloud = "cloud", Photo = "photo";
    /// <summary>What a person can connect, in the order they are offered.</summary>
    public static readonly IReadOnlyList<string> All = [Server, Cloud, Photo];
}

/// <summary>What MatPixel is connected to: a MatPixel server, MatCloud or a MatPhoto server.</summary>
/// <param name="Id">Made of the kind and the address: whoever connects the same server again finds its files again.</param>
/// <param name="Address">"https://pixel.example.com".</param>
public sealed record Connection(string Id, string Kind, string Address)
{
    /// <summary>The person there, as the server calls them.</summary>
    public string Account { get; init; } = "";
    /// <summary>The key of this computer as <see cref="MatDesktop.MatTokenStore"/> gives it back; never the key itself.</summary>
    public string Key { get; init; } = "";
    /// <summary>There is no key that is good: not on this computer yet, or taken back at the server.</summary>
    public bool NeedsSignIn { get; init; }
    /// <summary>What the server can do, as it said last.</summary>
    public IReadOnlyList<string> Can { get; init; } = [];
    public DateTimeOffset Changed { get; init; }
}

public sealed record ConnectionList
{
    public IReadOnlyList<Connection> Connections { get; init; } = [];
}
