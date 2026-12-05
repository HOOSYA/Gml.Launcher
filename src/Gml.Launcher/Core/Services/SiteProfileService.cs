using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace Gml.Launcher.Core.Services;

public sealed record SiteProfile(string Balance, string AvatarUrl);

/// <summary>
/// Balance and avatar of the player from the site, through the MAGCENT module of the GML server.
/// Without the module, or when the site does not answer, every method returns null.
/// </summary>
public sealed class SiteProfileService
{
    private readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _host;
    private (string Url, Bitmap Image)? _avatar;

    public SiteProfileService(string host) => _host = host.TrimEnd('/');

    public async Task<SiteProfile?> GetProfile(string accessToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{_host}/api/v1/magcent/profile");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using var response = await _client.SendAsync(request);

            if (!response.IsSuccessStatusCode)
                return null;

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;

            var money = root.GetProperty("money").GetDecimal()
                .ToString("#,0.##", CultureInfo.GetCultureInfo("ru-RU"));
            var currency = root.GetProperty("currency").GetString();

            return new SiteProfile($"{money} {currency}".Trim(), root.GetProperty("avatar").GetString() ?? string.Empty);
        }
        catch (Exception)
        {
            return null;
        }
    }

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
