using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace Gml.Launcher.Core.Services;

public sealed record SitePunishment(string Title, string Reason);

public sealed record SiteUpdate(string Title, string Date, string Text);

public sealed record SiteProfile(
    string Balance,
    string AvatarUrl,
    string RoleName,
    string RoleColor,
    DateTimeOffset? Registered,
    long? PlaytimeSeconds,
    bool CanVote,
    IReadOnlyList<SitePunishment> Punishments,
    IReadOnlyList<SiteUpdate> Updates);

/// <summary>
/// Data of the player from the site, through the MAGCENT module of the GML server.
/// Without the module, or when the site does not answer, every method returns null.
/// </summary>
public sealed class SiteProfileService
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    private readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _host;
    private (string Url, Bitmap Image)? _avatar;
    private (string Token, SiteProfile Profile)? _last;

    public SiteProfileService(string host) => _host = host.TrimEnd('/');

    /// <summary>The last answer for this sign in, to show a page without waiting.</summary>
    public SiteProfile? GetLast(string accessToken) => _last is { } last && last.Token == accessToken ? last.Profile : null;

    public async Task<SiteProfile?> GetProfile(string accessToken)
    {
        try
        {
            var text = await Request(accessToken);

            if (text is null)
                return null;

            var profile = Parse(text);
            _last = (accessToken, profile);

            return profile;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<string?> Request(string accessToken)
    {
#if DEBUG
        // look of the pages without the module on the server: MAGCENT_DEMO=1
        if (Environment.GetEnvironmentVariable("MAGCENT_DEMO") == "1")
        {
            return """
                   {"money": 1234.5, "currency": "монет", "avatar": "https://magcent.ru/api/skin-api/avatars/face/0",
                    "role": {"name": "Премиум (демо)", "color": "#fb7305"}, "registered": "2025-03-14T10:00:00+03:00",
                    "playtime": 1984320, "can_vote": true,
                    "punishments": [{"type": "mute", "reason": "Пример: флуд в чате", "until": "2030-01-01T12:00:00+03:00"}],
                    "updates": [{"title": "Пример обновления 2", "date": "2026-02-18T12:00:00+03:00",
                                 "text": "1. Переработано табло.\n2. Голод заменён на стамину."},
                                {"title": "Пример обновления 1", "date": "2026-01-10T12:00:00+03:00",
                                 "text": "Добавлены новые данжи."}]}
                   """;
        }
#endif

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{_host}/api/v1/magcent/profile");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _client.SendAsync(request);

        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : null;
    }

    private static SiteProfile Parse(string text)
    {
        using var json = JsonDocument.Parse(text);
        var root = json.RootElement;

        var money = root.GetProperty("money").GetDecimal().ToString("#,0.##", Russian);
        var role = Property(root, "role");

        return new SiteProfile(
            $"{money} {String(root, "currency")}".Trim(),
            String(root, "avatar"),
            role is { } r ? String(r, "name") : string.Empty,
            role is { } c ? String(c, "color") : string.Empty,
            Date(root, "registered"),
            Property(root, "playtime") is { ValueKind: JsonValueKind.Number } seconds ? seconds.GetInt64() : null,
            Property(root, "can_vote") is { ValueKind: JsonValueKind.True },
            Items(root, "punishments").Select(item => new SitePunishment(
                    (String(item, "type") == "mute" ? "Мут" : "Бан") +
                    (Date(item, "until") is { } until
                        ? $" до {until.ToLocalTime().ToString("d MMMM yyyy, HH:mm", Russian)}"
                        : " навсегда"),
                    String(item, "reason")))
                .ToList(),
            Items(root, "updates").Select(item => new SiteUpdate(
                    String(item, "title"),
                    Date(item, "date")?.ToLocalTime().ToString("d MMMM yyyy", Russian) ?? string.Empty,
                    String(item, "text")))
                .ToList());
    }

    private static JsonElement? Property(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
           value.ValueKind != JsonValueKind.Null
            ? value
            : null;

    private static string String(JsonElement element, string name)
        => Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString()! : string.Empty;

    private static DateTimeOffset? Date(JsonElement element, string name)
        => DateTimeOffset.TryParse(String(element, name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    private static IEnumerable<JsonElement> Items(JsonElement element, string name)
        => Property(element, name) is { ValueKind: JsonValueKind.Array } array
            ? array.EnumerateArray().ToArray()
            : [];

    public async Task<Bitmap?> GetAvatar(string url)
    {
        if (_avatar is { } cached && cached.Url == url)
            return cached.Image;

        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return null;

            using var stream = new MemoryStream(await _client.GetByteArrayAsync(uri));
            var image = new Bitmap(stream);
            _avatar = (url, image);

            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
