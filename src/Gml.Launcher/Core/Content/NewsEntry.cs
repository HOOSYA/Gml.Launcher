using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Gml.Launcher.Core.Content;

/// <summary>One news item ready to be shown. <see cref="Link"/> is an http(s) address or null.</summary>
public sealed record NewsEntry(string Title, string Text, DateTimeOffset At, string? Link)
{
    public string Date => At.ToLocalTime().ToString("d MMMM yyyy", Assets.Resources.Resources.Culture);

    /// <summary>Null when there is nothing to read: such an item would be an empty card.</summary>
    public static NewsEntry? Create(string? title, string? content, DateTimeOffset at, string? link)
    {
        var name = Clean(title);
        var (blocks, found) = NewsMarkup.Read(content);

        var lines = blocks.Select(b => string.Concat(b.Runs.Select(r => r.Text))).ToList();

        // the posts of the site repeat their title as the first line
        if (lines.Count > 0 && string.Equals(Clean(lines[0]), name, StringComparison.OrdinalIgnoreCase))
            lines.RemoveAt(0);

        if (name.Length == 0 || lines.Count == 0)
            return null;

        var address = link ?? found;

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            address = null;

        return new NewsEntry(name, WithoutTitle(content!, name), at, address);
    }

    // marks and pictures around a title: "🔹 Обновление | Changelog 🔹"
    private static string Clean(string? title) =>
        Regex.Replace(title ?? string.Empty, @"^[^\p{L}\p{N}]+|[^\p{L}\p{N}!?.)»""]+$", string.Empty).Trim();

    private static string WithoutTitle(string content, string title)
    {
        var first = Regex.Match(content, @"\A\s*(?:<p[^>]*>(?<text>.*?)</p>|(?<text>[^\r\n<]+))", RegexOptions.Singleline);

        return first.Success && string.Equals(
            Clean(System.Net.WebUtility.HtmlDecode(Regex.Replace(first.Groups["text"].Value, "<[^>]+>", string.Empty))),
            title, StringComparison.OrdinalIgnoreCase)
            ? content[first.Length..]
            : content;
    }
}
