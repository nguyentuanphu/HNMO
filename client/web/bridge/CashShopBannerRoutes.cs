using System.Net;
using System.Text.Json;
using HNMO.Interfaces;

// The host's cash shop banner for the web and the desktop client: the file in the shared save folder, or the game server's
// answer when the web part runs without that folder. Whatever goes wrong, the clients hear "no banner" and show the game's own.
internal static class CashShopBannerRoutes
{
    private const string Route = "/api/website/cash-shop-banner";
    private const int MaximumDescriptionBytes = 4 * 1024;
    private static readonly TimeSpan ServerTimeout = TimeSpan.FromSeconds(2);

    public static void Map(WebApplication app, PortalOptions options, IHttpClientFactory clients, string readPolicy)
    {
        app.MapGet(Route, async (HttpContext context) =>
        {
            var banner = await FindAsync(context, options, clients).ConfigureAwait(false);
            context.Response.Headers.CacheControl = "no-cache";
            return Results.Json(new { hasCustomBanner = banner is not null, version = banner?.Version ?? string.Empty, linkPath = banner?.LinkPath ?? string.Empty });
        }).RequireRateLimiting(readPolicy);

        app.MapGet(Route + "/image", async (HttpContext context) =>
        {
            var banner = await FindAsync(context, options, clients).ConfigureAwait(false);

            // Only the picture of the version asked for may be kept: an old address must not hold a new picture, or the other way round.
            context.Response.Headers.CacheControl = banner is not null && context.Request.Query["v"] == banner.Version ? "public, max-age=300" : "no-cache";
            if (banner is null)
            {
                return Results.NotFound();
            }

            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(banner.Image, "image/jpeg");
        }).RequireRateLimiting(readPolicy);
    }

    private static async Task<CashShopBanner?> FindAsync(HttpContext context, PortalOptions options, IHttpClientFactory clients)
    {
        var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? options.SettingsFilePath
            : HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);

        // With the shared settings file here, the folder next to it is the one the admin panel writes to: no banner there is no banner.
        var local = CashShopBannerStore.Load(settingsPath);
        if (local is not null || File.Exists(settingsPath))
        {
            return local;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(ServerTimeout);
        try
        {
            var client = clients.CreateClient();
            var address = new Uri(new Uri(options.EffectiveApiBaseUrl), Route);
            var description = await ReadAsync(client, address, MaximumDescriptionBytes, timeout.Token).ConfigureAwait(false);
            if (description is null || !TryReadLink(description, out var link))
            {
                return null;
            }

            var image = await ReadAsync(client, new Uri(address + "/image"), CashShopBannerStore.MaximumImageBytes, timeout.Token).ConfigureAwait(false);
            return image is not null && CashShopBannerStore.IsBannerImage(image) ? new CashShopBanner(image, link) : null;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or JsonException or UriFormatException)
        {
            return null;
        }
    }

    private static bool TryReadLink(byte[] description, out string link)
    {
        link = string.Empty;
        using var document = JsonDocument.Parse(description);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("hasCustomBanner", out var has) || has.ValueKind != JsonValueKind.True)
        {
            return false;
        }

        link = CashShopBannerLink.ReadStored(root.TryGetProperty("linkPath", out var path) && path.ValueKind == JsonValueKind.String ? path.GetString() : null);
        return true;
    }

    private static async Task<byte[]?> ReadAsync(HttpClient client, Uri address, int maximumBytes, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > maximumBytes)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[maximumBytes + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        return length <= maximumBytes ? buffer[..length] : null;
    }
}
