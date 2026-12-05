using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Gml.Launcher.Core.Content;

public enum NewsBlockKind
{
    Paragraph,
    Heading,
    Item
}

public sealed record NewsRun(string Text, bool IsBold);

public sealed record NewsBlock(NewsBlockKind Kind, string Marker, IReadOnlyList<NewsRun> Runs);

/// <summary>
/// Turns the text of a news item (plain, simple HTML or markdown marks) into paragraphs, headings and lists.
/// Only text comes out: nothing of the markup of the site is executed or loaded.
/// </summary>
public static class NewsMarkup
{
    public static (IReadOnlyList<NewsBlock> Blocks, string? Link) Read(string? source)
    {
        var text = source ?? string.Empty;
        var link = Regex.Match(text, @"https?://[^\s""'<>)\]]+").Value.TrimEnd('.', ',', ';', '!', '?');

        if (Regex.IsMatch(text, @"<\/?[a-zA-Z][^>]*>"))
            text = FromHtml(text);

        text = WebUtility.HtmlDecode(text).Replace("\r", string.Empty);
        // markdown links keep their words
        text = Regex.Replace(text, @"\[(?<words>[^\]]+)\]\(https?://[^)\s]+\)", "${words}");

        var lines = new List<string>();

        foreach (var line in text.Split('\n').Select(l => l.Replace('\u00a0', ' ').Trim()).Where(l => l.Length > 0))
        {
            // posts mirrored from a social network break a sentence into several paragraphs
            if (lines.Count > 0 && char.IsLower(line[0]) && !".!?:;".Contains(lines[^1][^1]))
                lines[^1] += " " + line;
            else
                lines.Add(line);
        }

        var blocks = lines.Select(Block).OfType<NewsBlock>().ToList();

        return (blocks, link.Length > 0 ? link : null);
    }

    private static string FromHtml(string html)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.Singleline;

        html = Regex.Replace(html, @"<(script|style)\b.*?</\1\s*>", string.Empty, options);
        html = Regex.Replace(html, @"\s*\n\s*", " ");
        html = Regex.Replace(html, @"<h[1-6][^>]*>", "\n## ", options);
        html = Regex.Replace(html, @"<li[^>]*>", "\n• ", options);
        html = Regex.Replace(html, @"<(br|/p|/div|/li|/h[1-6]|/ul|/ol|p|div|ul|ol)\b[^>]*>", "\n", options);
        html = Regex.Replace(html, @"</?(b|strong)\b[^>]*>", "**", options);

        return Regex.Replace(html, @"<[^>]+>", string.Empty);
    }

    private static NewsBlock? Block(string line)
    {
        var heading = Regex.Match(line, @"^#{1,6}\s+(?<text>.+)$");

        if (heading.Success)
            return Make(NewsBlockKind.Heading, string.Empty, heading.Groups["text"].Value);

        var item = Regex.Match(line,
            @"^(?:(?<mark>[•\-–—*+·▲▼►▪✔✅✓☑➤→]|🔸|🔹|🔻|🔺)️?\s+|(?<number>\d{1,2}(?:\.\d{1,2})?)[.)]?\s+(?=\p{L}))(?<text>.+)$");

        // a title framed by the same marks is not a list item
        if (item.Success && !line.EndsWith(item.Groups["mark"].Value is { Length: > 0 } m ? m : "\n"))
        {
            var marker = item.Groups["number"].Success
                ? $"{item.Groups["number"].Value}."
                : item.Groups["mark"].Value switch
                {
                    "+" => "+",
                    "✔" or "✅" or "✓" or "☑" => "✓",
                    "▲" or "🔺" => "▲",
                    "▼" or "🔻" => "▼",
                    _ => "•"
                };

            return Make(NewsBlockKind.Item, marker, item.Groups["text"].Value);
        }

        // "Что нового:" before a list, or a short line led by a picture: "🛒 Магазин"
        var isSection = line.Length <= 48 && !".!;,".Contains(line[^1]) &&
                        (line.EndsWith(':') || char.IsSurrogate(line[0]) || char.IsSymbol(line[0]));

        return Make(isSection ? NewsBlockKind.Heading : NewsBlockKind.Paragraph, string.Empty, line);
    }

    private static NewsBlock? Make(NewsBlockKind kind, string marker, string text)
    {
        var parts = text.Split("**");

        // an unpaired mark is just text
        if (parts.Length % 2 == 0)
            parts = [text];

        var runs = parts.Select((part, i) => new NewsRun(part, i % 2 == 1))
            .Where(run => run.Text.Length > 0)
            .ToList();

        return runs.Count == 0 ? null : new NewsBlock(kind, marker, runs);
    }
}
