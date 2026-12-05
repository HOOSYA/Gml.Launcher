using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Gml.Launcher.Core.Content;

/// <summary>A badge over the name of the server. <see cref="Dot"/> and <see cref="Color"/> are "#rrggbb" or null.</summary>
public sealed record ProfileTag(string Text, string? Dot = null, string? Color = null);

/// <summary>What is known about the server by the launcher itself. A null value hides its tag.</summary>
public sealed record TagValues(string? Version, string? Loader, int? Online, int? MaxOnline, bool? IsOnline);

public sealed record TagWords(string Online, string Offline, string Available);

/// <summary>
/// Tags are set by the administrator in the description of the profile, in a line like
/// "#теги: онлайн, версия, Индустрия, PvE:зеленый". Only the listed ones are shown, in that order; "нет" hides
/// all. Without the line the launcher shows online, version and loader. The line itself is not shown.
/// </summary>
public static class ProfileTags
{
    private const string Green = "#22c55e";
    private const string Red = "#f87171";

    private static readonly Regex Line = new(@"^[ \t]*#(?:теги|tags)[ \t]*:(?<list>[^\r\n]*)(?:\r?\n|$)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static readonly Dictionary<string, string> Colors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["зеленый"] = Green, ["green"] = Green,
        ["красный"] = Red, ["red"] = Red,
        ["желтый"] = "#facc15", ["yellow"] = "#facc15",
        ["оранжевый"] = "#fb923c", ["orange"] = "#fb923c",
        ["синий"] = "#60a5fa", ["blue"] = "#60a5fa",
        ["фиолетовый"] = "#c084fc", ["purple"] = "#c084fc",
        ["серый"] = "#8E949E", ["gray"] = "#8E949E"
    };

    private static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["онлайн"] = "online", ["online"] = "online",
        ["версия"] = "version", ["version"] = "version",
        ["загрузчик"] = "loader", ["loader"] = "loader",
        ["доступен"] = "status", ["статус"] = "status", ["status"] = "status"
    };

    public static (string Description, IReadOnlyList<ProfileTag> Tags) Read(string? description, TagValues values,
        TagWords words)
    {
        var text = description ?? string.Empty;
        var lines = Line.Matches(text);

        var items = lines.Count == 0
            ? ["онлайн", "версия", "загрузчик"]
            : lines.SelectMany(l => l.Groups["list"].Value.Split([',', ';', '|'],
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).ToArray();

        var tags = items is ["нет"] or ["-"] or ["none"]
            ? []
            : items.Select(item => Tag(item, values, words)).OfType<ProfileTag>().ToList();

        return (Line.Replace(text, string.Empty).Trim(), tags);
    }

    private static ProfileTag? Tag(string item, TagValues values, TagWords words)
    {
        string? color = null;
        var colon = item.LastIndexOf(':');

        if (colon > 0 && ColorOf(item[(colon + 1)..].Trim()) is { } found)
        {
            color = found;
            item = item[..colon].TrimEnd();
        }

        var dot = values.IsOnline is true ? Green : Red;

        // one of the system tags in its usual look
        if (Words.TryGetValue(item, out var word))
        {
            return word switch
            {
                "online" when values.IsOnline is true =>
                    new($"{words.Online} {values.Online}/{values.MaxOnline}", dot, color),
                "online" when values.IsOnline is false => new(words.Offline, dot, color),
                "version" when !string.IsNullOrWhiteSpace(values.Version) => new(values.Version!, null, color),
                "loader" when values.Loader is not null => new(values.Loader, null, color),
                "status" => new(words.Available, null, color),
                _ => null
            };
        }

        // a text of the administrator, which may include the values: "Игроков {онлайн}"
        string? usedDot = null;
        var missing = false;

        var text = Regex.Replace(item, @"\{(?<name>[^{}]+)\}", match =>
        {
            if (!Words.TryGetValue(match.Groups["name"].Value.Trim(), out var name))
                return match.Value;

            var value = name switch
            {
                "online" => values.IsOnline is null ? null : values.IsOnline is true ? $"{values.Online}" : "0",
                "version" => values.Version,
                "loader" => values.Loader,
                _ => words.Available
            };

            if (name == "online" && value is not null)
                usedDot = dot;

            missing |= string.IsNullOrWhiteSpace(value);

            return value ?? string.Empty;
        });

        return missing || text.Length == 0 ? null : new ProfileTag(text, usedDot, color);
    }

    private static string? ColorOf(string value)
    {
        if (Regex.IsMatch(value, "^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$"))
            return value;

        return Colors.GetValueOrDefault(value.Replace('ё', 'е'));
    }
}
