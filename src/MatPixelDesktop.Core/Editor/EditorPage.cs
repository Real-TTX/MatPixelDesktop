using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatPixelDesktop.Core.Storage;

namespace MatPixelDesktop.Core.Editor;

/// <summary>What the page is told about this program (docs/HOST.md of MatPixel).</summary>
/// <param name="Native">The parts of the window this program draws itself: the page leaves them out.</param>
public sealed record HostInfo(string Name, string Os, IReadOnlyList<string> Reads, IReadOnlyList<string> Writes, IReadOnlyList<string> Native)
{
    public static string System { get; } = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux";
}

/// <summary>
/// The page of the editor, made of MatPixel's own source (<c>Editor.cshtml</c> in <c>_LayoutEditor.cshtml</c>) without its server. Only the few expressions these two use are known here;
/// another one is an error, so a change there shows in the tests of this program and not on the screen of a person. Left out: the service worker, the manifest and the token of the server.
/// </summary>
public static partial class EditorPage
{
    private const string Page = "Pages/Editor.cshtml", Layout = "Pages/Shared/_LayoutEditor.cshtml", ClientTexts = "Localization/ClientTexts.cs", Headers = "Infrastructure.cs", Texts = "Resources/Texts/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly JsonDocumentOptions Relaxed = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <param name="theme">"light", "dark" or null for the one of the system.</param>
    public static string Make(WebContent web, string version, HostInfo host, string? theme, string language)
    {
        var texts = ReadTexts(web, language);
        var (body, scripts) = Split(Comment().Replace(web.Source(Page), ""));
        var layout = Comment().Replace(web.Source(Layout), "");
        layout = layout[layout.IndexOf("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)..];
        layout = Unwanted().Replace(layout, "");
        return Linked(web, Fill(layout));

        string Fill(string source) => Expression().Replace(source, match => match.Groups["name"].Value switch
        {
            "" when match.Groups["text"] is { Success: true } key => WebUtility.HtmlEncode(texts.GetValueOrDefault(key.Value) ?? throw new InvalidDataException($"The text {key.Value} is missing in MatPixel.")),
            "" when match.Groups["preset"] is { Success: true } preset => preset.Value,
            "Ui.AppName" or "title" => host.Name,
            "Ui.AppId" => "matpixel",
            "themeAttr" => theme is "light" or "dark" ? $" data-theme=\"{theme}\"" : "",
            "Toolkit.Sprite" => web.Source("wwwroot/matui/matui-icons.svg") + web.Source("wwwroot/img/app-icons.svg"),
            "Model.ConfigJson" => JsonSerializer.Serialize(new { version, user = (object?)null, host }, Json),
            "ClientTexts.RootAttributes" => RootAttributes(web, texts, language),
            // "<" becomes < by the serializer, so the block cannot close itself.
            "ClientTexts.Script" => $"<script type=\"application/json\" id=\"mp-texts\">{JsonSerializer.Serialize(texts.Where(text => text.Key.StartsWith("Js.", StringComparison.Ordinal)).ToDictionary())}</script>",
            "RenderBody" => Fill(body),
            "RenderSectionAsync" => Fill(scripts),
            _ => throw new InvalidDataException($"The page of MatPixel uses something this program does not know: {match.Value}")
        });
    }

    /// <summary>The rules for the browser that MatPixel's server sends.</summary>
    public static string Policy(WebContent web)
    {
        var parts = PolicyText().Match(web.Source(Headers)).Groups["part"].Captures.Select(part => part.Value).ToList();
        return parts.Count > 0 ? string.Concat(parts) : throw new InvalidDataException("The security policy is missing in MatPixel.");
    }

    /// <summary>The page itself and what it puts below its scripts.</summary>
    private static (string Body, string Scripts) Split(string page)
    {
        page = Directive().Replace(page, "");
        var start = CodeBlock().Match(page);
        if (start.Success) page = page.Remove(start.Index, start.Length);
        var section = Section().Match(page);
        return section.Success ? (page.Remove(section.Index, section.Length), section.Groups["content"].Value) : (page, "");
    }

    private static Dictionary<string, string> ReadTexts(WebContent web, string language)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in web.Below(Texts).Where(name => name.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var file = JsonDocument.Parse(web.Source(name), Relaxed);
            foreach (var text in file.RootElement.EnumerateObject())
                texts[text.Name] = (text.Value.TryGetProperty(language, out var own) ? own : text.Value.GetProperty("en")).GetString()!;
        }
        return texts;
    }

    private static string RootAttributes(WebContent web, Dictionary<string, string> texts, string language)
    {
        var html = new StringBuilder($"lang=\"{language}\"");
        foreach (Match attribute in Attribute().Matches(web.Source(ClientTexts)))
            html.Append(' ').Append(attribute.Groups["name"].Value).Append("=\"").Append(WebUtility.HtmlEncode(texts.GetValueOrDefault(attribute.Groups["key"].Value, ""))).Append('"');
        return html.ToString();
    }

    /// <summary>"~/css/app.css" as an address, with the version of the file where the source asks for one.</summary>
    private static string Linked(WebContent web, string page) => Address().Replace(page, match =>
    {
        var name = match.Groups["file"].Value;
        return match.Groups["versioned"].Success ? $"\"/{name}?v={web.TagOf(name)}\"" : $"\"/{name}\"";
    });

    [GeneratedRegex(@"@\*.*?\*@", RegexOptions.Singleline)] private static partial Regex Comment();
    [GeneratedRegex(@"^@(page|model|using|inject)\b.*$", RegexOptions.Multiline)] private static partial Regex Directive();
    [GeneratedRegex(@"@\{.*?^\}", RegexOptions.Singleline | RegexOptions.Multiline)] private static partial Regex CodeBlock();
    [GeneratedRegex(@"@section\s+Scripts\s*\{(?<content>.*)^\}", RegexOptions.Singleline | RegexOptions.Multiline)] private static partial Regex Section();
    [GeneratedRegex(@"<form hidden data-page-token>.*?</form>|<link rel=""manifest""[^>]*>|<script src=""~/js/pwa\.js""[^>]*></script>", RegexOptions.Singleline)] private static partial Regex Unwanted();
    [GeneratedRegex(@"@(?:L\[""(?<text>[^""]+)""\]|\([^()""]*\?\?\s*""(?<preset>[^""]*)""\)|Html\.Raw\((?<name>[\w.]+)\)|await\s+(?<name>\w+)\([^)]*\)|(?<name>[A-Za-z_][\w.]*)(?:\(\))?)")] private static partial Regex Expression();
    [GeneratedRegex(@"\(""(?<name>data-[a-z-]+)"",\s*""(?<key>[\w.]+)""\)")] private static partial Regex Attribute();
    [GeneratedRegex(@"""~/(?<file>[^""]+)""(?<versioned>\s+asp-append-version=""true"")?")] private static partial Regex Address();
    [GeneratedRegex(@"\bPolicy\s*=\s*(?:""(?<part>[^""]*)""\s*\+?\s*)+;")] private static partial Regex PolicyText();
}
