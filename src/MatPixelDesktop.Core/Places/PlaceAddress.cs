using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using MatPixelDesktop.Core.Models;

namespace MatPixelDesktop.Core.Places;

/// <summary>The address of a server as a person types or pastes it. It is https; http only inside the person's own network, because the key of this computer goes with every request.</summary>
public static class PlaceAddress
{
    public const string MatCloud = "https://matcloud.info";

    /// <summary>"pixel.example.com" or a copied link of a picture: what counts is where the server is.</summary>
    /// <exception cref="ConnectException">With a sentence for the person.</exception>
    public static Uri Parse(string? typed)
    {
        var text = typed?.Trim() ?? "";
        if (text.Length == 0) throw new ConnectException(T("Gib die Adresse ein.", "Enter the address."));
        if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var uri) || uri.Host.Length == 0 || uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            throw new ConnectException(T("Das ist keine Adresse.", "That is not an address."));
        if (uri.Scheme == Uri.UriSchemeHttp && !IsOwnNetwork(uri)) throw new ConnectException(T("Diese Adresse braucht https.", "This address needs https."));
        return new Uri(uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped));
    }

    /// <summary>"pixel.example.com", with the port when it has one of its own; there is only one MatCloud.</summary>
    public static string NameOf(string kind, string address) => kind == ConnectionKind.Cloud ? "MatCloud" : new Uri(address).Authority;

    /// <summary>The same for the same server, on every computer.</summary>
    public static string IdOf(string kind, string address) => "p" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}|{address}")))[..14].ToLowerInvariant();

    internal static string TextOf(Uri address) => address.GetLeftPart(UriPartial.Authority);

    /// <summary>This computer and private networks: localhost, *.local, a name without a dot, the private and link-local ranges.</summary>
    private static bool IsOwnNetwork(Uri uri)
    {
        if (!IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address))
            return !uri.Host.Contains('.', StringComparison.Ordinal) || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6) return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        return address.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [169, 254, ..];
    }
}

/// <summary>Why a connection could not be made, as a sentence for the person.</summary>
public sealed class ConnectException(string message, Exception? inner = null) : Exception(message, inner);
