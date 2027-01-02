// The account portal: friends register an account (with free starting coins) and look
// up their cash shop coins, from a web page. HNMO.Web calls the game server's API
// (POST /api/accounts, cash shop grants) with an API key that stays on this computer,
// never in the browser.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;

internal sealed class PortalOptions
{
    public string ApiBaseUrl { get; set; } = "http://127.0.0.1:8095";

    public Func<string>? ResolveApiBaseUrl { get; set; }

    public string EffectiveApiBaseUrl => this.PlayableApiBaseUrlResolver?.Invoke() ?? this.ResolveApiBaseUrl?.Invoke() ?? this.ApiBaseUrl;

    public string ApiKeyFile { get; set; } = "../save/api-key.txt";

    public int RegistrationsPerHourPerAddress { get; set; } = 5;

    public int ConnectServerPort { get; set; } = 44406;

    /// <summary>Gets or sets an optional base URL resolver for the primary playable realm's admin panel.</summary>
    internal Func<string>? PlayableApiBaseUrlResolver { get; set; }

    public Func<int>? ResolveConnectServerPort { get; set; }

    public int EffectiveConnectServerPort => this.ResolveConnectServerPort?.Invoke() ?? this.ConnectServerPort;

    /// <summary>Google's token check; replaceable for tests.</summary>
    public string GoogleTokenInfoUrl { get; set; } = "https://oauth2.googleapis.com/tokeninfo";

    /// <summary>Optional path to <c>save/hnmo-settings.json</c> for shared host brand fallback.</summary>
    public string? SettingsFilePath { get; set; }

    public IReadOnlyDictionary<string, string>? SecondaryApiBaseUrls { get; set; }

    public Func<string, string?>? ResolveSecondaryApiBaseUrl { get; set; }

    public IReadOnlyDictionary<string, string>? SecondaryApiKeys { get; set; }

    public Func<string, string?>? ResolveSecondaryApiKey { get; set; }

    /// <summary>Optional dynamic resolver for Season 9's admin API URL (null when disabled).</summary>
    public Func<string?>? SeasonNineApiBaseUrl { get; set; }

    /// <summary>Optional dynamic resolver for Arena's admin API URL (null when disabled).</summary>
    public Func<string?>? ArenaApiBaseUrl { get; set; }

    /// <summary>Optional dynamic resolver for Classic 0.97d's admin API URL (null when disabled).</summary>
    public Func<string?>? ClassicApiBaseUrl { get; set; }
}

internal sealed record GoogleSignInRequest(string Credential, string? LoginName, string? Password, string? NewPassword, string? LanguageIsoCode = null);

internal sealed record GoogleSessionRequest(string Credential);

internal sealed record RegisterRequest(string LoginName, string Password, string? EMail, string? LanguageIsoCode = null);

internal sealed class Portal(
    PortalOptions options,
    string contentRoot,
    HttpClient http,
    ILogger<Portal> logger,
    RealmReadiness? readiness = null,
    string? seasonNineApiBaseUrl = null,
    string? arenaApiBaseUrl = null,
    string? classicApiBaseUrl = null,
    Func<string, string?>? resolveSecondaryApiBaseUrl = null)
{
    private static readonly (string Id, string DefaultName, int Offset)[] CanonicalRealms =
    [
        (HnmoSeasonInstance.SeasonSix, "Season 6.3", 0),
        (HnmoSeasonInstance.SeasonNine, "Season 9", HnmoSeasonInstance.SeasonNinePortOffset),
        (HnmoSeasonInstance.Arena, "Arena", HnmoSeasonInstance.ArenaPortOffset),
        ("classic", "Classic 0.97d", HnmoSeasonInstance.ClassicPortOffset),
    ];

    private static readonly TimeSpan RateWindow = TimeSpan.FromHours(1);
    private readonly ConcurrentDictionary<IPAddress, List<DateTime>> _registrations = new();

    /// <summary>The last answer of each season to <see cref="GuideFeaturesAsync"/>; every visitor of the guide asks for it.</summary>
    private readonly ConcurrentDictionary<string, (string Text, long Until)> _guideFeatures = new();
    private readonly WebsiteSessions _sessions = new(TimeProvider.System);
    private readonly object _launcherInfoGate = new();
    private JsonObject? _lastGoodLauncherInfo;

    internal RealmReadiness? WebReadiness { get; set; } = readiness;

    private string KeyFile => Path.GetFullPath(Path.Combine(contentRoot, options.ApiKeyFile));

    private string DeveloperHubStateFile
    {
        get
        {
            var saveDir = Path.GetDirectoryName(this.KeyFile);
            return string.IsNullOrEmpty(saveDir)
                ? Path.Combine(contentRoot, "save", HubFolderLimits.StateFileName)
                : Path.Combine(saveDir, HubFolderLimits.StateFileName);
        }
    }

    private string? ApiKey => ReadValidKey(this.KeyFile);

    private static string? ReadValidKey(string path)
    {
        try
        {
            if (WebsiteKeyFile.IsLinkOrReparsePoint(path) || !File.Exists(path))
            {
                return null;
            }

            var key = File.ReadAllText(path).Trim();
            return WebsiteKeyFile.IsHeaderSafe(key) ? key : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool IsUpstreamKeyRejected(HttpResponseMessage response, string body) =>
        response.StatusCode == HttpStatusCode.Unauthorized
        && (response.Headers.WwwAuthenticate.Count > 0 || string.IsNullOrWhiteSpace(body));

    public static void Map(WebApplication app, Portal portal, string authPolicy = "per-visitor")
    {
        // Handlers that take only the HttpContext are cast to Func<..., Task<IResult>>, so their answer is sent:
        // as a plain RequestDelegate the result would be dropped (ASP0016).
        app.Use((context, next) => portal._sessions.InvokeAsync(context, next));
        app.MapPost("/portal/session", (Func<HttpContext, Task<IResult>>)portal.SignInSessionAsync).RequireRateLimiting(authPolicy);
        app.MapGet("/portal/session", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!portal._sessions.TryGet(context.Request.Cookies[WebsiteSessions.CookieName], out var activeSession))
            {
                return Results.Json(new { authenticated = false, authMethod = (string?)null });
            }

            return Results.Json(new
            {
                authenticated = true,
                authMethod = WebsiteSessions.AuthMethodHeaderValue(activeSession.AuthMethod),
            });
        }).RequireRateLimiting("per-visitor");
        app.MapDelete("/portal/session", (HttpContext context) =>
        {
            if (!WebsiteSessions.IsSameOrigin(context)) return Results.StatusCode(403);
            portal._sessions.Remove(context.Request.Cookies[WebsiteSessions.CookieName]);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { authenticated = false });
        }).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/status", (Func<HttpContext, Task<IResult>>)portal.StatusAsync);
        app.MapPost("/portal/account/overview", (Func<HttpContext, Task<IResult>>)(context => portal.AccountAsync(context, "overview"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/password", (Func<HttpContext, Task<IResult>>)(context => portal.AccountAsync(context, "password"))).RequireRateLimiting(authPolicy);
        app.MapPost("/portal/account/test-topup/orders", (Func<HttpContext, Task<IResult>>)(context =>
            WebsiteSessions.IsSameOrigin(context)
                ? portal.ForwardSignedJsonAsync(context, "api/website/test-topup/orders", "Test top-up", allowSecondary: true)
                : Task.FromResult<IResult>(Results.StatusCode(StatusCodes.Status403Forbidden)))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/vip/state", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/vip/state", "Account VIP", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/vip/purchase", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/vip/purchase", "Account VIP", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/vip/daily", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/vip/daily", "Account VIP", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/email/state", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/email/state", "Account email", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/tracker/privacy", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/tracker/privacy", "Tracker privacy", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/email/request", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/email/request", "Account email", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/email/confirm", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/email/confirm", "Account email", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/missions/state", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/missions/state", "Account missions", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/missions/claim", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/missions/claim", "Account missions", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/state", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/live/state", "Live character view", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/minimap", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/live/minimap", "Live mini-map", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/loot", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/live/loot", "Live loot feed", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/history", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/live/history", "Live farming history", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/control", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/live/control", "Live character control", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/alerts/state", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/live/alerts/state", "Live alerts state", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/alerts/subscribe", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/live/alerts/subscribe", "Live alerts subscribe", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/alerts/unsubscribe", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/live/alerts/unsubscribe", "Live alerts unsubscribe", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/account/live/stream", (Func<HttpContext, Task>)(context => portal.LiveStreamAsync(context))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/account/live/spectate", (Func<HttpContext, Task>)(context => portal.LiveSpectateAsync(context))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/account/live/spectate", (Func<HttpContext, Task>)(context => portal.LiveSpectateAsync(context))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/live-events/rooms", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/live-events/rooms", requireSession: false))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/live-events/spectate", (Func<HttpContext, Task>)(context => portal.LiveEventSpectateAsync(context))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/afk-companion/status", (Func<HttpContext, Task<IResult>>)(context => portal.AfkCompanionStatusAsync(context))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/afk-companion/action", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteJsonAsync(context, HttpMethod.Post, "portal/afk-companion/action", "AFK companion"))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/afk-companion/loot-filters", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "portal/afk-companion/loot-filters", requireSession: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/afk-companion/loot-filters", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteJsonAsync(context, HttpMethod.Post, "portal/afk-companion/loot-filters", "AFK companion loot filters"))).RequireRateLimiting("per-visitor");
        app.MapDelete("/portal/afk-companion/loot-filters", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteJsonAsync(context, HttpMethod.Delete, "portal/afk-companion/loot-filters", "AFK companion loot filters"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/gift-box/state", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/gift-box/state", "Gift box", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/gift-box/collect", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardSignedJsonAsync(context, "api/website/account/gift-box/collect", "Gift box", allowSecondary: true))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/register", portal.RegisterWithoutAddressAsync).RequireRateLimiting(authPolicy);
        app.MapPost("/portal/setup", (Func<HttpContext, Task<IResult>>)portal.SetupAsync);
        app.MapMethods("/website/settings", new[] { "GET", "HEAD" }, (Func<HttpContext, Task<IResult>>)portal.WebsiteSettingsAsync);
        app.MapGet("/api/website/launcher-info", (Func<HttpContext, Task<IResult>>)portal.LauncherInfoAsync);
        app.MapGet("/api/website/guide-features", (Func<HttpContext, Task<IResult>>)portal.GuideFeaturesAsync);
        app.MapGet("/api/item-trail", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/public/item-trail", requireSession: false))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/public/item-trail", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/public/item-trail", requireSession: false))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/maps/{mapId:int}/override.json", (int mapId, HttpContext context) => portal.ForwardWebsiteGetAsync(context, $"api/website/client/maps/{mapId}/override.json", requireSession: false)).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/custom-visuals", (HttpContext context) => portal.ForwardWebsiteGetAsync(context, "api/website/client/custom-visuals", requireSession: false)).RequireRateLimiting("per-visitor");
        app.MapGet("/api/events-timetable", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/events/timetable", requireSession: true))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/events/timetable", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/events/timetable", requireSession: true))).RequireRateLimiting("per-visitor");
        app.MapGet("/api/events/live", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/events/live", requireSession: true))).RequireRateLimiting("per-visitor");
        app.MapGet("/api/player-inspect", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/inspect", requireSession: true))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/inspect", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/inspect", requireSession: true))).RequireRateLimiting("per-visitor");
        app.MapGet("/api/player-inspect/privacy", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/account/inspect-privacy", requireSession: true))).RequireRateLimiting("per-visitor");
        app.MapPut("/api/player-inspect/privacy", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsitePutJsonAsync(context, "api/website/account/inspect-privacy", "Inspect privacy"))).RequireRateLimiting("per-visitor");
        app.MapGet("/portal/account/inspect-privacy", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsiteGetAsync(context, "api/website/account/inspect-privacy", requireSession: true))).RequireRateLimiting("per-visitor");
        app.MapPut("/portal/account/inspect-privacy", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardWebsitePutJsonAsync(context, "api/website/account/inspect-privacy", "Inspect privacy"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/login-ticket", (Func<HttpContext, Task<IResult>>)portal.LoginTicketAsync).RequireRateLimiting(authPolicy);
        app.MapPost("/portal/desktop-ticket", (Func<HttpContext, Task<IResult>>)portal.DesktopTicketAsync).RequireRateLimiting(authPolicy);
        app.MapPost("/portal/desktop-ticket/redeem", (Func<HttpContext, Task<IResult>>)portal.DesktopTicketRedeemAsync).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/desktop-ticket/watch-redeem", (Func<HttpContext, Task<IResult>>)portal.DesktopWatchTicketRedeemAsync).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/google", portal.GoogleAsync).RequireRateLimiting(authPolicy);
        app.MapPost("/portal/google/session", (Func<HttpContext, Task<IResult>>)portal.GoogleSessionAsync).RequireRateLimiting(authPolicy);
        app.MapPost("/portal/google-ticket", (Func<HttpContext, Task<IResult>>)portal.GoogleTicketAsync).RequireRateLimiting(authPolicy);
        app.MapPost("/portal/gift-codes/characters", (Func<HttpContext, Task<IResult>>)(context => portal.GiftCodesAsync(context, "characters"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/gift-codes/redeem", (Func<HttpContext, Task<IResult>>)(context => portal.GiftCodesAsync(context, "redeem"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/resets/account", (Func<HttpContext, Task<IResult>>)(context => portal.ResetsAsync(context, "account"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/resets/action", (Func<HttpContext, Task<IResult>>)(context => portal.ResetsAsync(context, "action"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/safety/account", (Func<HttpContext, Task<IResult>>)(context => portal.SafetyAsync(context, "account"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/safety/pin", (Func<HttpContext, Task<IResult>>)(context => portal.SafetyAsync(context, "pin"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/safety/item", (Func<HttpContext, Task<IResult>>)(context => portal.SafetyAsync(context, "item"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/topup-milestones/account", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardTopUpMilestonesAsync(context, "account"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/topup-milestones/claim", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardTopUpMilestonesAsync(context, "claim"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/lucky-number/account", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardLuckyNumberAsync(context, "account"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/lucky-number/pick", (Func<HttpContext, Task<IResult>>)(context => portal.ForwardLuckyNumberAsync(context, "pick"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/market/account", (Func<HttpContext, Task<IResult>>)(context => portal.MarketAsync(context, "account"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/market/buy", (Func<HttpContext, Task<IResult>>)(context => portal.MarketAsync(context, "buy"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/market/cancel", (Func<HttpContext, Task<IResult>>)(context => portal.MarketAsync(context, "cancel"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/escrow/account", (Func<HttpContext, Task<IResult>>)(context => portal.EscrowAsync(context, "account"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/escrow/cancel", (Func<HttpContext, Task<IResult>>)(context => portal.EscrowAsync(context, "cancel"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/escrow/direct/receipt", (Func<HttpContext, Task<IResult>>)(context => portal.EscrowAsync(context, "direct/receipt"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/jewel-bank/account", (Func<HttpContext, Task<IResult>>)(context => portal.JewelBankAsync(context, "account"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/jewel-bank/withdraw", (Func<HttpContext, Task<IResult>>)(context => portal.JewelBankAsync(context, "withdraw"))).RequireRateLimiting("per-visitor");
        app.MapPost("/portal/jewel-bank/clear-master", (Func<HttpContext, Task<IResult>>)(context => portal.JewelBankAsync(context, "clear-master"))).RequireRateLimiting("per-visitor");
        TestSpeedEndpoints.Map(app, portal);
    }

    internal HttpClient TestSpeedHttp => http;

    internal string? TryGetSessionLogin(HttpContext context) =>
        this._sessions.TryGet(context.Request.Cookies[WebsiteSessions.CookieName], out var session)
            ? session.LoginName
            : null;

    private async Task<IResult> AccountAsync(HttpContext context, string action)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        var seasonParam = context.Request.Query["season"].ToString().Trim().ToLowerInvariant();
        string? targetApiKey = null;
        string targetBase;
        if (action is "overview" or "password")
        {
            if (!this.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var overviewBaseOverride, out var overviewSeason, out var seasonError))
            {
                return seasonError!;
            }

            targetBase = overviewBaseOverride ?? options.EffectiveApiBaseUrl;
            targetApiKey = this.ResolveApiKeyForSeason(overviewSeason);
        }
        else
        {
            targetBase = this.ResolveSeasonApiBase(context, out var disabledError);
            if (disabledError is not null)
            {
                return disabledError;
            }
        }

        string Field(string name, int maximum) => body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } value
            && value.GetString() is { } text && text.Length <= maximum ? text : string.Empty;
        var page = body?.GetValueOrDefault("page") is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out var requestedPage) ? requestedPage : 0;
        var loginName = Field("loginName", 10);
        var password = Field("password", 20);
        var newPassword = Field("newPassword", 20);
        object payload = action == "password"
            ? new { loginName, password, newPassword }
            : new { loginName, password, page };
        try
        {
            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, $"api/website/account/{action}", payload, apiKey: targetApiKey, baseUrl: targetBase), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode == HttpStatusCode.OK && action == "password")
            {
                this._sessions.OnPasswordChanged(loginName, context.Request.Cookies[WebsiteSessions.CookieName], newPassword);
            }

            if (response.StatusCode == HttpStatusCode.OK
                && action == "overview"
                && seasonParam is not ("s6" or "season6" or "season-6" or "s9" or "season9" or "season-9" or "arena" or "classic")
                && text.StartsWith('{'))
            {
                text = await this.MergeSecondaryOverviewHistoriesAsync(text, payload, context.RequestAborted).ConfigureAwait(false);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest or HttpStatusCode.Conflict && text.StartsWith('{'))
            {
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Results.Json(new { error = "temporary" }, statusCode: 503);
        }
    }

    private async Task<IResult> SignInSessionAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebsiteSessions.IsSameOrigin(context)) return Results.StatusCode(403);
        if (this.HasRejectedAdminAuthHeader(context)) return Results.StatusCode(401);
        if (context.Request.Cookies[WebsiteSessions.CookieName] is { } previous)
        {
            this._sessions.Remove(previous);
        }
        if (string.IsNullOrEmpty(this.ApiKey)) return Results.Json(new { error = "setup" }, statusCode: 503);
        RegisterRequest? request;
        try { request = await context.Request.ReadFromJsonAsync<RegisterRequest>(context.RequestAborted).ConfigureAwait(false); }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return Results.StatusCode(400); }
        if (request is not null && HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(request.Password, this.DeveloperHubStateFile, out _)) return Results.StatusCode(401);
        if (request is null || request.LoginName is not { Length: > 0 and <= 10 } || request.Password is not { Length: > 0 and <= 20 }) return Results.StatusCode(400);
        try
        {
            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, "api/website/account/overview", new { request.LoginName, request.Password, page = 0 }), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized) return Results.StatusCode(401);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Website sign-in failed: upstream returned {Status}.", (int)response.StatusCode);
                return Results.Json(new { error = "server" }, statusCode: 502);
            }

            using var parsed = JsonDocument.Parse(text);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object || !parsed.RootElement.TryGetProperty("loginName", out var identity)
                || !string.Equals(identity.GetString(), request.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Website sign-in failed: upstream returned an invalid overview payload.");
                return Results.StatusCode(502);
            }

            var token = this._sessions.Create(request.LoginName, request.Password);
            if (token is null) return Results.StatusCode(503);
            this._sessions.Remove(context.Request.Cookies[WebsiteSessions.CookieName]);
            WebsiteSessions.SetCookie(context, token);
            return Results.Content(text, "application/json");
        }
        catch (Exception error) when (error is HttpRequestException or JsonException)
        {
            logger.LogWarning(error, "Website sign-in failed.");
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private IResult? TryResolveSeasonBaseUrl(HttpContext context, bool allowSecondary, out string apiBaseUrl)
    {
        apiBaseUrl = options.EffectiveApiBaseUrl;
        if (!allowSecondary || !context.Request.Query.TryGetValue("season", out var raw) || raw.Count == 0 || string.IsNullOrWhiteSpace(raw[0]))
        {
            return null;
        }

        if (raw.Count != 1)
        {
            return Results.BadRequest();
        }

        var key = raw[0]!.Trim().ToLowerInvariant();
        if (key is "season6" or "season6.3" or "season-6")
        {
            key = HNMO.Interfaces.HnmoSeasonInstance.SeasonSix;
        }
        else if (key is "season9" or "season-9")
        {
            key = HNMO.Interfaces.HnmoSeasonInstance.SeasonNine;
        }

        if (key is HNMO.Interfaces.HnmoSeasonInstance.SeasonSix
            or HNMO.Interfaces.HnmoSeasonInstance.SeasonNine
            or HNMO.Interfaces.HnmoSeasonInstance.Arena
            or HNMO.Interfaces.HnmoSeasonInstance.Classic)
        {
            var resolved = options.ResolveSecondaryApiBaseUrl?.Invoke(key)
                ?? resolveSecondaryApiBaseUrl?.Invoke(key)
                ?? key switch
                {
                    HNMO.Interfaces.HnmoSeasonInstance.SeasonNine => seasonNineApiBaseUrl ?? options.SeasonNineApiBaseUrl?.Invoke(),
                    HNMO.Interfaces.HnmoSeasonInstance.Arena => arenaApiBaseUrl ?? options.ArenaApiBaseUrl?.Invoke(),
                    HNMO.Interfaces.HnmoSeasonInstance.Classic => classicApiBaseUrl ?? options.ClassicApiBaseUrl?.Invoke(),
                    HNMO.Interfaces.HnmoSeasonInstance.SeasonSix => options.ResolveApiBaseUrl is null ? options.EffectiveApiBaseUrl : null,
                    _ => null,
                };
            if (string.IsNullOrWhiteSpace(resolved))
            {
                return Results.Json(new { error = "season-not-connected", season = key }, statusCode: StatusCodes.Status404NotFound);
            }

            apiBaseUrl = resolved;
            return null;
        }

        return Results.BadRequest();
    }

    private string ResolveSeasonApiBase(HttpContext context, out IResult? disabledError)
    {
        disabledError = this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var apiBaseUrl);
        return apiBaseUrl;
    }

    internal static TimeSpan SecondaryOverviewTimeout { get; set; } = TimeSpan.FromSeconds(3);

    private async Task<string> MergeSecondaryOverviewHistoriesAsync(string s6Json, object overviewPayload, CancellationToken cancellationToken)
    {
        var baseUrl = options.EffectiveApiBaseUrl.TrimEnd('/');
        var targets = new List<(string Season, string Url)>();
        var s9Url = options.ResolveSecondaryApiBaseUrl?.Invoke("s9") ?? resolveSecondaryApiBaseUrl?.Invoke("s9") ?? seasonNineApiBaseUrl ?? options.SeasonNineApiBaseUrl?.Invoke();
        if (s9Url is { Length: > 0 } && !string.Equals(s9Url.TrimEnd('/'), baseUrl, StringComparison.OrdinalIgnoreCase))
        {
            targets.Add(("s9", s9Url));
        }

        var arenaUrl = options.ResolveSecondaryApiBaseUrl?.Invoke("arena") ?? resolveSecondaryApiBaseUrl?.Invoke("arena") ?? arenaApiBaseUrl ?? options.ArenaApiBaseUrl?.Invoke();
        if (arenaUrl is { Length: > 0 } && !string.Equals(arenaUrl.TrimEnd('/'), baseUrl, StringComparison.OrdinalIgnoreCase))
        {
            targets.Add(("arena", arenaUrl));
        }

        var classicUrl = options.ResolveSecondaryApiBaseUrl?.Invoke("classic") ?? resolveSecondaryApiBaseUrl?.Invoke("classic") ?? classicApiBaseUrl ?? options.ClassicApiBaseUrl?.Invoke();
        if (classicUrl is { Length: > 0 } && !string.Equals(classicUrl.TrimEnd('/'), baseUrl, StringComparison.OrdinalIgnoreCase))
        {
            targets.Add(("classic", classicUrl));
        }

        if (targets.Count == 0)
        {
            return s6Json;
        }

        var perSeasonTimeout = SecondaryOverviewTimeout;
        var tasks = targets.Select(async target =>
        {
            var (season, url) = target;
            using var seasonCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            seasonCts.CancelAfter(perSeasonTimeout);
            try
            {
                var apiKey = this.ResolveApiKeyForSeason(season);
                using var req = this.ApiRequest(HttpMethod.Post, "api/website/account/overview", overviewPayload, apiKey: apiKey, baseUrl: url);
                using var resp = await http.SendAsync(req, seasonCts.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    return (Season: season, Data: (JsonElement?)null);
                }

                var raw = await resp.Content.ReadAsStringAsync(seasonCts.Token).ConfigureAwait(false);
                if (!raw.StartsWith('{'))
                {
                    return (Season: season, Data: (JsonElement?)null);
                }

                using var parsed = JsonDocument.Parse(raw);
                if (parsed.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return (Season: season, Data: (JsonElement?)parsed.RootElement.Clone());
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
            }

            return (Season: season, Data: (JsonElement?)null);
        });

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var extraSeasons = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var (season, data) in results)
        {
            if (data is { } elem)
            {
                extraSeasons[season] = elem;
            }
        }

        if (extraSeasons.Count == 0)
        {
            return s6Json;
        }

        try
        {
            var rootNode = System.Text.Json.Nodes.JsonNode.Parse(s6Json) as System.Text.Json.Nodes.JsonObject;
            if (rootNode is null)
            {
                return s6Json;
            }

            string[] historyKeys =
            [
                "cashShopCoinGrants",
                "coinGrants",
                "assetOperations",
                "jewelBankHistory",
                "marketHistory",
                "bankTopUps",
                "giftCodes",
                "giftCodeHistory",
                "transactions",
            ];

            var seasonHistories = new System.Text.Json.Nodes.JsonObject();
            foreach (var (season, elem) in extraSeasons)
            {
                var seasonNode = System.Text.Json.Nodes.JsonNode.Parse(elem.GetRawText()) as System.Text.Json.Nodes.JsonObject;
                if (seasonNode is null)
                {
                    continue;
                }

                seasonHistories[season] = seasonNode;
                foreach (var key in historyKeys)
                {
                    if (!seasonNode.TryGetPropertyValue(key, out var srcNode) || srcNode is not System.Text.Json.Nodes.JsonArray srcArr || srcArr.Count == 0)
                    {
                        continue;
                    }

                    if (rootNode[key] is not System.Text.Json.Nodes.JsonArray dstArr)
                    {
                        dstArr = [];
                        rootNode[key] = dstArr;
                    }
                    else
                    {
                        foreach (var existing in dstArr)
                        {
                            if (existing is System.Text.Json.Nodes.JsonObject obj && !obj.ContainsKey("season"))
                            {
                                obj["season"] = "s6";
                            }
                        }
                    }

                    foreach (var item in srcArr)
                    {
                        if (item is null)
                        {
                            continue;
                        }

                        var copy = System.Text.Json.Nodes.JsonNode.Parse(item.ToJsonString());
                        if (copy is System.Text.Json.Nodes.JsonObject obj && !obj.ContainsKey("season"))
                        {
                            obj["season"] = season;
                        }

                        dstArr.Add(copy);
                    }
                }
            }

            rootNode["seasonHistories"] = seasonHistories;
            return rootNode.ToJsonString();
        }
        catch (JsonException)
        {
            return s6Json;
        }
    }

    internal HttpRequestMessage ApiRequest(HttpMethod method, string path, object? body = null, string? apiKey = null, string? baseUrl = null)
    {
        var request = new HttpRequestMessage(method, new Uri(new Uri(baseUrl ?? options.EffectiveApiBaseUrl), path));
        request.Headers.Add("X-Api-Key", apiKey ?? this.ResolveApiKeyForBaseUrl(baseUrl));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private async Task<IResult> StatusAsync(HttpContext context)
    {
        var probe = await this.ProbeKeyAsync(this.ApiKey, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new { ready = probe.Accepted, startingCoins = probe.WelcomeCoins, cashShopEnabled = probe.CashShopEnabled });
    }

    // Ready means the game server accepts the saved key with the role the website needs: Operator. The key can't give coins; the
    // game server gives a new account its welcome coins itself, and says here how many (empty: none).
    private async Task<bool> IsKeyAcceptedAsync(CancellationToken cancellationToken)
        => (await this.ProbeKeyAsync(this.ApiKey, cancellationToken).ConfigureAwait(false)).Accepted;

    private async Task<(bool Accepted, bool Temporary, int StatusCode, string? MissingRole, string WelcomeCoins, bool CashShopEnabled)> ProbeKeyAsync(CancellationToken cancellationToken)
        => await this.ProbeKeyAsync(this.ApiKey, cancellationToken).ConfigureAwait(false);

    private async Task<(bool Accepted, bool Temporary, int StatusCode, string? MissingRole, string WelcomeCoins, bool CashShopEnabled)> ProbeKeyAsync(string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(key))
        {
            return (false, false, 401, null, string.Empty, false);
        }

        try
        {
            using var check = await http.SendAsync(this.ApiRequest(HttpMethod.Get, "api/website/key-check", apiKey: key), cancellationToken).ConfigureAwait(false);
            if (!check.IsSuccessStatusCode)
            {
                return (false, (int)check.StatusCode >= 500, (int)check.StatusCode, null, string.Empty, false);
            }

            var body = await check.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var roles = doc.RootElement.TryGetProperty("roles", out var rolesEl) && rolesEl.ValueKind == JsonValueKind.Array
                ? rolesEl.EnumerateArray().Select(r => r.GetString() ?? string.Empty).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var hasOperator = roles.Contains("Operator") || roles.Contains("Administrator");
            if (!hasOperator)
            {
                return (false, false, 403, "Operator", string.Empty, false);
            }

            var cashShopEnabled = doc.RootElement.TryGetProperty("cashShopEnabled", out var shopEl) && shopEl.ValueKind == JsonValueKind.True;
            return (true, false, 200, null, ReadString(doc.RootElement, "welcomeCoins"), cashShopEnabled);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (false, true, 503, null, string.Empty, false);
        }
    }

    private bool TryCountRegistration(IPAddress address)
    {
        var now = DateTime.UtcNow;
        if (this._registrations.Count > 4096)
        {
            foreach (var pair in this._registrations)
            {
                bool empty;
                lock (pair.Value)
                {
                    pair.Value.RemoveAll(time => now - time > RateWindow);
                    empty = pair.Value.Count == 0;
                }

                if (empty)
                {
                    this._registrations.TryRemove(pair.Key, out _);
                }
            }
        }

        var times = this._registrations.GetOrAdd(address, _ => []);
        lock (times)
        {
            times.RemoveAll(time => now - time > RateWindow);
            if (times.Count >= options.RegistrationsPerHourPerAddress)
            {
                return false;
            }

            times.Add(now);
            return true;
        }
    }

    // The website's own form: an address typed there is not checked, and Google sign-in finds accounts by their
    // address, so whoever typed someone else's address could block or take their Google sign-in. An address is
    // only set through the account page's confirmation code, or by Google sign-in (which Google has verified).
    private Task<IResult> RegisterWithoutAddressAsync(HttpContext context, RegisterRequest request) =>
        this.RegisterAsync(context, request with { EMail = null });

    private async Task<IResult> RegisterAsync(HttpContext context, RegisterRequest request)
    {
        var apiKey = this.ApiKey;
        if (string.IsNullOrEmpty(apiKey))
        {
            return Results.Json(new { error = "Registration isn't set up yet. Ask the host to finish first-run setup or open the admin panel and use API keys to create an Operator key." }, statusCode: 503);
        }

        var address = context.Connection.RemoteIpAddress ?? IPAddress.None;
        if (!this.TryCountRegistration(address))
        {
            return Results.Json(new { error = "Too many registrations from your address. Try again in an hour." }, statusCode: 429);
        }

        var loginName = request.LoginName.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(loginName, "^[A-Za-z0-9]{3,10}$"))
        {
            return Results.Json(new { error = "The account name needs 3 to 10 ASCII letters or digits (A-Z, a-z, 0-9)." }, statusCode: 400);
        }

        using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, "api/accounts", new { loginName, password = request.Password, eMail = request.EMail, languageIsoCode = request.LanguageIsoCode }, apiKey), context.RequestAborted).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case HttpStatusCode.Created:
                break;
            case HttpStatusCode.Conflict:
                // With the account's password it is the same player's second try: the game server then gives the welcome coins
                // which the account missed. It checks the password itself, and never gives them twice.
                using (var second = await http.SendAsync(this.ApiRequest(HttpMethod.Post, "api/website/account/welcome-coins", new { loginName, password = request.Password, page = 0 }, apiKey), context.RequestAborted).ConfigureAwait(false))
                {
                    if (second.IsSuccessStatusCode)
                    {
                        var (coins, coinsFailed) = await ReadWelcomeCoinsAsync(second, context.RequestAborted).ConfigureAwait(false);
                        if (coins.Length > 0 || coinsFailed)
                        {
                            return Results.Json(new { created = true, recovered = true, coins, coinsFailed });
                        }
                    }
                    else if ((int)second.StatusCode >= 500)
                    {
                        // Not known whether it is this player's own account, so never say that somebody else has the name.
                        logger.LogWarning("The welcome coins of an existing account could not be checked: {Status}", second.StatusCode);
                        return Results.Json(new { error = "Accounts are not available right now. Try again later." }, statusCode: 503);
                    }
                }

                return Results.Json(new { error = "That account name is taken." }, statusCode: 409);
            case HttpStatusCode.BadRequest:
                var apiError = await ReadApiErrorAsync(response, context.RequestAborted).ConfigureAwait(false);
                return Results.Json(new { error = apiError ?? "The account name needs 3 to 10 ASCII letters or digits, and the password 3 to 20 characters." }, statusCode: 400);
            default:
                logger.LogWarning("Registration failed: {Status} {Body}", response.StatusCode, await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false));
                return Results.Json(new { error = "The game server didn't accept the registration. Ask the host to check the API key." }, statusCode: 502);
        }

        var given = await ReadWelcomeCoinsAsync(response, context.RequestAborted).ConfigureAwait(false);
        if (given.CoinsFailed)
        {
            logger.LogWarning("The game server made account {Account}, but couldn't give its welcome coins.", loginName);
        }

        logger.LogInformation("Registered account {Account} from {Address}.", loginName, address);
        return Results.Json(new { created = true, coins = given.Coins, coinsFailed = given.CoinsFailed });
    }

    /// <summary>Reads what the game server gave: the amount and coin type (empty: none), and whether giving it failed.</summary>
    private static async Task<(string Coins, bool CoinsFailed)> ReadWelcomeCoinsAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return (ReadString(document.RootElement, "coins"), document.RootElement.TryGetProperty("coinsFailed", out var failed) && failed.ValueKind == JsonValueKind.True);
        }
        catch (JsonException)
        {
            return (string.Empty, false);
        }
    }

    private static string ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static async Task<string?> ReadApiErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var key in new[] { "error", "detail", "message", "title" })
                {
                    if (doc.RootElement.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String)
                    {
                        var text = prop.GetString();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            return text;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    // The host pastes the API key here once; only from this computer.
    private async Task<IResult> SetupAsync(HttpContext context)
    {
        var expectedHostToken = Environment.GetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName) ?? string.Empty;
        if (!HostOnly.HasHostToken(context, expectedHostToken))
        {
            return Results.Json(new { error = "The setup only works on the host computer." }, statusCode: 403);
        }

        Dictionary<string, string>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, string>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "Invalid JSON." }, statusCode: 400);
        }

        var key = body?.GetValueOrDefault("apiKey")?.Trim();
        if (!WebsiteKeyFile.IsHeaderSafe(key))
        {
            return Results.Json(new { error = "Paste a valid API key." }, statusCode: 400);
        }

        var rotate = body?.GetValueOrDefault("rotate")?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;
        var currentProbe = await this.ProbeKeyAsync(this.ApiKey, context.RequestAborted).ConfigureAwait(false);
        if (currentProbe.Accepted && !rotate)
        {
            return Results.Json(new { error = "A working website key is already configured." }, statusCode: 409);
        }

        // Only a key the game server accepts with required roles replaces the saved one.
        var candidateProbe = await this.ProbeKeyAsync(key, context.RequestAborted).ConfigureAwait(false);
        if (candidateProbe.Temporary)
        {
            return Results.Json(new { error = "temporary", message = "The game server is temporarily unreachable. Try again in a moment." }, statusCode: 503);
        }

        if (!candidateProbe.Accepted)
        {
            var reason = candidateProbe.MissingRole is not null
                ? $"This API key is missing the required {candidateProbe.MissingRole} role."
                : $"The game server refused this key ({candidateProbe.StatusCode}).";
            return Results.Json(new { error = reason }, statusCode: 400);
        }

        if (!WebsiteKeyFile.TryWriteAtomic(this.KeyFile, key!))
        {
            return Results.Json(new { error = "Could not save the API key file safely." }, statusCode: 500);
        }

        return Results.Json(new { saved = true });
    }

    // What the website's pages may know (the Google client id and whether website login is required); the admin path never leaves the server.
    private async Task<IResult> WebsiteSettingsAsync(HttpContext context)
    {
        if (this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var targetBase) is { } seasonError)
        {
            return seasonError;
        }

        var (clientId, requireWebsiteLogin, theme, brand, vipEnabled, hostTimeZoneId) =
            await this.PublicSettingsAsync(context.RequestAborted, targetBase).ConfigureAwait(false);
        var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? options.SettingsFilePath
            : HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var hostSettings = HNMO.Interfaces.HostSettingsStore.TryLoad(settingsPath);
        var assetBaseUrl = hostSettings is { R2Enabled: true } && !string.IsNullOrWhiteSpace(hostSettings.R2PublicBaseUrl)
            ? HNMO.Interfaces.HostSettings.NormalizePublicDomainUrl(hostSettings.R2PublicBaseUrl)
            : string.Empty;
        context.Response.Headers.CacheControl = "no-cache";
        return Results.Json(new
        {
            googleClientId = clientId ?? string.Empty,
            requireWebsiteLogin,
            theme,
            brand,
            vipEnabled,
            hostTimeZoneId,
            assetBaseUrl,
            connectServerPort = options.EffectiveConnectServerPort > 0 ? options.EffectiveConnectServerPort : 44406,
        });
    }

    private async Task<(string? GoogleClientId, bool RequireWebsiteLogin, string Theme, IReadOnlyDictionary<string, string> Brand, bool? VipEnabled, string? HostTimeZoneId)> PublicSettingsAsync(
        CancellationToken cancellationToken,
        string? apiBaseUrl = null)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(500));
            using var response = await http.GetAsync(new Uri(new Uri(apiBaseUrl ?? options.EffectiveApiBaseUrl), "api/website/settings/public"), timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (null, false, "classic", new Dictionary<string, string>(), null, null);
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false));
            var root = document.RootElement;
            var googleClientId = root.TryGetProperty("googleClientId", out var value) && value.GetString() is { Length: > 0 } id ? id : null;
            var requireWebsiteLogin = root.TryGetProperty("requireWebsiteLogin", out var req) && req.ValueKind == JsonValueKind.True;
            var theme = root.TryGetProperty("theme", out var appearance) && appearance.ValueKind == JsonValueKind.String ? appearance.GetString() : null;
            bool? vipEnabled = root.TryGetProperty("vipEnabled", out var vip) && vip.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? vip.GetBoolean()
                : null;
            var hostTimeZoneId = root.TryGetProperty("hostTimeZoneId", out var tz) && tz.ValueKind == JsonValueKind.String && tz.GetString()?.Trim() is { Length: > 0 and <= 128 } tzId
                ? tzId
                : null;
            return (googleClientId, requireWebsiteLogin, theme ?? "classic", ReadPublicBrand(root), vipEnabled, hostTimeZoneId);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return (null, false, "classic", this.ReadFallbackBrand(), null, null);
        }
    }

    private IReadOnlyDictionary<string, string> ReadFallbackBrand()
    {
        var result = new Dictionary<string, string>();
        var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? options.SettingsFilePath
            : HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        if (!HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client", Path.GetDirectoryName(settingsPath)))
        {
            return result;
        }

        var brand = HNMO.Interfaces.HostSettingsStore.TryLoad(settingsPath)?.Brand;
        if (brand is null)
        {
            return result;
        }

        if (brand.EffectiveWebsiteLogoUrl is { Length: > 0 } logo)
        {
            result["logoUrl"] = logo;
        }

        if (brand.EffectiveWebsiteIconUrl is { Length: > 0 } icon)
        {
            result["iconUrl"] = icon;
        }

        if (brand.EffectiveWebsiteBackgroundUrl is { Length: > 0 } background)
        {
            result["backgroundUrl"] = background;
        }

        if (brand.AccentColor is { Length: 7 } accent)
        {
            result["accentColor"] = accent;
        }

        if (brand.BackgroundColor is { Length: 7 } bg)
        {
            result["backgroundColor"] = bg;
        }

        if (brand.PanelColor is { Length: 7 } panel)
        {
            result["panelColor"] = panel;
        }

        if (brand.TextColor is { Length: 7 } text)
        {
            result["textColor"] = text;
        }

        if (!string.IsNullOrWhiteSpace(brand.EffectiveShortDescription))
        {
            result["shortDescription"] = brand.EffectiveShortDescription;
        }

        if (!string.IsNullOrWhiteSpace(brand.WebsiteLink))
        {
            result["websiteLink"] = brand.WebsiteLink.Trim();
        }

        if (!string.IsNullOrWhiteSpace(brand.DiscordLink))
        {
            result["discordLink"] = brand.DiscordLink.Trim();
        }

        return result;
    }

    // Only the documented public brand fields cross the bridge, never arbitrary settings JSON.
    private static IReadOnlyDictionary<string, string> ReadPublicBrand(JsonElement root)
    {
        const int MaximumBrandValueLength = 500;
        var result = new Dictionary<string, string>();
        if (root.TryGetProperty("brand", out var brand) && brand.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "logoUrl", "iconUrl", "backgroundUrl", "accentColor", "backgroundColor", "panelColor", "textColor", "shortDescription", "websiteLink", "discordLink" })
            {
                if (brand.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.Length <= MaximumBrandValueLength)
                {
                    result[key] = text;
                }
            }
        }

        return result;
    }

    private Task<string?> GoogleClientIdAsync(CancellationToken cancellationToken) =>
        this.PublicSettingsAsync(cancellationToken).ContinueWith(t => t.Result.GoogleClientId, cancellationToken, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    // Issues a short-lived single-use login ticket for a player signed in on the website.
    private async Task<IResult> LoginTicketAsync(HttpContext context)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        if (this.HasRejectedAdminAuthHeader(context))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } element && element.GetString() is { } value && value.Length <= maximum ? value : string.Empty;

        var rawPassword = Field("password", 4096);
        if (HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(rawPassword, this.DeveloperHubStateFile, out _))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        var request = new { loginName = Field("loginName", 10), password = Field("password", 20) };
        try
        {
            using var apiRequest = this.ApiRequest(HttpMethod.Post, "api/website/login-ticket", request);
            if (context.Connection.RemoteIpAddress?.ToString() is { Length: > 0 } clientIp)
            {
                apiRequest.Headers.TryAddWithoutValidation("X-HNMO-Client-Ip", clientIp);
            }

            if (Field("deviceId", 128) is { Length: > 0 } deviceId)
            {
                apiRequest.Headers.TryAddWithoutValidation("X-HNMO-Device-Id", deviceId);
            }

            using var response = await http.SendAsync(apiRequest, context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                var status = (text.Contains("\"error\":\"blocked\"", StringComparison.Ordinal) && response.StatusCode == HttpStatusCode.OK)
                    ? (int)HttpStatusCode.Forbidden
                    : (int)response.StatusCode;
                return Results.Content(text, "application/json", statusCode: status);
            }

            logger.LogWarning("Website login ticket failed: {Status}", response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    internal WebsiteSessions Sessions => this._sessions;

    /// <summary>How often the live view's stream asks the game server for news.</summary>
    private static readonly TimeSpan LiveUpdateInterval = TimeSpan.FromMilliseconds(1500);

    private readonly LiveSpectatorLeaseRegistry _spectatorLeases = new();
    private readonly LiveSpectatorLeaseRegistry _streamLeases = new();

    internal LiveSpectatorLeaseRegistry SpectatorLeases => this._spectatorLeases;

    internal LiveSpectatorLeaseRegistry StreamLeases => this._streamLeases;

    private string ResolveDefaultRealmKey()
    {
        var current = HnmoSeasonInstance.Current;
        return LiveCharacterViewLimits.TryNormalizeCanonicalRealm(current, out var canonical)
            ? canonical
            : HnmoSeasonInstance.SeasonSix;
    }

    private bool IsLiveViewFeatureAllowed(string realmKey)
        => BridgeRuntimeFeaturePolicy.IsFeatureAllowed(
            "ultimate-autoplay:live-view",
            Path.GetDirectoryName(this.KeyFile),
            realmKey);

    private static bool IsBrowserOriginAllowed(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (string.IsNullOrWhiteSpace(origin))
        {
            return false;
        }

        return HNMO.Web.TailscaleHelper.IsRelayOriginAllowed(context);
    }

    private static bool IsSseOriginAllowed(HttpContext context)
    {
        var fetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString();
        var origin = context.Request.Headers.Origin.ToString();
        if (fetchSite.Length > 0
            && !string.Equals(fetchSite, "same-origin", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(fetchSite, "none", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (origin.Length > 0)
        {
            return HNMO.Web.TailscaleHelper.IsRelayOriginAllowed(context);
        }

        return fetchSite.Length > 0;
    }

    // What the live endpoints need after all checks which the website can do by itself.
    private readonly record struct LiveTarget(string Token, WebsiteSessions.Session Session, string CharacterName, string RealmKey, string BaseUrl, string ApiKey);

    // The checks which the stream and the watch-live endpoint share: a valid session, a character name, the season, the feature and the key.
    // Answers the request itself and returns null when one of them fails.
    private async Task<LiveTarget?> ResolveLiveTargetAsync(HttpContext context)
    {
        var token = context.Request.Cookies[WebsiteSessions.CookieName];
        if (token is null || !this._sessions.TryGet(token, out var session))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return null;
        }

        if (session.AuthMethod == WebsiteAuthMethod.DesktopSpectate)
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status403Forbidden, "forbidden").ConfigureAwait(false);
            return null;
        }

        var characterName = context.Request.Query["character"].ToString().Trim();
        if (characterName.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength)
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status400BadRequest, LiveErrorCodes.InvalidRequest).ConfigureAwait(false);
            return null;
        }

        if (!this.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var baseUrlOverride, out var resolvedSeason, out var seasonError))
        {
            await seasonError!.ExecuteAsync(context).ConfigureAwait(false);
            return null;
        }

        var realmKey = string.IsNullOrWhiteSpace(resolvedSeason) ? this.ResolveDefaultRealmKey() : resolvedSeason;
        if (!this.IsLiveViewFeatureAllowed(realmKey))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status403Forbidden, LiveErrorCodes.FeatureNotLicensed).ConfigureAwait(false);
            return null;
        }

        var apiKey = this.ResolveApiKeyForSeason(resolvedSeason);
        if (string.IsNullOrEmpty(apiKey))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status503ServiceUnavailable, "setup").ConfigureAwait(false);
            return null;
        }

        return new LiveTarget(token, session, characterName, realmKey, baseUrlOverride ?? options.EffectiveApiBaseUrl, apiKey);
    }

    private static Task AnswerLiveErrorAsync(HttpContext context, int statusCode, string error)
    {
        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(new { error }, context.RequestAborted);
    }

    // Passes the game server's refusal on, except that a rejected key is the host's matter and not the player's.
    private static async Task AnswerLiveRefusalAsync(HttpContext context, HttpResponseMessage refusal)
    {
        var text = await refusal.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
        if (IsUpstreamKeyRejected(refusal, text))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status503ServiceUnavailable, "temporary").ConfigureAwait(false);
        }
        else if (text.TrimStart().StartsWith('{'))
        {
            context.Response.StatusCode = (int)refusal.StatusCode;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(text, context.RequestAborted).ConfigureAwait(false);
        }
        else
        {
            await AnswerLiveErrorAsync(context, (int)refusal.StatusCode, "forbidden").ConfigureAwait(false);
        }
    }

    private async Task<HttpResponseMessage> SendLiveRequestAsync(LiveTarget target, string path, object body, CancellationToken cancellationToken)
    {
        var response = await SendAsync(target.ApiKey).ConfigureAwait(false);
        if (response.StatusCode is not HttpStatusCode.Unauthorized
            || string.IsNullOrEmpty(this.ApiKey)
            || string.Equals(target.ApiKey, this.ApiKey, StringComparison.Ordinal)
            || !IsUpstreamKeyRejected(response, await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)))
        {
            return response;
        }

        // The season's own key file is out of date, like in ForwardSignedJsonAsync.
        response.Dispose();
        return await SendAsync(this.ApiKey).ConfigureAwait(false);

        async Task<HttpResponseMessage> SendAsync(string apiKey)
        {
            using var request = this.ApiRequest(HttpMethod.Post, path, body, apiKey: apiKey, baseUrl: target.BaseUrl);
            request.Headers.TryAddWithoutValidation(
                WebsiteSessions.AuthMethodHeaderName,
                WebsiteSessions.AuthMethodHeaderValue(target.Session.AuthMethod));
            request.Headers.TryAddWithoutValidation(WebsiteSessions.SessionIdHeaderName, target.Session.Id);
            return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
    }

    // Read-only watch-live WebSocket. Binary messages are the game's own packets (one per message), text messages are JSON
    // (hello, map, character, end). All refusals are answered before the upgrade. A browser doesn't tell a page why a WebSocket was
    // refused, therefore the page asks with a POST first: it goes through the same checks and gets the reason.
    internal async Task LiveEventSpectateAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!context.WebSockets.IsWebSocketRequest)
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status400BadRequest, "websocket_required").ConfigureAwait(false);
            return;
        }

        if (!IsBrowserOriginAllowed(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var token = context.Request.Cookies[WebsiteSessions.CookieName];
        if (token is null || !this._sessions.TryGet(token, out var session))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status401Unauthorized, "unauthorized").ConfigureAwait(false);
            return;
        }

        var realm = context.Request.Query["realm"].ToString().Trim();
        var roomId = context.Request.Query["roomId"].ToString().Trim();
        if (string.IsNullOrEmpty(realm) || string.IsNullOrEmpty(roomId))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_room").ConfigureAwait(false);
            return;
        }

        if (!this.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var baseUrlOverride, out var resolvedSeason, out _))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status404NotFound, "room_not_found").ConfigureAwait(false);
            return;
        }

        var effectiveSeason = string.IsNullOrWhiteSpace(resolvedSeason) ? this.ResolveDefaultRealmKey() : resolvedSeason.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(realm)
            && !string.Equals(realm, effectiveSeason, StringComparison.OrdinalIgnoreCase))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status403Forbidden, "wrong_season").ConfigureAwait(false);
            return;
        }

        var apiKey = this.ResolveApiKeyForSeason(resolvedSeason);
        if (string.IsNullOrEmpty(apiKey))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status503ServiceUnavailable, LiveErrorCodes.SpectatorStreamUnavailable).ConfigureAwait(false);
            return;
        }

        var stopping = context.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        using var opening = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping, session.RevokedToken, session.StreamRevokedToken);
        opening.CancelAfter(TimeSpan.FromSeconds(10));
        var upstreamUrl = $"api/website/live-events/stream?realm={Uri.EscapeDataString(effectiveSeason)}&roomId={Uri.EscapeDataString(roomId)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(baseUrlOverride ?? options.EffectiveApiBaseUrl), upstreamUrl));
        request.Headers.Add("X-Api-Key", apiKey);
        request.Headers.Add("X-HNMO-Player-Login", session.LoginName);
        request.Headers.Add(
            WebsiteSessions.AuthMethodHeaderName,
            WebsiteSessions.AuthMethodHeaderValue(session.AuthMethod));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, opening.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            await AnswerLiveRefusalAsync(context, response).ConfigureAwait(false);
            return;
        }

        await using var frames = await response.Content.ReadAsStreamAsync(context.RequestAborted).ConfigureAwait(false);
        using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping, session.RevokedToken, session.StreamRevokedToken);
        using var sending = new SemaphoreSlim(1, 1);
        var lastTouchTicks = Environment.TickCount64;
        const long touchIntervalMs = 60_000;
        void TouchSpectateIfDue()
        {
            if (session.AuthMethod != WebsiteAuthMethod.DesktopSpectate)
            {
                return;
            }

            var nowTicks = Environment.TickCount64;
            var previousTicks = Interlocked.Read(ref lastTouchTicks);
            if (nowTicks - previousTicks < touchIntervalMs)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref lastTouchTicks, nowTicks, previousTicks) == previousTicks)
            {
                this._sessions.TouchSpectate(token);
            }
        }

        var listener = Task.Run(async () =>
        {
            var buf = new byte[512];
            while (socket.State == System.Net.WebSockets.WebSocketState.Open && !stop.IsCancellationRequested)
            {
                var recv = await socket.ReceiveAsync(buf, stop.Token).ConfigureAwait(false);
                if (recv.MessageType == System.Net.WebSockets.WebSocketMessageType.Close)
                {
                    await stop.CancelAsync().ConfigureAwait(false);
                    break;
                }

                if (!IsAllowedSpectatorClientMessage(recv.MessageType, buf.AsSpan(0, recv.Count)))
                {
                    await socket.CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus.PolicyViolation, "read_only", CancellationToken.None).ConfigureAwait(false);
                    await stop.CancelAsync().ConfigureAwait(false);
                    break;
                }

                TouchSpectateIfDue();
                var pong = "{\"type\":\"pong\"}"u8.ToArray();
                await sending.WaitAsync(stop.Token).ConfigureAwait(false);
                try
                {
                    await socket.SendAsync(pong, System.Net.WebSockets.WebSocketMessageType.Text, true, stop.Token).ConfigureAwait(false);
                }
                finally
                {
                    sending.Release();
                }
            }
        });

        try
        {
            var header = new byte[5];
            while (await frames.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, stop.Token).ConfigureAwait(false) == header.Length)
            {
                var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1));
                if (length is < 0 or > LiveViewConfig.MaxSpectatorFrameLength)
                {
                    break;
                }

                var payload = new byte[length];
                if (length > 0 && await frames.ReadAtLeastAsync(payload, length, throwOnEndOfStream: false, stop.Token).ConfigureAwait(false) != length)
                {
                    break;
                }

                var msgType = header[0] == (byte)LiveSpectatorFrameKind.Message
                    ? System.Net.WebSockets.WebSocketMessageType.Text
                    : System.Net.WebSockets.WebSocketMessageType.Binary;
                TouchSpectateIfDue();
                await sending.WaitAsync(stop.Token).ConfigureAwait(false);
                try
                {
                    await socket.SendAsync(payload, msgType, true, stop.Token).ConfigureAwait(false);
                }
                finally
                {
                    sending.Release();
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or System.Net.WebSockets.WebSocketException)
        {
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                await listener.ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    internal async Task LiveSpectateAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        var isQuestion = HttpMethods.IsPost(context.Request.Method);
        if (!isQuestion && !context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!IsBrowserOriginAllowed(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (await this.ResolveLiveTargetAsync(context).ConfigureAwait(false) is not { } target)
        {
            return;
        }

        IDisposable? lease = null;
        if (isQuestion)
        {
            if (!this._spectatorLeases.CanAcquire(target.RealmKey, target.Session.LoginName, target.CharacterName))
            {
                await AnswerLiveErrorAsync(context, StatusCodes.Status429TooManyRequests, LiveErrorCodes.SpectatorLimitReached).ConfigureAwait(false);
                return;
            }
        }
        else if (!this._spectatorLeases.TryAcquire(target.RealmKey, target.Session.LoginName, target.CharacterName, out lease))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status429TooManyRequests, LiveErrorCodes.SpectatorLimitReached).ConfigureAwait(false);
            return;
        }

        var stopping = StoppingToken(context);
        using (lease)
        using (var opening = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping))
        {
            try
            {
                var upstreamPath = isQuestion ? "api/website/account/live/spectate/authorize" : "api/website/account/live/spectate";
                var upstreamPassword = target.Session.AuthMethod == WebsiteAuthMethod.Password ? target.Session.Password : null;
                using var upstream = await this.SendLiveRequestAsync(
                    target,
                    upstreamPath,
                    new { loginName = target.Session.LoginName, password = upstreamPassword, characterName = target.CharacterName },
                    opening.Token).ConfigureAwait(false);
                if (!upstream.IsSuccessStatusCode)
                {
                    await AnswerLiveRefusalAsync(context, upstream).ConfigureAwait(false);
                    return;
                }

                if (isQuestion)
                {
                    await context.Response.WriteAsJsonAsync(new { ok = true }, context.RequestAborted).ConfigureAwait(false);
                    return;
                }

                await using var frames = await upstream.Content.ReadAsStreamAsync(context.RequestAborted).ConfigureAwait(false);
                using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
                await this.RelaySpectatorFramesAsync(socket, frames, target, stopping, context.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (!context.Response.HasStarted
                && (ex is HttpRequestException || (ex is OperationCanceledException && stopping.IsCancellationRequested && !context.RequestAborted.IsCancellationRequested)))
            {
                await AnswerLiveErrorAsync(context, StatusCodes.Status502BadGateway, "server").ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or HttpRequestException or System.Net.WebSockets.WebSocketException)
            {
                // The browser or the game server is gone.
            }
        }
    }

    private async Task RelaySpectatorFramesAsync(System.Net.WebSockets.WebSocket socket, Stream frames, LiveTarget target, CancellationToken stopping, CancellationToken cancellationToken)
    {
        // The game server ends the view after its own limit; the few seconds more only matter when it doesn't.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(LiveSpectatorLeaseRegistry.MaxDuration + TimeSpan.FromSeconds(15));
        using var sending = new SemaphoreSlim(1, 1);

        // Without this the open view would hold up the end of the program. The browser gets a close message, as when the game server is gone.
        await using var stoppingRegistration = stopping.Register(EndSending).ConfigureAwait(false);
        var listening = ListenAsync();
        var watching = WatchSessionAsync();
        var reason = (Status: System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, Text: "end");
        try
        {
            var header = new byte[5];
            while (await frames.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, stop.Token).ConfigureAwait(false) == header.Length)
            {
                var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1));
                if (length is < 0 or > LiveViewConfig.MaxSpectatorFrameLength)
                {
                    throw new IOException("The game server sent an invalid frame.");
                }

                var payload = new byte[length];
                await frames.ReadExactlyAsync(payload, stop.Token).ConfigureAwait(false);
                await SendAsync(payload, header[0] == (byte)LiveSpectatorFrameKind.Packet
                    ? System.Net.WebSockets.WebSocketMessageType.Binary
                    : System.Net.WebSockets.WebSocketMessageType.Text).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or HttpRequestException or System.Net.WebSockets.WebSocketException)
        {
            reason = (System.Net.WebSockets.WebSocketCloseStatus.EndpointUnavailable, "server");
        }

        // The close message goes out before the listener is stopped: stopping a read aborts the whole connection.
        if (listening.IsCompletedSuccessfully && listening.Result is { } refused)
        {
            reason = refused;
        }
        else if (watching.IsCompletedSuccessfully && watching.Result)
        {
            reason = (System.Net.WebSockets.WebSocketCloseStatus.PolicyViolation, "session_expired");
        }
        else if (stopping.IsCancellationRequested)
        {
            reason = (System.Net.WebSockets.WebSocketCloseStatus.EndpointUnavailable, "server");
        }
        else
        {
            // The view ended by itself, or the game server is gone.
        }

        try
        {
            if (socket.State is System.Net.WebSockets.WebSocketState.Open or System.Net.WebSockets.WebSocketState.CloseReceived)
            {
                using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await socket.CloseOutputAsync(reason.Status, reason.Text, closing.Token).ConfigureAwait(false);
                await Task.WhenAny(listening, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None)).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Net.WebSockets.WebSocketException or IOException)
        {
            // The browser is gone.
        }

        await stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(listening, watching).ConfigureAwait(false);

        async Task SendAsync(byte[] data, System.Net.WebSockets.WebSocketMessageType type)
        {
            await sending.WaitAsync(stop.Token).ConfigureAwait(false);
            try
            {
                await socket.SendAsync(data, type, endOfMessage: true, stop.Token).ConfigureAwait(false);
            }
            finally
            {
                sending.Release();
            }
        }

        // The page may only say "ping"; anything else ends the view. Returns why the view has to end.
        async Task<(System.Net.WebSockets.WebSocketCloseStatus Status, string Text)?> ListenAsync()
        {
            var buffer = new byte[256];
            try
            {
                while (true)
                {
                    var received = await socket.ReceiveAsync(buffer.AsMemory(), stop.Token).ConfigureAwait(false);
                    if (received.MessageType == System.Net.WebSockets.WebSocketMessageType.Close)
                    {
                        await stop.CancelAsync().ConfigureAwait(false);
                        return (System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "closed");
                    }

                    if (!received.EndOfMessage || !IsAllowedSpectatorClientMessage(received.MessageType, buffer.AsSpan(0, received.Count)))
                    {
                        // The view is read-only. Reading stops here, the sending loop closes the connection.
                        EndSending();
                        return (System.Net.WebSockets.WebSocketCloseStatus.PolicyViolation, "read_only");
                    }

                    await SendAsync("{\"type\":\"pong\"}"u8.ToArray(), System.Net.WebSockets.WebSocketMessageType.Text).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or System.Net.WebSockets.WebSocketException or ObjectDisposedException)
            {
                EndSending();
                return null;
            }
        }

        // A sign-out on the website, a password change, or a switched off feature, ends the view as well.
        async Task<bool> WatchSessionAsync()
        {
            var streamRevoked = target.Session.StreamRevokedToken;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            using var wake = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            await using var revokeReg = target.Session.RevokedToken.Register(
                static state =>
                {
                    try { ((CancellationTokenSource)state!).Cancel(); }
                    catch (ObjectDisposedException) { }
                },
                wake).ConfigureAwait(false);
            await using var streamRevokeReg = streamRevoked.Register(
                static state =>
                {
                    try { ((CancellationTokenSource)state!).Cancel(); }
                    catch (ObjectDisposedException) { }
                },
                wake).ConfigureAwait(false);
            try
            {
                while (true)
                {
                    try
                    {
                        if (!await timer.WaitForNextTickAsync(wake.Token).ConfigureAwait(false))
                        {
                            break;
                        }
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                    {
                        // Woken immediately by session revocation.
                    }

                    if (streamRevoked.IsCancellationRequested || !this._sessions.IsStillCurrent(target.Token, target.Session) || !this.IsLiveViewFeatureAllowed(target.RealmKey))
                    {
                        EndSending();
                        return true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The view ended.
            }

            return false;
        }

        // Closing the source ends the reading loop without aborting the connection to the browser.
        void EndSending() => frames.Dispose();
    }

    internal static bool IsAllowedSpectatorClientMessage(System.Net.WebSockets.WebSocketMessageType messageType, ReadOnlySpan<byte> payload)
    {
        if (messageType != System.Net.WebSockets.WebSocketMessageType.Text)
        {
            return false;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(payload.ToArray());
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.TryGetProperty("type", out var typeProp)
                && string.Equals(typeProp.GetString(), "ping", StringComparison.OrdinalIgnoreCase);
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    internal sealed class LiveSpectatorLeaseRegistry(int maxPerCharacter = 2, int maxPerRealm = 50, int maxPerAccount = 2)
    {
        internal static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(10);
        private readonly object _gate = new();
        private readonly Dictionary<string, int> _byRealm = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string Realm, string Character), int> _byCharacter = new(PairComparer.Instance);
        private readonly Dictionary<(string Realm, string Login), int> _byAccount = new(PairComparer.Instance);

        internal bool CanAcquire(string realmKey, string? loginName, string characterName)
        {
            lock (this._gate)
            {
                return this.TryResolveCapacityUnsafe(realmKey, loginName, characterName, out _, out _, out _);
            }
        }

        internal bool TryAcquire(string realmKey, string characterName, out IDisposable? lease)
            => this.TryAcquire(realmKey, null, characterName, out lease);

        internal bool TryAcquire(string realmKey, string? loginName, string characterName, out IDisposable? lease)
        {
            lock (this._gate)
            {
                if (!this.TryResolveCapacityUnsafe(realmKey, loginName, characterName, out var normalizedRealm, out var charKey, out var accountKey))
                {
                    lease = null;
                    return false;
                }

                this._byRealm[normalizedRealm] = this._byRealm.GetValueOrDefault(normalizedRealm) + 1;
                this._byCharacter[charKey] = this._byCharacter.GetValueOrDefault(charKey) + 1;
                if (accountKey is { } activeAccountKey)
                {
                    this._byAccount[activeAccountKey] = this._byAccount.GetValueOrDefault(activeAccountKey) + 1;
                }

                lease = new Lease(this, normalizedRealm, charKey, accountKey);
                return true;
            }
        }

        private bool TryResolveCapacityUnsafe(
            string realmKey,
            string? loginName,
            string characterName,
            out string normalizedRealm,
            out (string Realm, string Character) charKey,
            out (string Realm, string Login)? accountKey)
        {
            if (!LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out normalizedRealm))
            {
                charKey = default;
                accountKey = null;
                return false;
            }

            var normalizedChar = characterName?.Trim() ?? string.Empty;
            var normalizedLogin = string.IsNullOrWhiteSpace(loginName) ? null : loginName.Trim();
            if (normalizedChar.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength
                || (normalizedLogin is not null && normalizedLogin.Length > LiveCharacterViewLimits.MaxLoginNameLength))
            {
                charKey = default;
                accountKey = null;
                return false;
            }

            charKey = (normalizedRealm, normalizedChar);
            accountKey = normalizedLogin is null ? null : (normalizedRealm, normalizedLogin);
            var realmCount = this._byRealm.GetValueOrDefault(normalizedRealm);
            var charCount = this._byCharacter.GetValueOrDefault(charKey);
            var accountCount = accountKey is { } ak ? this._byAccount.GetValueOrDefault(ak) : 0;
            return realmCount < maxPerRealm
                && charCount < maxPerCharacter
                && (accountKey is null || accountCount < maxPerAccount);
        }

        private void Release(string realmKey, (string Realm, string Character) charKey, (string Realm, string Login)? accountKey)
        {
            lock (this._gate)
            {
                if (this._byRealm.TryGetValue(realmKey, out var rc))
                {
                    if (rc <= 1) this._byRealm.Remove(realmKey);
                    else this._byRealm[realmKey] = rc - 1;
                }

                if (this._byCharacter.TryGetValue(charKey, out var cc))
                {
                    if (cc <= 1) this._byCharacter.Remove(charKey);
                    else this._byCharacter[charKey] = cc - 1;
                }

                if (accountKey is { } ak && this._byAccount.TryGetValue(ak, out var ac))
                {
                    if (ac <= 1) this._byAccount.Remove(ak);
                    else this._byAccount[ak] = ac - 1;
                }
            }
        }

        private sealed class PairComparer : IEqualityComparer<(string First, string Second)>
        {
            public static PairComparer Instance { get; } = new();

            public bool Equals((string First, string Second) x, (string First, string Second) y)
                => string.Equals(x.First, y.First, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(x.Second, y.Second, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode((string First, string Second) obj)
                => HashCode.Combine(
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.First),
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Second));
        }

        private sealed class Lease(
            LiveSpectatorLeaseRegistry owner,
            string realmKey,
            (string Realm, string Character) charKey,
            (string Realm, string Login)? accountKey) : IDisposable
        {
            private int _disposed;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref this._disposed, 1) == 0)
                {
                    owner.Release(realmKey, charKey, accountKey);
                }
            }
        }
    }

    // Requested when the program ends: a view which stays open would hold up the end until the server gives up waiting for it.
    private static CancellationToken StoppingToken(HttpContext context)
        => (context.RequestServices?.GetService(typeof(IHostApplicationLifetime)) as IHostApplicationLifetime)?.ApplicationStopping ?? CancellationToken.None;

    // Server-Sent Events of one character: "state" (with the bag only when it changed), "minimap", "loot" and "alert",
    // each only when there is something new, and a keepalive comment every 15 seconds.
    internal async Task LiveStreamAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!IsSseOriginAllowed(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (await this.ResolveLiveTargetAsync(context).ConfigureAwait(false) is not { } target)
        {
            return;
        }

        if (!this._streamLeases.TryAcquire(target.RealmKey, target.Session.LoginName, target.CharacterName, out var lease))
        {
            await AnswerLiveErrorAsync(context, StatusCodes.Status429TooManyRequests, LiveErrorCodes.SpectatorLimitReached).ConfigureAwait(false);
            return;
        }

        var stopping = StoppingToken(context);
        using (lease)
        using (var duration = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping))
        {
            duration.CancelAfter(LiveSpectatorLeaseRegistry.MaxDuration);
            var stream = new LiveEventStream(context.Response);
            try
            {
                var updatePassword = target.Session.AuthMethod == WebsiteAuthMethod.Password ? target.Session.Password : null;
                using (var first = await this.SendLiveRequestAsync(target, "api/website/account/live/update", stream.CreateRequest(target.Session.LoginName, target.CharacterName, updatePassword), duration.Token).ConfigureAwait(false))
                {
                    if (!first.IsSuccessStatusCode)
                    {
                        await AnswerLiveRefusalAsync(context, first).ConfigureAwait(false);
                        return;
                    }

                    using var update = await JsonDocument.ParseAsync(await first.Content.ReadAsStreamAsync(duration.Token).ConfigureAwait(false), cancellationToken: duration.Token).ConfigureAwait(false);
                    context.Response.ContentType = "text/event-stream";
                    await stream.WriteAsync(update.RootElement, duration.Token).ConfigureAwait(false);
                }

                await this.FollowLiveUpdatesAsync(stream, target, duration.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (duration.IsCancellationRequested && !context.RequestAborted.IsCancellationRequested && context.Response.HasStarted)
            {
                try
                {
                    await stream.WriteErrorAsync(stopping.IsCancellationRequested ? "server" : "duration_limit", context.RequestAborted).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException)
                {
                    // The browser is gone.
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
            {
                await AnswerLiveErrorAsync(context, StatusCodes.Status502BadGateway, "server").ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or HttpRequestException)
            {
                // The browser is gone.
            }
        }
    }

    private async Task FollowLiveUpdatesAsync(LiveEventStream stream, LiveTarget target, CancellationToken cancellationToken)
    {
        // A map change or a short restart isn't the end; only then the page has to say that the character is away.
        const int MaxFailedUpdates = 6;
        var failedUpdates = 0;
        using var timer = new PeriodicTimer(LiveUpdateInterval);
        var streamRevoked = target.Session.StreamRevokedToken;
        using var wake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var revokeReg = target.Session.RevokedToken.Register(
            static state =>
            {
                try { ((CancellationTokenSource)state!).Cancel(); }
                catch (ObjectDisposedException) { }
            },
            wake).ConfigureAwait(false);
        await using var streamRevokeReg = streamRevoked.Register(
            static state =>
            {
                try { ((CancellationTokenSource)state!).Cancel(); }
                catch (ObjectDisposedException) { }
            },
            wake).ConfigureAwait(false);
        var updatePassword = target.Session.AuthMethod == WebsiteAuthMethod.Password ? target.Session.Password : null;
        while (true)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(wake.Token).ConfigureAwait(false))
                {
                    return;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Woken immediately by session revocation.
            }

            if (streamRevoked.IsCancellationRequested || !this._sessions.IsStillCurrent(target.Token, target.Session))
            {
                await stream.WriteErrorAsync("session_expired", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!this.IsLiveViewFeatureAllowed(target.RealmKey))
            {
                await stream.WriteErrorAsync(LiveErrorCodes.FeatureNotLicensed, cancellationToken).ConfigureAwait(false);
                return;
            }

            var error = "server";
            try
            {
                using var response = await this.SendLiveRequestAsync(target, "api/website/account/live/update", stream.CreateRequest(target.Session.LoginName, target.CharacterName, updatePassword), cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    using var update = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
                    failedUpdates = 0;
                    await stream.WriteAsync(update.RootElement, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    if (target.Session.AuthMethod == WebsiteAuthMethod.Password)
                    {
                        this._sessions.Remove(target.Token);
                    }

                    await stream.WriteErrorAsync("session_expired", cancellationToken).ConfigureAwait(false);
                    return;
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    error = LiveErrorCodes.CharacterNotFound;
                }
                else if (response.StatusCode == HttpStatusCode.Forbidden)
                {
                    // Switched off by the host, or the VIP of the account ended.
                    await stream.WriteErrorAsync("forbidden", cancellationToken).ConfigureAwait(false);
                    return;
                }
                else
                {
                    // It's tried again.
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException)
            {
                // It's tried again.
            }

            if (++failedUpdates >= MaxFailedUpdates)
            {
                await stream.WriteErrorAsync(error, cancellationToken).ConfigureAwait(false);
                return;
            }
        }
    }

    // Establishes a Google-authenticated HttpOnly website session cookie without forcing a password reset.
    private async Task<IResult> GoogleSessionAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebsiteSessions.IsSameOrigin(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        if (this.HasRejectedAdminAuthHeader(context))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        GoogleSessionRequest? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<GoogleSessionRequest>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        if (body is not null && HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(body.Credential, this.DeveloperHubStateFile, out _))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        var clientId = await this.GoogleClientIdAsync(context.RequestAborted).ConfigureAwait(false);
        if (clientId is null)
        {
            return Results.Json(new { error = "google" }, statusCode: 503);
        }

        var email = body is not null ? await this.VerifyGoogleTokenAsync(body.Credential, clientId, context.RequestAborted).ConfigureAwait(false) : null;
        if (email is null)
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        string? loginName;
        try
        {
            using var found = await http.SendAsync(this.ApiRequest(HttpMethod.Get, $"api/accounts/by-email?email={Uri.EscapeDataString(email)}"), context.RequestAborted).ConfigureAwait(false);
            if (!found.IsSuccessStatusCode)
            {
                return Results.Json(new { error = found.StatusCode == HttpStatusCode.Forbidden ? "blocked" : "login" }, statusCode: (int)found.StatusCode);
            }

            using var document = JsonDocument.Parse(await found.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false));
            var root = document.RootElement;
            if ((root.TryGetProperty("isBot", out var botProp) && botProp.ValueKind == JsonValueKind.True)
                || (root.TryGetProperty("state", out var stateProp)
                    && stateProp.ValueKind == JsonValueKind.String
                    && (string.Equals(stateProp.GetString(), "Banned", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(stateProp.GetString(), "TemporarilyBanned", StringComparison.OrdinalIgnoreCase))))
            {
                return Results.Json(new { error = "blocked" }, statusCode: StatusCodes.Status403Forbidden);
            }

            loginName = root.TryGetProperty("loginName", out var ln) ? ln.GetString()?.Trim() : null;
        }
        catch (Exception error) when (error is HttpRequestException or JsonException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }

        if (loginName is not { Length: > 0 and <= LiveCharacterViewLimits.MaxLoginNameLength })
        {
            return Results.Json(new { error = "login" }, statusCode: 404);
        }

        var token = this._sessions.Create(loginName, string.Empty, WebsiteAuthMethod.Google, DateTimeOffset.UtcNow);
        if (token is null)
        {
            return Results.Json(new { error = "capacity" }, statusCode: 503);
        }

        this._sessions.Remove(context.Request.Cookies[WebsiteSessions.CookieName]);
        WebsiteSessions.SetCookie(context, token);
        return Results.Json(new { authenticated = true, authMethod = "google", loginName });
    }

    // Issues a single-use login ticket for a Google-signed-in account after verifying its Google ID token.
    private async Task<IResult> GoogleTicketAsync(HttpContext context)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        if (this.HasRejectedAdminAuthHeader(context))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        GoogleSignInRequest? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<GoogleSignInRequest>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        if (body is not null && HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(body.Credential, this.DeveloperHubStateFile, out _))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        var clientId = await this.GoogleClientIdAsync(context.RequestAborted).ConfigureAwait(false);
        if (clientId is null)
        {
            return Results.Json(new { error = "google" }, statusCode: 503);
        }

        var email = body is not null ? await this.VerifyGoogleTokenAsync(body.Credential, clientId, context.RequestAborted).ConfigureAwait(false) : null;
        if (email is null)
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        using var found = await http.SendAsync(this.ApiRequest(HttpMethod.Get, $"api/accounts/by-email?email={Uri.EscapeDataString(email)}"), context.RequestAborted).ConfigureAwait(false);
        if (!found.IsSuccessStatusCode)
        {
            return Results.Json(new { error = "login" }, statusCode: (int)found.StatusCode);
        }

        using var document = JsonDocument.Parse(await found.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false));
        var loginName = document.RootElement.GetProperty("loginName").GetString();
        if (string.IsNullOrEmpty(loginName))
        {
            return Results.Json(new { error = "login" }, statusCode: 404);
        }

        try
        {
            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, "api/website/login-ticket/verified", new { loginName }), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private async Task<IResult> GuideFeaturesAsync(HttpContext context)
    {
        var targetBase = this.ResolveSeasonApiBase(context, out var seasonError);
        if (seasonError is not null)
        {
            return seasonError;
        }

        try
        {
            var url = $"{targetBase.TrimEnd('/')}/api/website/guide-features";
            if (this._guideFeatures.TryGetValue(url, out var known) && known.Until > Environment.TickCount64)
            {
                return Results.Content(known.Text, "application/json");
            }

            using var response = await http.GetAsync(url, context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Results.StatusCode((int)response.StatusCode);
            }

            this._guideFeatures[url] = (text, Environment.TickCount64 + (long)TimeSpan.FromSeconds(30).TotalMilliseconds);
            return Results.Content(text, "application/json");
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private async Task<IResult> LauncherInfoAsync(HttpContext context)
    {
        var candidates = new List<string> { options.EffectiveApiBaseUrl };
        foreach (var key in new[]
        {
            HNMO.Interfaces.HnmoSeasonInstance.SeasonSix,
            HNMO.Interfaces.HnmoSeasonInstance.SeasonNine,
            HNMO.Interfaces.HnmoSeasonInstance.Classic,
            HNMO.Interfaces.HnmoSeasonInstance.Arena,
        })
        {
            var url = options.ResolveSecondaryApiBaseUrl?.Invoke(key)
                ?? resolveSecondaryApiBaseUrl?.Invoke(key)
                ?? key switch
            {
                HNMO.Interfaces.HnmoSeasonInstance.SeasonNine => seasonNineApiBaseUrl ?? options.SeasonNineApiBaseUrl?.Invoke(),
                HNMO.Interfaces.HnmoSeasonInstance.Arena => arenaApiBaseUrl ?? options.ArenaApiBaseUrl?.Invoke(),
                HNMO.Interfaces.HnmoSeasonInstance.Classic => classicApiBaseUrl,
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(url) && !candidates.Contains(url, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(url);
            }
        }

        var requestReadiness = context.RequestServices.GetService<RealmReadiness>();
        foreach (var baseUrl in candidates)
        {
            try
            {
                using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Get, "api/website/launcher-info", baseUrl: baseUrl), context.RequestAborted).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.OK && body.StartsWith('{'))
                {
                    context.Response.Headers.CacheControl = "no-store";
                    var merged = this.MergeLauncherInfoJson(body, requestReadiness);
                    return Results.Content(this.WithPhonePlay(merged ?? body, context), "application/json", statusCode: 200);
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException) when (!context.RequestAborted.IsCancellationRequested)
            {
            }
        }

        if (this.TryBuildFallbackLauncherInfoJson(requestReadiness) is { } fallbackJson)
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Content(this.WithPhonePlay(fallbackJson, context), "application/json", statusCode: 200);
        }

        return this.FallbackLauncherInfo(context);
    }

    /// <summary>Adds the addresses for phones which this player may see; the information for launchers is public.</summary>
    private string WithPhonePlay(string json, HttpContext context)
    {
        var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? options.SettingsFilePath
            : HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        try
        {
            if (JsonNode.Parse(json) is JsonObject info)
            {
                PhonePlay.AddTo(info, context, context.Connection.LocalPort, settingsPath);
                return info.ToJsonString();
            }
        }
        catch (JsonException)
        {
            // Not our own answer; it is passed on as it is.
        }

        return json;
    }

    private IResult FallbackLauncherInfo(HttpContext context)
    {
        var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? options.SettingsFilePath
            : HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var hostSettings = HNMO.Interfaces.HostSettingsStore.TryLoad(settingsPath);
        if (hostSettings is null)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }

        var whiteLabelAllowed = HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client", Path.GetDirectoryName(settingsPath));
        var brand = whiteLabelAllowed ? (hostSettings.Brand ?? new HNMO.Interfaces.HostBrandSettings()) : new HNMO.Interfaces.HostBrandSettings();
        var s6Enabled = hostSettings.SeasonSixEnabled;
        var s9Enabled = hostSettings.SeasonNineEnabled;
        var classicEnabled = hostSettings.ClassicEnabled;
        var arenaEnabled = hostSettings.ArenaEnabled
            && HNMO.Interfaces.HnmoSeasonInstance.HasArenaDependencies(s6Enabled, s9Enabled, classicEnabled);

        // The season ports count from Season 6.3's port; the server's own port is the one of the season which runs first.
        var basePort = hostSettings.ConnectServerPort is >= 1 and <= 65535 ? hostSettings.ConnectServerPort : options.ConnectServerPort;
        var connectPort = options.ResolveConnectServerPort?.Invoke()
            ?? HNMO.Interfaces.HnmoSeasonInstance.ConnectPortFor(hostSettings.GetPrimarySeason(), basePort);
        var effectiveReadiness = this.WebReadiness ?? readiness;
        var seasons = new List<object>();
        var anyOnline = false;
        foreach (var (id, defaultName, _) in CanonicalRealms)
        {
            var enabled = id switch
            {
                HNMO.Interfaces.HnmoSeasonInstance.SeasonSix => s6Enabled,
                HNMO.Interfaces.HnmoSeasonInstance.SeasonNine => s9Enabled,
                HNMO.Interfaces.HnmoSeasonInstance.Arena => arenaEnabled,
                HNMO.Interfaces.HnmoSeasonInstance.Classic => classicEnabled,
                _ => false,
            };
            if (!enabled || !hostSettings.IsSeasonVisible(id))
            {
                continue;
            }

            var port = HNMO.Interfaces.HnmoSeasonInstance.ConnectPortFor(id, basePort);
            var online = false;
            if (effectiveReadiness is not null)
            {
                var state = effectiveReadiness.Get(id);
                if (state.ConnectServerPort is >= 1 and <= 65535)
                {
                    port = state.ConnectServerPort;
                }

                online = IsRealmReadyOnline(state);
                if (online)
                {
                    anyOnline = true;
                }
            }

            seasons.Add(new { id, name = defaultName, port, online });
        }

        context.Response.Headers.CacheControl = "no-store";
        var info = JsonSerializer.SerializeToNode(new
        {
            serverId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(brand.EffectiveName))).ToLowerInvariant()[..16],
            name = brand.EffectiveName,
            description = string.IsNullOrWhiteSpace(brand.EffectiveShortDescription) ? "HNMO — Season 6.3, Season 9, Arena, and Classic 0.97d" : brand.EffectiveShortDescription,
            news = Array.Empty<string>(),
            logoUrl = brand.EffectiveWebsiteLogoUrl,
            iconUrl = brand.EffectiveWebsiteIconUrl,
            backgroundUrl = brand.EffectiveWebsiteBackgroundUrl,
            accentColor = brand.AccentColor,
            backgroundColor = brand.BackgroundColor,
            panelColor = brand.PanelColor,
            textColor = brand.TextColor,
            status = anyOnline ? "online" : "offline",
            maintenanceNote = string.Empty,
            playersOnline = 0,
            version = this.ResolveLauncherVersion(null),
            connectPort,
            seasons,
            webPlayUrl = "/account.html#play",
        })!.AsObject();
        PhonePlay.AddTo(info, context, context.Connection.LocalPort, settingsPath);
        return Results.Content(info.ToJsonString(), "application/json", statusCode: 200);
    }

    private string? TryBuildFallbackLauncherInfoJson(RealmReadiness? requestReadiness = null)
    {
        var effectiveReadiness = this.WebReadiness ?? readiness ?? requestReadiness;
        if (effectiveReadiness is null || !effectiveReadiness.All().Any(r => IsRealmReadyOnline(r)))
        {
            return null;
        }

        JsonObject? cached;
        lock (this._launcherInfoGate)
        {
            cached = this._lastGoodLauncherInfo?.DeepClone().AsObject();
        }

        if (cached is null)
        {
            return null;
        }

        cached["description"] ??= string.Empty;
        cached["news"] ??= new JsonArray();
        cached["logoUrl"] ??= string.Empty;
        cached["iconUrl"] ??= string.Empty;
        cached["backgroundUrl"] ??= string.Empty;
        cached["status"] = "offline";
        cached["maintenanceNote"] = string.Empty;
        cached["playersOnline"] = 0;
        cached["webPlayUrl"] ??= "/account.html#play";
        return this.MergeLauncherInfoObject(cached, requestReadiness);
    }

    private string? MergeLauncherInfoJson(string upstreamText, RealmReadiness? requestReadiness = null)
    {
        try
        {
            if (JsonNode.Parse(upstreamText) is not JsonObject payload)
            {
                return null;
            }

            if (payload["serverId"] is JsonValue idVal && idVal.TryGetValue<string>(out var serverId) && !string.IsNullOrWhiteSpace(serverId)
                && payload["name"] is JsonValue nameVal && nameVal.TryGetValue<string>(out var name) && !string.IsNullOrWhiteSpace(name))
            {
                lock (this._launcherInfoGate)
                {
                    this._lastGoodLauncherInfo = payload.DeepClone().AsObject();
                }
            }

            return this.MergeLauncherInfoObject(payload, requestReadiness);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string MergeLauncherInfoObject(JsonObject payload, RealmReadiness? requestReadiness = null)
    {
        var upstreamVersion = payload["version"] is JsonValue uv && uv.TryGetValue<string>(out var uvStr) ? uvStr : null;
        payload["version"] = this.ResolveLauncherVersion(upstreamVersion);

        var fallbackConnectPort = options.EffectiveConnectServerPort is >= 1 and <= 65535 ? options.EffectiveConnectServerPort : 44406;
        var connectPort = ReadPort(payload["connectPort"]) ?? fallbackConnectPort;
        var upstreamById = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        var upstreamOrder = new List<string>();
        if (payload["seasons"] is JsonArray upstreamSeasons)
        {
            foreach (var item in upstreamSeasons)
            {
                if (item is JsonObject obj && obj["id"] is JsonValue idVal && idVal.TryGetValue<string>(out var idStr) && !string.IsNullOrWhiteSpace(idStr))
                {
                    var key = idStr.Trim();
                    upstreamById[key] = obj;
                    upstreamOrder.Add(key);
                }
            }
        }

        var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? options.SettingsFilePath
            : HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var hostSettings = HNMO.Interfaces.HostSettingsStore.TryLoad(settingsPath);
        var effectiveReadiness = this.WebReadiness ?? readiness ?? requestReadiness;
        var readinessStates = effectiveReadiness?.All().ToDictionary(r => r.Realm, StringComparer.OrdinalIgnoreCase);
        var merged = new JsonArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anyOnline = false;

        foreach (var (id, defaultName, offset) in CanonicalRealms)
        {
            if (hostSettings is not null && !hostSettings.IsSeasonVisible(id))
            {
                seen.Add(id);
                continue;
            }

            // Keep disabled host seasons (such as S6.3 on S9-only / Classic-only hosts) hidden when omitted upstream and disabled in readiness.
            var enabledInReadiness = readinessStates is not null && readinessStates.TryGetValue(id, out var readyState) && readyState.Enabled;
            if (upstreamById.Count > 0 && !upstreamById.ContainsKey(id) && !enabledInReadiness)
            {
                continue;
            }

            seen.Add(id);
            upstreamById.TryGetValue(id, out var existing);
            var entry = existing?.DeepClone().AsObject() ?? new JsonObject();
            entry["id"] = id;
            if (entry["name"] is not JsonValue nameVal || !nameVal.TryGetValue<string>(out var existingName) || string.IsNullOrWhiteSpace(existingName))
            {
                entry["name"] = defaultName;
            }

            var defaultPort = connectPort + offset is >= 1 and <= 65535 ? connectPort + offset : 44406 + offset;
            var resolvedPort = ReadPort(entry["port"]) ?? defaultPort;
            var resolvedOnline = entry["online"] is JsonValue onlineVal && onlineVal.TryGetValue<bool>(out var on) && on;

            if (effectiveReadiness is not null)
            {
                var state = readinessStates is not null && readinessStates.TryGetValue(id, out var found)
                    ? found
                    : effectiveReadiness.Get(id);
                if (state.ConnectServerPort is >= 1 and <= 65535)
                {
                    resolvedPort = state.ConnectServerPort;
                }

                resolvedOnline = IsRealmReadyOnline(state);
                entry["state"] = state.State;
            }

            entry["port"] = resolvedPort;
            entry["online"] = resolvedOnline;
            if (resolvedOnline)
            {
                anyOnline = true;
            }

            merged.Add(entry);
        }

        foreach (var key in upstreamOrder)
        {
            if (hostSettings is not null && !hostSettings.IsSeasonVisible(key))
            {
                seen.Add(key);
                continue;
            }

            if (seen.Add(key) && upstreamById.TryGetValue(key, out var extra))
            {
                var clone = extra.DeepClone().AsObject();
                if (clone["online"] is JsonValue extraOn && extraOn.TryGetValue<bool>(out var on) && on)
                {
                    anyOnline = true;
                }

                merged.Add(clone);
            }
        }

        payload["seasons"] = merged;
        if (effectiveReadiness is not null)
        {
            payload["status"] = anyOnline ? "online" : "offline";
        }

        return payload.ToJsonString();
    }

    private string ResolveLauncherVersion(string? upstreamVersion)
    {
        if (TryReadLocalPackageVersion(contentRoot) is { } localVersion)
        {
            return localVersion;
        }

        if (PackageBuildInfo.Running.Version is { Length: > 0 } runningVersion)
        {
            return runningVersion;
        }

        if (!string.IsNullOrWhiteSpace(upstreamVersion))
        {
            return upstreamVersion.Trim();
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 12 && dir is not null; depth++, dir = dir.Parent)
        {
            var versionFile = Path.Combine(dir.FullName, "VERSION");
            if (File.Exists(versionFile))
            {
                var text = File.ReadAllText(versionFile).Trim();
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }
        }

        return typeof(Portal).Assembly.GetName().Version?.ToString(3) ?? "1.0.7";
    }

    private static string? TryReadLocalPackageVersion(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        var candidates = new[]
        {
            Path.GetFullPath(root),
            Path.GetFullPath(Path.Combine(root, "..")),
        };
        foreach (var dir in candidates)
        {
            var versionFile = Path.Combine(dir, "VERSION");
            if (File.Exists(versionFile))
            {
                var text = File.ReadAllText(versionFile).Trim();
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }

            if (PackageBuildInfo.Read(dir).Version is { Length: > 0 } packageVersion)
            {
                return packageVersion;
            }
        }

        return null;
    }

    private static bool IsRealmReadyOnline(RealmReadinessState state) =>
        state.Enabled && (state.WebReady || string.Equals(state.State, ReadinessStates.Ready, StringComparison.OrdinalIgnoreCase));

    private static int? ReadPort(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<int>(out var port) && port is >= 1 and <= 65535 ? port : null;

    private async Task<IResult> DesktopTicketAsync(HttpContext context)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "temporary" }, statusCode: 503);
        }

        if (this.HasRejectedAdminAuthHeader(context))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<Dictionary<string, JsonElement>>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } element && element.GetString() is { } value && value.Length <= maximum ? value.Trim() : string.Empty;

        if (HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(Field("password", 4096), this.DeveloperHubStateFile, out _))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        var loginName = Field("loginName", 10);
        var password = Field("password", 20);
        var serverId = Field("serverId", 64);
        var season = Field("season", 16);
        if (string.IsNullOrEmpty(loginName) || string.IsNullOrEmpty(password) || string.IsNullOrEmpty(serverId) || string.IsNullOrEmpty(season))
        {
            return Results.Json(new { error = "invalid_request" }, statusCode: 400);
        }

        try
        {
            using var verifyResp = await http.SendAsync(this.ApiRequest(HttpMethod.Post, "api/website/login-ticket", new { loginName, password }), context.RequestAborted).ConfigureAwait(false);
            if (!verifyResp.IsSuccessStatusCode)
            {
                var verifyText = await verifyResp.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
                if (verifyResp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && verifyText.StartsWith('{'))
                {
                    return Results.Content(verifyText, "application/json", statusCode: (int)verifyResp.StatusCode);
                }

                return Results.Json(new { error = "login" }, statusCode: 401);
            }

            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, "api/website/login-ticket/desktop", new { loginName, serverId, season }), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private Task<IResult> DesktopTicketRedeemAsync(HttpContext context) =>
        this.ForwardDesktopRedeemAsync(context, "api/website/login-ticket/desktop/redeem", allowWatchSession: false);

    private Task<IResult> DesktopWatchTicketRedeemAsync(HttpContext context) =>
        this.ForwardDesktopRedeemAsync(context, "api/website/login-ticket/watch-redeem", allowWatchSession: true);

    private async Task<IResult> ForwardDesktopRedeemAsync(HttpContext context, string upstreamPath, bool allowWatchSession)
    {
        if (this.HasRejectedAdminAuthHeader(context))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<Dictionary<string, JsonElement>>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } element && element.GetString() is { } value && value.Length <= maximum ? value.Trim() : string.Empty;

        if (HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(Field("ticket", 4096), this.DeveloperHubStateFile, out _))
        {
            return Results.Json(new { error = "login" }, statusCode: 401);
        }

        var payload = new
        {
            loginName = Field("loginName", 10),
            ticket = Field("ticket", 128),
            serverId = Field("serverId", 64),
            season = Field("season", 16),
        };
        string? baseUrlOverride = null;
        string? apiKey = null;
        if (allowWatchSession)
        {
            var seasonResolved = !string.IsNullOrEmpty(payload.season)
                ? this.TryResolveSeasonApiBaseUrl(payload.season, out baseUrlOverride, out var resolvedSeason, out var seasonError)
                : this.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out baseUrlOverride, out resolvedSeason, out seasonError);
            if (!seasonResolved)
            {
                return seasonError!;
            }

            apiKey = this.ResolveApiKeyForSeason(resolvedSeason);
            if (string.IsNullOrEmpty(apiKey))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }
        }

        try
        {
            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, upstreamPath, payload, apiKey: apiKey, baseUrl: baseUrlOverride), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                if (allowWatchSession && response.StatusCode == HttpStatusCode.OK && WebsiteSessions.IsSameOrigin(context))
                {
                    var existingToken = context.Request.Cookies[WebsiteSessions.CookieName];
                    var keepExistingSession = this._sessions.TryGet(existingToken, out var existingSession)
                        && existingSession.AuthMethod is WebsiteAuthMethod.Password or WebsiteAuthMethod.Google;
                    if (!keepExistingSession)
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(text);
                            if (doc.RootElement.ValueKind == JsonValueKind.Object
                                && doc.RootElement.TryGetProperty("loginName", out var loginEl)
                                && loginEl.ValueKind == JsonValueKind.String
                                && loginEl.GetString()?.Trim() is { Length: > 0 } redeemedLogin)
                            {
                                var token = this._sessions.Create(redeemedLogin, string.Empty, WebsiteAuthMethod.DesktopSpectate);
                                if (token is null)
                                {
                                    context.Response.Headers.CacheControl = "no-store";
                                    return Results.Json(
                                        new
                                        {
                                            error = "spectate_pool_full",
                                            messageEn = "Too many people are watching live events right now. Try again shortly.",
                                            messageVi = "Hi\u1EC7n c\u00F3 qu\u00E1 nhi\u1EC1u ng\u01B0\u1EDDi \u0111ang xem tr\u1EF1c ti\u1EBFp s\u1EF1 ki\u1EC7n. Vui l\u00F2ng th\u1EED l\u1EA1i sau.",
                                        },
                                        statusCode: StatusCodes.Status503ServiceUnavailable);
                                }

                                this._sessions.Remove(existingToken);
                                WebsiteSessions.SetCookie(context, token, WebsiteSessions.SpectateIdleLifetime);
                            }
                        }
                        catch (JsonException)
                        {
                        }
                    }
                }

                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    // "Sign in with Google": Google's ID token proves the e-mail address. The game account with that
    // address is found (and may get a new game password), or created with a name and password the player
    // chooses. The game itself still logs in with the account name and password.
    private async Task<IResult> GoogleAsync(HttpContext context, GoogleSignInRequest request)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "Accounts aren't set up yet. Ask the host to finish first-run setup or open the admin panel and use API keys to create an Operator key." }, statusCode: 503);
        }

        if (this.HasRejectedAdminAuthHeader(context)
            || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(request.Credential, this.DeveloperHubStateFile, out _))
        {
            return Results.Json(new { error = "Google didn't confirm the sign-in. Try again." }, statusCode: 401);
        }

        var clientId = await this.GoogleClientIdAsync(context.RequestAborted).ConfigureAwait(false);
        if (clientId is null)
        {
            return Results.Json(new { error = "Google sign-in isn't set up on this server." }, statusCode: 503);
        }

        var email = await this.VerifyGoogleTokenAsync(request.Credential, clientId, context.RequestAborted).ConfigureAwait(false);
        if (email is null)
        {
            return Results.Json(new { error = "Google didn't confirm the sign-in. Try again." }, statusCode: 401);
        }

        using var found = await http.SendAsync(this.ApiRequest(HttpMethod.Get, $"api/accounts/by-email?email={Uri.EscapeDataString(email)}"), context.RequestAborted).ConfigureAwait(false);
        if (found.StatusCode == HttpStatusCode.Conflict)
        {
            return Results.Json(new { error = "Several game accounts use this address. Ask the host." }, statusCode: 409);
        }

        if (found.IsSuccessStatusCode)
        {
            using var document = JsonDocument.Parse(await found.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false));
            var loginName = document.RootElement.GetProperty("loginName").GetString()!;
            var passwordChanged = false;
            if (!string.IsNullOrEmpty(request.NewPassword))
            {
                using var changed = await http.SendAsync(this.ApiRequest(HttpMethod.Put, $"api/accounts/{Uri.EscapeDataString(loginName)}/password", new { password = request.NewPassword, reason = "New game password through Google sign-in on the website" }), context.RequestAborted).ConfigureAwait(false);
                if (!changed.IsSuccessStatusCode)
                {
                    return Results.Json(new { error = "The password needs 3 to 20 letters, digits or symbols." }, statusCode: 400);
                }

                passwordChanged = true;
                this._sessions.OnPasswordChanged(loginName, context.Request.Cookies[WebsiteSessions.CookieName], request.NewPassword);
                logger.LogInformation("Account {Account} set a new password through Google sign-in.", loginName);
            }

            return Results.Json(new { loginName, email, passwordChanged });
        }

        if (found.StatusCode != HttpStatusCode.NotFound)
        {
            return Results.Json(new { error = "The game server didn't answer. Is it running?" }, statusCode: 502);
        }

        if (string.IsNullOrWhiteSpace(request.LoginName) || string.IsNullOrEmpty(request.Password))
        {
            // No account with this address yet: the page asks for a name and a password, then sends them.
            return Results.Json(new { needsAccount = true, email });
        }

        return await this.RegisterAsync(context, new RegisterRequest(request.LoginName.Trim(), request.Password, email, request.LanguageIsoCode)).ConfigureAwait(false);
    }

    // Asks Google whether the ID token is genuine, for this site, unexpired and for a verified address.
    // Never accepts HNMO Hub admin relay assertions or host-link tokens.
    private bool HasRejectedAdminAuthHeader(HttpContext context)
        => context.Request.Headers.TryGetValue("Authorization", out var values)
           && values.Any(v => HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(v, this.DeveloperHubStateFile, out _));

    private async Task<string?> VerifyGoogleTokenAsync(string credential, string clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(credential) || credential.Length > 4096)
        {
            return null;
        }

        if (HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(credential, this.DeveloperHubStateFile, out var rejectReason))
        {
            logger.LogWarning("Rejected host/admin Hub credential in player Google sign-in: {Reason}", rejectReason);
            return null;
        }

        try
        {
            using var response = await http.GetAsync($"{options.GoogleTokenInfoUrl}?id_token={Uri.EscapeDataString(credential)}", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            var root = document.RootElement;
            if (HostVsPlayerAuthGuard.IsAdminJsonClaims(root, out var claimReason))
            {
                logger.LogWarning("Rejected upstream token carrying host/admin claims in player Google sign-in: {Reason}", claimReason);
                return null;
            }
            string Text(string name) => root.TryGetProperty(name, out var value) ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.GetRawText() : string.Empty;
            var issuer = Text("iss");
            var expires = long.TryParse(Text("exp"), out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : DateTimeOffset.MinValue;
            if (Text("aud") != clientId
                || issuer is not ("accounts.google.com" or "https://accounts.google.com")
                || !string.Equals(Text("email_verified"), "true", StringComparison.OrdinalIgnoreCase)
                || expires < DateTimeOffset.UtcNow
                || Text("email") is not { Length: > 3 } email)
            {
                return null;
            }

            return email;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning("Google's token check failed: {Message}", error.Message);
            return null;
        }
    }

    // Gift codes on the account page: the account's name and password are checked by the game server (with the key
    // this computer keeps), which lists the characters or enters the code. Only the fields it needs are passed on.
    private async Task<IResult> GiftCodesAsync(HttpContext context, string action)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        Dictionary<string, string?>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, string?>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) => (body?.GetValueOrDefault(name) ?? string.Empty) is var value && value.Length <= maximum ? value : string.Empty;
        object request = action == "redeem"
            ? new { loginName = Field("loginName", 10), password = Field("password", 20), character = Field("character", 10), code = Field("code", 40), deviceId = Field("deviceId", 36) }
            : new { loginName = Field("loginName", 10), password = Field("password", 20) };
        var apiBase = this.ResolveSeasonApiBase(context, out var disabledError);
        if (disabledError is not null)
        {
            return disabledError;
        }

        try
        {
            if (this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var apiBaseUrl) is { } seasonError)
            {
                return seasonError;
            }

            using var proxyRequest = this.ApiRequest(HttpMethod.Post, $"api/website/gift-codes/{action}", request, baseUrl: apiBaseUrl);
            // Replace, rather than copy, any browser-supplied forwarding headers.
            proxyRequest.Headers.TryAddWithoutValidation("X-HNMO-Client-Address", context.Connection.RemoteIpAddress?.ToString());
            using var response = await http.SendAsync(proxyRequest, context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            logger.LogWarning("Gift codes on the website failed: {Status}", response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    // Resets on the account page: the account's name and password are checked by the game server (with the key this
    // computer keeps), which lists the characters with their resets or does a reset, relife, stat change or the delegated
    // reset switch (changes only while the account is offline). Only the fields it needs are passed on.
    private async Task<IResult> ResetsAsync(HttpContext context, string action)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } element && element.GetString() is { } value && value.Length <= maximum ? value : string.Empty;
        int Points(string name) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.Number } element && element.TryGetInt32(out var value) ? Math.Clamp(value, 0, 1_000_000) : 0;
        object request = action == "action"
            ? new
            {
                loginName = Field("loginName", 10), password = Field("password", 20), character = Field("character", 10), action = Field("action", 20),
                str = Points("str"), agi = Points("agi"), vit = Points("vit"), ene = Points("ene"), cmd = Points("cmd"),
            }
            : new { loginName = Field("loginName", 10), password = Field("password", 20) };
        var apiBase = this.ResolveSeasonApiBase(context, out var disabledError);
        if (disabledError is not null)
        {
            return disabledError;
        }

        try
        {
            if (this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var apiBaseUrl) is { } seasonError)
            {
                return seasonError;
            }

            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, $"api/website/resets/{action}", request, baseUrl: apiBaseUrl), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            logger.LogWarning("Resets on the website failed: {Status}", response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    // Account safety: the visitor's address goes with each call for the login history (the game server can't see it).
    private async Task<IResult> SafetyAsync(HttpContext context, string action)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } element && element.GetString() is { } value && value.Length <= maximum ? value : string.Empty;
        var address = context.Connection.RemoteIpAddress is { } remote ? (remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote).ToString() : string.Empty;
        object request = action switch
        {
            "pin" => new { loginName = Field("loginName", 10), password = Field("password", 20), oldPin = Field("oldPin", 4), newPin = Field("newPin", 4), address },
            "item" => new
            {
                loginName = Field("loginName", 10), password = Field("password", 20),
                itemId = Guid.TryParse(Field("itemId", 40), out var id) ? id : Guid.Empty,
                unlock = body?.GetValueOrDefault("unlock") is { ValueKind: JsonValueKind.True },
                pin = Field("pin", 4), address,
            },
            _ => new { loginName = Field("loginName", 10), password = Field("password", 20), address },
        };
        var apiBase = this.ResolveSeasonApiBase(context, out var disabledError);
        if (disabledError is not null)
        {
            return disabledError;
        }

        try
        {
            if (this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var apiBaseUrl) is { } seasonError)
            {
                return seasonError;
            }

            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, $"api/website/account-safety/{action}", request, baseUrl: apiBaseUrl), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            logger.LogWarning("Account safety on the website failed: {Status}", response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private Task<IResult> ForwardTopUpMilestonesAsync(HttpContext context, string action) =>
        this.ForwardSignedJsonAsync(context, $"api/website/topup-milestones/{action}", "Top-up milestones", allowSecondary: true);

    internal bool TryResolveTargetApiBaseUrl(HttpContext context, bool allowSecondary, out string? baseUrlOverride, out string? resolvedSeason, out IResult? errorResult)
    {
        baseUrlOverride = null;
        resolvedSeason = null;
        errorResult = null;
        if (!allowSecondary || !context.Request.Query.TryGetValue("season", out var seasonValues) || seasonValues.Count == 0)
        {
            return true;
        }

        if (seasonValues.Count > 1)
        {
            errorResult = Results.Json(new { error = "invalid-season" }, statusCode: 400);
            return false;
        }

        return this.TryResolveSeasonApiBaseUrl(seasonValues[0], out baseUrlOverride, out resolvedSeason, out errorResult);
    }

    private bool TryResolveSeasonApiBaseUrl(string? rawSeason, out string? baseUrlOverride, out string? resolvedSeason, out IResult? errorResult)
    {
        baseUrlOverride = null;
        resolvedSeason = null;
        errorResult = null;

        var raw = rawSeason?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return true;
        }

        var canonical = raw.ToLowerInvariant() switch
        {
            "s6" or "season6" or "season-6" or "season6.3" => HnmoSeasonInstance.SeasonSix,
            "s9" or "season9" or "season-9" => HnmoSeasonInstance.SeasonNine,
            "arena" => HnmoSeasonInstance.Arena,
            "classic" or "classic0.97d" or "0.97d" => HnmoSeasonInstance.Classic,
            _ => null,
        };
        if (canonical is null)
        {
            errorResult = Results.Json(new { error = "invalid-season" }, statusCode: 400);
            return false;
        }

        resolvedSeason = canonical;
        if (canonical == HnmoSeasonInstance.SeasonSix)
        {
            if (options.ResolveSecondaryApiBaseUrl is { } s6Resolver)
            {
                var s6Url = s6Resolver(HnmoSeasonInstance.SeasonSix);
                if (string.IsNullOrWhiteSpace(s6Url)
                    || !Uri.TryCreate(s6Url, UriKind.Absolute, out var s6Uri)
                    || s6Uri.Scheme is not ("http" or "https"))
                {
                    errorResult = Results.NotFound(new { error = "season-not-connected", season = HnmoSeasonInstance.SeasonSix });
                    return false;
                }

                baseUrlOverride = s6Url;
                return true;
            }

            if (options.ResolveApiBaseUrl is not null)
            {
                errorResult = Results.NotFound(new { error = "season-not-connected", season = HnmoSeasonInstance.SeasonSix });
                return false;
            }

            return true;
        }

        var candidate = this.ResolveSecondaryBaseUrlCandidate(canonical);

        if (string.IsNullOrWhiteSpace(candidate)
            || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            errorResult = Results.NotFound(new { error = "season-not-connected", season = canonical });
            return false;
        }

        baseUrlOverride = candidate;
        return true;
    }

    private string? ResolveSecondaryBaseUrlCandidate(string canonical)
    {
        var candidate = options.ResolveSecondaryApiBaseUrl?.Invoke(canonical)
            ?? resolveSecondaryApiBaseUrl?.Invoke(canonical);
        if (string.IsNullOrWhiteSpace(candidate) && options.SecondaryApiBaseUrls is not null)
        {
            candidate = options.SecondaryApiBaseUrls
                .FirstOrDefault(pair => string.Equals(pair.Key, canonical, StringComparison.OrdinalIgnoreCase))
                .Value;
        }

        if (string.IsNullOrWhiteSpace(candidate) && options.ResolveSecondaryApiBaseUrl is null && resolveSecondaryApiBaseUrl is null)
        {
            candidate = canonical switch
            {
                HnmoSeasonInstance.SeasonNine => options.SeasonNineApiBaseUrl?.Invoke(),
                HnmoSeasonInstance.Arena => options.ArenaApiBaseUrl?.Invoke(),
                HnmoSeasonInstance.Classic => options.ClassicApiBaseUrl?.Invoke(),
                _ => null,
            };
        }

        return candidate;
    }

    private string? ResolveApiKeyForBaseUrl(string? baseUrl)
    {
        var target = string.IsNullOrWhiteSpace(baseUrl) ? options.EffectiveApiBaseUrl : baseUrl;
        if (!string.IsNullOrWhiteSpace(target))
        {
            var normalized = target.Trim().TrimEnd('/');
            foreach (var season in new[] { HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic })
            {
                var candidate = this.ResolveSecondaryBaseUrlCandidate(season);
                if (!string.IsNullOrWhiteSpace(candidate)
                    && string.Equals(candidate.Trim().TrimEnd('/'), normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return this.ResolveApiKeyForSeason(season);
                }
            }
        }

        return this.ApiKey;
    }

    internal string? ResolveApiKeyForSeason(string? canonicalSeason)
    {
        if (!string.IsNullOrWhiteSpace(canonicalSeason) && canonicalSeason != HnmoSeasonInstance.SeasonSix)
        {
            var candidate = options.ResolveSecondaryApiKey?.Invoke(canonicalSeason);
            if (string.IsNullOrWhiteSpace(candidate) && options.SecondaryApiKeys is not null)
            {
                candidate = options.SecondaryApiKeys
                    .FirstOrDefault(pair => string.Equals(pair.Key, canonicalSeason, StringComparison.OrdinalIgnoreCase))
                    .Value;
            }

            if (!string.IsNullOrWhiteSpace(candidate))
            {
                var trimmed = candidate.Trim();
                if (WebsiteKeyFile.IsHeaderSafe(trimmed))
                {
                    return trimmed;
                }
            }
        }

        return this.ApiKey;
    }

    /// <summary>
    /// Resolves a per-season API key from the season's own save folder (<c>save/s9/api-key.txt</c>,
    /// <c>save/arena/api-key.txt</c>, <c>save/classic/api-key.txt</c>) when present and header-safe.
    /// Returns <c>null</c> when no per-season file exists so <see cref="PortalOptions.SecondaryApiKeys"/>
    /// or the primary key file can apply as fallback.
    /// </summary>
    /// <summary>
    /// Maps a default <c>../save</c> or <c>../save/...</c> path to the real root <c>save/</c> folder when running
    /// inside a tidy 1.1.0 layout (<c>&lt;root&gt;/app/web/</c>). Leaves flat 1.0.9 paths and custom paths unchanged.
    /// </summary>
    internal static string ResolveSaveRelativePath(string contentRoot, string? tidyDataDir, string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(tidyDataDir) || string.IsNullOrWhiteSpace(configuredPath))
        {
            return configuredPath;
        }

        var trimmed = configuredPath.Trim().Replace('\\', '/');
        if (string.Equals(trimmed, "../save", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetRelativePath(contentRoot, tidyDataDir);
        }

        const string prefix = "../save/";
        if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetRelativePath(contentRoot, Path.Combine(tidyDataDir, trimmed[prefix.Length..]));
        }

        return configuredPath;
    }

    /// <summary>Reads the per-season website API key file next to the primary key (for <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    /// <param name="season">Raw or canonical season key.</param>
    /// <param name="options">Portal options supplying <see cref="PortalOptions.ApiKeyFile"/>.</param>
    /// <param name="contentRoot">Bridge content root directory.</param>
    /// <returns>The trimmed per-season API key, or <c>null</c>.</returns>
    internal static string? ResolveSecondaryApiKeyFile(string? season, PortalOptions options, string contentRoot)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var canonical) || canonical == HnmoSeasonInstance.SeasonSix)
        {
            return null;
        }

        var primaryKeyPath = Path.GetFullPath(Path.Combine(contentRoot, options.ApiKeyFile));
        var seasonKeyPath = HnmoSeasonInstance.SaveFileFor(canonical, primaryKeyPath);
        return string.Equals(seasonKeyPath, primaryKeyPath, StringComparison.OrdinalIgnoreCase)
            ? null
            : ReadValidKey(seasonKeyPath);
    }

    internal async Task<IResult> AfkCompanionStatusAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!this._sessions.TryGet(context.Request.Cookies[WebsiteSessions.CookieName], out var session))
        {
            return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        if (session.AuthMethod == WebsiteAuthMethod.DesktopSpectate)
        {
            return Results.Json(new { error = "forbidden" }, statusCode: StatusCodes.Status403Forbidden);
        }

        if (!this.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out _, out var resolvedSeason, out var seasonError))
        {
            return seasonError!;
        }

        if (string.IsNullOrEmpty(this.ResolveApiKeyForSeason(resolvedSeason)))
        {
            return Results.Json(new { enabled = false, feature = "mobile_afk_companion" }, statusCode: StatusCodes.Status200OK);
        }

        try
        {
            var result = await this.ForwardWebsiteGetAsync(context, "portal/afk-companion/status", requireSession: true).ConfigureAwait(false);
            if (result is IStatusCodeHttpResult statusResult && statusResult.StatusCode is StatusCodes.Status502BadGateway or StatusCodes.Status503ServiceUnavailable)
            {
                return Results.Json(new { enabled = false, feature = "mobile_afk_companion" }, statusCode: StatusCodes.Status200OK);
            }

            return result;
        }
        catch
        {
            return Results.Json(new { enabled = false, feature = "mobile_afk_companion" }, statusCode: StatusCodes.Status200OK);
        }
    }

    internal async Task<IResult> ForwardWebsiteGetAsync(HttpContext context, string apiPath, bool requireSession)
    {
        context.Response.Headers.CacheControl = "no-store";
        WebsiteSessions.Session? session = null;
        if (requireSession && !this._sessions.TryGet(context.Request.Cookies[WebsiteSessions.CookieName], out session))
        {
            return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        if (requireSession && session is not null && session.AuthMethod == WebsiteAuthMethod.DesktopSpectate)
        {
            return Results.Json(new { error = "forbidden" }, statusCode: StatusCodes.Status403Forbidden);
        }

        if (!this.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var baseUrlOverride, out var resolvedSeason, out var seasonError))
        {
            return seasonError!;
        }

        var effectiveApiKey = this.ResolveApiKeyForSeason(resolvedSeason);
        if (requireSession && string.IsNullOrEmpty(effectiveApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        var targetBaseUrl = baseUrlOverride ?? options.EffectiveApiBaseUrl;
        var upstreamPath = context.Request.QueryString.HasValue
            ? apiPath + context.Request.QueryString.Value
            : apiPath;

        try
        {
            using var outbound = this.ApiRequest(HttpMethod.Get, upstreamPath, apiKey: effectiveApiKey, baseUrl: targetBaseUrl);

            // The game server limits each visitor; without the address, all visitors of the website would share one limit.
            outbound.Headers.TryAddWithoutValidation("X-HNMO-Client-Address", context.Connection.RemoteIpAddress?.ToString());
            if (session is not null)
            {
                outbound.Headers.TryAddWithoutValidation("X-HNMO-Player-Login", session.LoginName);
                outbound.Headers.TryAddWithoutValidation(WebsiteSessions.AuthMethodHeaderName, WebsiteSessions.AuthMethodHeaderValue(session.AuthMethod));
                outbound.Headers.TryAddWithoutValidation(WebsiteSessions.SessionIdHeaderName, session.Id);
            }

            using var response = await http.SendAsync(outbound, context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.OK
                or HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
                or HttpStatusCode.NotFound
                or HttpStatusCode.Conflict
                or HttpStatusCode.TooManyRequests
                or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return Results.StatusCode(StatusCodes.Status304NotModified);
            }

            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    internal Task<IResult> ForwardWebsitePutJsonAsync(HttpContext context, string apiPath, string label)
        => this.ForwardWebsiteJsonAsync(context, HttpMethod.Put, apiPath, label);

    internal async Task<IResult> ForwardWebsiteJsonAsync(HttpContext context, HttpMethod method, string apiPath, string label)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebsiteSessions.IsSameOrigin(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!this._sessions.TryGet(context.Request.Cookies[WebsiteSessions.CookieName], out var session))
        {
            return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        if (session.AuthMethod == WebsiteAuthMethod.DesktopSpectate)
        {
            return Results.Json(new { error = "forbidden" }, statusCode: StatusCodes.Status403Forbidden);
        }

        if (!this.TryResolveTargetApiBaseUrl(context, allowSecondary: true, out var baseUrlOverride, out var resolvedSeason, out var seasonError))
        {
            return seasonError!;
        }

        var effectiveApiKey = this.ResolveApiKeyForSeason(resolvedSeason);
        if (string.IsNullOrEmpty(effectiveApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        var targetBaseUrl = baseUrlOverride ?? options.EffectiveApiBaseUrl;
        var upstreamPath = context.Request.QueryString.HasValue
            ? apiPath + context.Request.QueryString.Value
            : apiPath;

        JsonElement? body = null;
        if (method != HttpMethod.Delete || context.Request.ContentLength is > 0)
        {
            try
            {
                body = await context.Request.ReadFromJsonAsync<JsonElement>(context.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException)
            {
                return Results.Json(new { error = "request" }, statusCode: 400);
            }
        }

        try
        {
            using var outbound = this.ApiRequest(method, upstreamPath, body, apiKey: effectiveApiKey, baseUrl: targetBaseUrl);
            outbound.Headers.TryAddWithoutValidation("X-HNMO-Player-Login", session.LoginName);
            outbound.Headers.TryAddWithoutValidation(WebsiteSessions.AuthMethodHeaderName, WebsiteSessions.AuthMethodHeaderValue(session.AuthMethod));
            outbound.Headers.TryAddWithoutValidation(WebsiteSessions.SessionIdHeaderName, session.Id);

            using var response = await http.SendAsync(outbound, context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.OK
                or HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
                or HttpStatusCode.NotFound
                or HttpStatusCode.Conflict
                or HttpStatusCode.TooManyRequests
                or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            logger.LogWarning("{Feature} on the website failed: {Status}", label, response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    internal async Task<IResult> ForwardSignedJsonAsync(HttpContext context, string apiPath, string label, bool allowSecondary = false)
    {
        if (!this.TryResolveTargetApiBaseUrl(context, allowSecondary, out var baseUrlOverride, out var resolvedSeason, out var seasonError))
        {
            return seasonError!;
        }

        var effectiveApiKey = allowSecondary ? this.ResolveApiKeyForSeason(resolvedSeason) : this.ApiKey;
        if (string.IsNullOrEmpty(effectiveApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        JsonElement body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<JsonElement>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        var targetBaseUrl = baseUrlOverride ?? options.EffectiveApiBaseUrl;
        if (!allowSecondary)
        {
            targetBaseUrl = this.ResolveSeasonApiBase(context, out var disabledError);
            if (disabledError is not null)
            {
                return disabledError;
            }
        }

        try
        {
            HttpRequestMessage CreateRequest(string? apiKey)
            {
                var outbound = this.ApiRequest(HttpMethod.Post, apiPath, body, apiKey: apiKey, baseUrl: targetBaseUrl);
                if (context.Request.Headers.TryGetValue(WebsiteSessions.AuthMethodHeaderName, out var authMethodVals)
                    && authMethodVals.FirstOrDefault() is { Length: > 0 } authMethod)
                {
                    outbound.Headers.TryAddWithoutValidation(WebsiteSessions.AuthMethodHeaderName, authMethod);
                }

                if (context.Request.Headers.TryGetValue(WebsiteSessions.SessionIdHeaderName, out var sessionIdVals)
                    && sessionIdVals.FirstOrDefault() is { Length: > 0 } sessionId)
                {
                    outbound.Headers.TryAddWithoutValidation(WebsiteSessions.SessionIdHeaderName, sessionId);
                }

                return outbound;
            }

            using var response = await http.SendAsync(CreateRequest(effectiveApiKey), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            var activeResponse = response;
            HttpResponseMessage? fallbackResponse = null;
            try
            {
                if (IsUpstreamKeyRejected(activeResponse, text)
                    && !string.IsNullOrEmpty(this.ApiKey)
                    && !string.Equals(effectiveApiKey, this.ApiKey, StringComparison.Ordinal))
                {
                    fallbackResponse = await http.SendAsync(CreateRequest(this.ApiKey), context.RequestAborted).ConfigureAwait(false);
                    activeResponse = fallbackResponse;
                    text = await activeResponse.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
                }

                if (IsUpstreamKeyRejected(activeResponse, text))
                {
                    return Results.Json(new { error = "temporary" }, statusCode: 503);
                }

                if (activeResponse.StatusCode is HttpStatusCode.OK
                    or HttpStatusCode.Unauthorized
                    or HttpStatusCode.Forbidden
                    or HttpStatusCode.NotFound
                    or HttpStatusCode.Conflict
                    or HttpStatusCode.TooManyRequests
                    or HttpStatusCode.BadRequest && text.StartsWith('{'))
                {
                    context.Response.Headers.CacheControl = "no-store";
                    return Results.Content(text, "application/json", statusCode: (int)activeResponse.StatusCode);
                }

                logger.LogWarning("{Feature} on the website failed: {Status}", label, activeResponse.StatusCode);
                return Results.Json(new { error = "server" }, statusCode: 502);
            }
            finally
            {
                fallbackResponse?.Dispose();
            }
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private async Task<IResult> ForwardLuckyNumberAsync(HttpContext context, string action)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Str(string key, int max) =>
            body?.GetValueOrDefault(key) is { ValueKind: JsonValueKind.String } el && el.GetString() is { } s && s.Length <= max ? s : string.Empty;
        var number = body?.GetValueOrDefault("number") is { ValueKind: JsonValueKind.Number } numEl && numEl.TryGetInt32(out var n) ? n : 0;
        object payload = action == "pick"
            ? new { loginName = Str("loginName", 10), password = Str("password", 20), number }
            : new { loginName = Str("loginName", 10), password = Str("password", 20) };

        var apiBase = this.ResolveSeasonApiBase(context, out var disabledError);
        if (disabledError is not null)
        {
            return disabledError;
        }

        try
        {
            if (this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var apiBaseUrl) is { } seasonError)
            {
                return seasonError;
            }

            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, $"api/website/lucky-number/{action}", payload, baseUrl: apiBaseUrl), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            logger.LogWarning("Lucky number portal call {Action} failed: {Status}", action, response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private async Task<IResult> MarketAsync(HttpContext context, string action)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } element && element.GetString() is { } value && value.Length <= maximum ? value : string.Empty;
        object request = action == "account"
            ? new { loginName = Field("loginName", 10), password = Field("password", 20) }
            : new { loginName = Field("loginName", 10), password = Field("password", 20), listingId = Field("listingId", 40) };
        var apiBase = this.ResolveSeasonApiBase(context, out var disabledError);
        if (disabledError is not null)
        {
            return disabledError;
        }

        try
        {
            if (this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var apiBaseUrl) is { } seasonError)
            {
                return seasonError;
            }

            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, $"api/website/market/{action}", request, baseUrl: apiBaseUrl), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            logger.LogWarning("Item market on the website failed: {Status}", response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private async Task<IResult> EscrowAsync(HttpContext context, string action)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } element && element.GetString() is { } value && value.Length <= maximum ? value : string.Empty;
        object request = action switch
        {
            "account" => new { loginName = Field("loginName", 10), password = Field("password", 20) },
            "direct/receipt" => new
            {
                loginName = Field("loginName", 10),
                password = Field("password", 20),
                contractId = Field("contractId", 40),
                receiptMime = Field("receiptMime", 40),
                receiptBase64 = Field("receiptBase64", 800_000),
                note = Field("note", 200),
            },
            _ => new { loginName = Field("loginName", 10), password = Field("password", 20), contractId = Field("contractId", 40) },
        };
        var apiBase = this.ResolveSeasonApiBase(context, out var disabledError);
        if (disabledError is not null)
        {
            return disabledError;
        }

        try
        {
            if (this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var apiBaseUrl) is { } seasonError)
            {
                return seasonError;
            }

            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, $"api/website/escrow/{action}", request, baseUrl: apiBaseUrl), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            logger.LogWarning("Escrow website portal call {Action} failed: {Status}", action, response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }

    private async Task<IResult> JewelBankAsync(HttpContext context, string action)
    {
        if (string.IsNullOrEmpty(this.ApiKey))
        {
            return Results.Json(new { error = "setup" }, statusCode: 503);
        }

        Dictionary<string, JsonElement>? body;
        try
        {
            body = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return Results.Json(new { error = "request" }, statusCode: 400);
        }

        string Field(string name, int maximum) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.String } element && element.GetString() is { } value && value.Length <= maximum ? value : string.Empty;
        int IntField(string name) =>
            body?.GetValueOrDefault(name) is { ValueKind: JsonValueKind.Number } element && element.TryGetInt32(out var val) ? val : 1;

        object request = action switch
        {
            "withdraw" => new { loginName = Field("loginName", 10), password = Field("password", 20), jewelKey = Field("jewelKey", 24), quantity = IntField("quantity") },
            "clear-master" => new { loginName = Field("loginName", 10), password = Field("password", 20), character = Field("character", 20) },
            _ => new { loginName = Field("loginName", 10), password = Field("password", 20) },
        };
        var apiBase = this.ResolveSeasonApiBase(context, out var disabledError);
        if (disabledError is not null)
        {
            return disabledError;
        }

        try
        {
            if (this.TryResolveSeasonBaseUrl(context, allowSecondary: true, out var apiBaseUrl) is { } seasonError)
            {
                return seasonError;
            }

            using var response = await http.SendAsync(this.ApiRequest(HttpMethod.Post, $"api/website/jewel-bank/{action}", request, baseUrl: apiBaseUrl), context.RequestAborted).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(context.RequestAborted).ConfigureAwait(false);
            if (IsUpstreamKeyRejected(response, text))
            {
                return Results.Json(new { error = "temporary" }, statusCode: 503);
            }

            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest && text.StartsWith('{'))
            {
                context.Response.Headers.CacheControl = "no-store";
                return Results.Content(text, "application/json", statusCode: (int)response.StatusCode);
            }

            logger.LogWarning("Jewel Bank on the website failed: {Status}", response.StatusCode);
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Json(new { error = "server" }, statusCode: 502);
        }
    }
}
