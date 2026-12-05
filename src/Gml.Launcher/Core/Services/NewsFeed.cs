using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Gml.Client.Interfaces;
using Gml.Launcher.Core.Content;

namespace Gml.Launcher.Core.Services;

/// <summary>
/// News for the main and the profile pages. Taken from the posts of the site, which have the whole text; the GML
/// server only passes on a cut summary of 190 characters, it is used when the site does not answer.
/// </summary>
public sealed class NewsFeed
{
    private const int Count = 10;

    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly Func<Task<string?>> _posts;
    private (DateTime Until, Task<IReadOnlyList<NewsEntry>> Entries)? _cache;

    public NewsFeed(string postsAddress) : this(async () => await Client.GetStringAsync(postsAddress))
    {
    }

    public NewsFeed(Func<Task<string?>> posts) => _posts = posts;

    /// <summary>Newest first. The changes published on the site are added when they are given.</summary>
    public async Task<IReadOnlyList<NewsEntry>> Get(IGmlClientManager manager,
        IReadOnlyList<SiteUpdate>? updates = null)
    {
        // the pages ask at the same time: one download serves them all, and is kept for ten minutes
        if (_cache is not { } cache || cache.Until <= DateTime.UtcNow)
            _cache = cache = (DateTime.UtcNow.AddMinutes(10), Posts(manager));

        var news = await cache.Entries;

        // an unsuccessful download is not kept
        if (news.Count == 0 && _cache?.Entries == cache.Entries)
            _cache = null;

        return news.Concat((updates ?? [])
                .Where(u => u.At is not null)
                .Select(u => NewsEntry.Create(u.Title, u.Text, u.At!.Value, null))
                .OfType<NewsEntry>())
            .OrderByDescending(n => n.At)
            .Take(Count)
            .ToList();
    }

    private async Task<IReadOnlyList<NewsEntry>> Posts(IGmlClientManager manager)
    {
        IReadOnlyList<NewsEntry> entries = [];

        try
        {
            if (await _posts() is { } text)
                entries = Parse(text);
        }
        catch (Exception exception)
        {
            Console.WriteLine(exception);
        }

        if (entries.Count == 0)
        {
            try
            {
                entries = ((await manager.GetNews()).Data ?? [])
                    .Where(n => n.Date is not null)
                    .Select(n => NewsEntry.Create(n.Title, n.Content, n.Date!.Value, null))
                    .OfType<NewsEntry>()
                    .Take(Count)
                    .ToList();
            }
            catch (Exception exception)
            {
                Console.WriteLine(exception);
            }
        }

        return entries;
    }

    private static IReadOnlyList<NewsEntry> Parse(string text)
    {
        using var json = JsonDocument.Parse(text);

        return json.RootElement.EnumerateArray()
            .Select(post => NewsEntry.Create(
                String(post, "title"),
                String(post, "content") is { Length: > 0 } content ? content : String(post, "description"),
                DateTimeOffset.TryParse(String(post, "published_at"), out var at) ? at : default,
                String(post, "url")))
            .OfType<NewsEntry>()
            .OrderByDescending(n => n.At)
            .Take(Count)
            .ToList();
    }

    private static string String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : string.Empty;
}
