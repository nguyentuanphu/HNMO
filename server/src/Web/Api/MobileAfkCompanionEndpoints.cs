// <copyright file="MobileAfkCompanionEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Maps Mobile AFK Companion endpoints (<c>MAFK-AE-01</c>):
/// <c>GET /portal/afk-companion/status</c> and <c>POST /portal/afk-companion/action</c>.
/// </summary>
public static class MobileAfkCompanionEndpoints
{
    /// <summary>Hub feature policy switch key (DEFAULT OFF, fail-closed).</summary>
    public const string FeatureSwitchKey = "mobile_afk_companion";

    /// <summary>Supported remote quick action names.</summary>
    public static readonly IReadOnlySet<string> SupportedActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "ToggleAutoPlay",
        "SafeTown",
        "ToggleOffLevel",
        "SwitchLootFilter",
    };

    /// <summary>Supported AFK companion alert types.</summary>
    public static readonly IReadOnlySet<string> SupportedAlertTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "death",
        "bag_full",
        "low_potions",
        "rare_drop",
        "upcoming_event",
    };

    /// <summary>Registers <see cref="IAfkCompanionProvider"/> and <see cref="MobileAfkCompanionService"/>.</summary>
    public static IServiceCollection AddMobileAfkCompanionServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IAfkCompanionProvider>(sp =>
            new GameServerAfkCompanionProvider(sp.GetService<IDictionary<int, IGameServer>>() ?? new Dictionary<int, IGameServer>()));
        services.TryAddSingleton<MobileAfkCompanionService>();
        return services;
    }

    /// <summary>Maps <c>/portal/afk-companion/status</c> and <c>/portal/afk-companion/action</c>.</summary>
    public static IEndpointRouteBuilder MapMobileAfkCompanionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/portal/afk-companion/status", HandleGetStatusAsync)
            .AllowAnonymous();

        endpoints.MapPost("/portal/afk-companion/action", HandlePostActionAsync)
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet("/portal/afk-companion/loot-filters", HandleGetLootFiltersAsync)
            .AllowAnonymous();

        endpoints.MapPost("/portal/afk-companion/loot-filters", HandleSaveLootFilterAsync)
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapDelete("/portal/afk-companion/loot-filters", HandleDeleteLootFilterAsync)
            .AllowAnonymous()
            .DisableAntiforgery();

        return endpoints;
    }

    /// <summary>Handles <c>GET /portal/afk-companion/status</c>.</summary>
    public static async Task<IResult> HandleGetStatusAsync(
        HttpContext httpContext,
        MobileAfkCompanionService service,
        string? realm = null,
        string? character = null)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        var (ok, accountKey, claimCharacter) = await TryAuthenticatePlayerAsync(httpContext).ConfigureAwait(false);
        if (!ok)
        {
            return Results.Json(new AfkCompanionErrorDto { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var outcome = await service.GetStatusAsync(
            realm,
            accountKey,
            claimCharacter,
            character,
            httpContext.RequestAborted).ConfigureAwait(false);

        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.StatusPayload is not null)
        {
            return Results.Json(outcome.StatusPayload, statusCode: StatusCodes.Status200OK);
        }

        return Results.Json(
            outcome.ErrorPayload ?? new AfkCompanionErrorDto { Error = "unavailable" },
            statusCode: outcome.StatusCode);
    }

    /// <summary>Handles <c>POST /portal/afk-companion/action</c>.</summary>
    public static async Task<IResult> HandlePostActionAsync(
        HttpContext httpContext,
        MobileAfkCompanionService service,
        AfkQuickActionRequestDto? request)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        if (!IsSameOriginRequest(httpContext.Request))
        {
            return Results.Json(new AfkCompanionErrorDto { Error = "csrf_rejected" }, statusCode: StatusCodes.Status403Forbidden);
        }

        var (ok, accountKey, claimCharacter) = await TryAuthenticatePlayerAsync(httpContext).ConfigureAwait(false);
        if (!ok)
        {
            return Results.Json(new AfkCompanionErrorDto { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var outcome = await service.ExecuteQuickActionAsync(
            accountKey,
            claimCharacter,
            request,
            httpContext.RequestAborted).ConfigureAwait(false);

        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.ActionPayload is not null)
        {
            return Results.Json(outcome.ActionPayload, statusCode: StatusCodes.Status200OK);
        }

        return Results.Json(
            outcome.ErrorPayload ?? new AfkCompanionErrorDto { Error = "invalid_request" },
            statusCode: outcome.StatusCode);
    }

    /// <summary>Handles <c>GET /portal/afk-companion/loot-filters</c>.</summary>
    public static async Task<IResult> HandleGetLootFiltersAsync(
        HttpContext httpContext,
        MobileAfkCompanionService service,
        string? realm = null,
        string? character = null)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        var (ok, accountKey, claimCharacter) = await TryAuthenticatePlayerAsync(httpContext).ConfigureAwait(false);
        if (!ok)
        {
            return Results.Json(new AfkCompanionErrorDto { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var outcome = await service.GetLootFiltersAsync(realm, accountKey, claimCharacter, character, httpContext.RequestAborted).ConfigureAwait(false);
        return outcome.StatusCode == StatusCodes.Status200OK && outcome.LootFiltersPayload is not null
            ? Results.Json(outcome.LootFiltersPayload, statusCode: StatusCodes.Status200OK)
            : Results.Json(outcome.ErrorPayload ?? new AfkCompanionErrorDto { Error = "unavailable" }, statusCode: outcome.StatusCode);
    }

    /// <summary>Handles <c>POST /portal/afk-companion/loot-filters</c>.</summary>
    public static async Task<IResult> HandleSaveLootFilterAsync(
        HttpContext httpContext,
        MobileAfkCompanionService service,
        AfkSaveLootFilterRequestDto? request)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        if (!IsSameOriginRequest(httpContext.Request))
        {
            return Results.Json(new AfkCompanionErrorDto { Error = "csrf_rejected" }, statusCode: StatusCodes.Status403Forbidden);
        }

        var (ok, accountKey, claimCharacter) = await TryAuthenticatePlayerAsync(httpContext).ConfigureAwait(false);
        if (!ok)
        {
            return Results.Json(new AfkCompanionErrorDto { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var outcome = await service.SaveLootFilterAsync(accountKey, claimCharacter, request, httpContext.RequestAborted).ConfigureAwait(false);
        return outcome.StatusCode == StatusCodes.Status200OK && outcome.LootFiltersPayload is not null
            ? Results.Json(outcome.LootFiltersPayload, statusCode: StatusCodes.Status200OK)
            : Results.Json(outcome.ErrorPayload ?? new AfkCompanionErrorDto { Error = "invalid_request" }, statusCode: outcome.StatusCode);
    }

    /// <summary>Handles <c>DELETE /portal/afk-companion/loot-filters</c>.</summary>
    public static async Task<IResult> HandleDeleteLootFilterAsync(
        HttpContext httpContext,
        MobileAfkCompanionService service,
        string? realm = null,
        string? character = null,
        string? name = null)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        if (!IsSameOriginRequest(httpContext.Request))
        {
            return Results.Json(new AfkCompanionErrorDto { Error = "csrf_rejected" }, statusCode: StatusCodes.Status403Forbidden);
        }

        var (ok, accountKey, claimCharacter) = await TryAuthenticatePlayerAsync(httpContext).ConfigureAwait(false);
        if (!ok)
        {
            return Results.Json(new AfkCompanionErrorDto { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var outcome = await service.DeleteLootFilterAsync(realm, accountKey, claimCharacter, character, name, httpContext.RequestAborted).ConfigureAwait(false);
        return outcome.StatusCode == StatusCodes.Status200OK && outcome.LootFiltersPayload is not null
            ? Results.Json(outcome.LootFiltersPayload, statusCode: StatusCodes.Status200OK)
            : Results.Json(outcome.ErrorPayload ?? new AfkCompanionErrorDto { Error = "invalid_request" }, statusCode: outcome.StatusCode);
    }

    private static bool IsSameOriginRequest(HttpRequest request)
    {
        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var fetchSite)
            && string.Equals(fetchSite.ToString(), "cross-site", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (request.Headers.TryGetValue("Origin", out var originHeader)
            && !string.IsNullOrWhiteSpace(originHeader.ToString()))
        {
            return IsMatchingHost(request, originHeader.ToString());
        }

        if (request.Headers.TryGetValue("Referer", out var refererHeader)
            && !string.IsNullOrWhiteSpace(refererHeader.ToString()))
        {
            return IsMatchingHost(request, refererHeader.ToString());
        }

        // A cookie-authenticated request without Origin, Referer, or Sec-Fetch-Site is refused (CSRF fail-closed).
        if (request.Cookies.Count > 0 || request.Headers.ContainsKey("Cookie"))
        {
            return false;
        }

        // Non-browser callers / unit tests without cookies, Origin, Referer, or cross-site Sec-Fetch-Site.
        return true;
    }

    private static bool IsMatchingHost(HttpRequest request, string headerUrl)
    {
        if (!Uri.TryCreate(headerUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return request.Host.HasValue
            && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }

    private static async ValueTask<(bool Ok, string AccountKey, string? CharacterName)> TryAuthenticatePlayerAsync(HttpContext httpContext)
    {
        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated != true
            && (httpContext.Request.Headers.ContainsKey("X-Api-Key") || httpContext.Request.Headers.ContainsKey("Authorization")))
        {
            // Minimal API endpoints mapped with AllowAnonymous() only run the default cookie scheme;
            // explicitly authenticate the bridge's HNMO.ApiKey scheme when an API key header is present.
            var authService = httpContext.RequestServices?.GetService<IAuthenticationService>();
            if (authService is not null)
            {
                var apiKeyResult = await authService.AuthenticateAsync(httpContext, "HNMO.ApiKey").ConfigureAwait(false);
                if (apiKeyResult.Succeeded && apiKeyResult.Principal?.Identity?.IsAuthenticated == true)
                {
                    user = apiKeyResult.Principal;
                }
            }
        }

        if (user?.Identity?.IsAuthenticated != true)
        {
            return (false, string.Empty, null);
        }

        // Requests forwarded from the website bridge authenticate via X-Api-Key ("HNMO.ApiKey")
        // and carry the verified player session login in X-HNMO-Player-Login.
        // Without the website API key, X-HNMO-Player-Login is never trusted.
        var isApiKeyClient = user.HasClaim(c => c.Type == "hnmo:api-client-id")
            || string.Equals(user.Identity.AuthenticationType, "HNMO.ApiKey", StringComparison.OrdinalIgnoreCase);
        if (isApiKeyClient)
        {
            if (!user.IsInRole("Operator") && !user.IsInRole("Administrator"))
            {
                return (false, string.Empty, null);
            }

            var bridgeLogin = httpContext.Request.Headers["X-HNMO-Player-Login"].FirstOrDefault()?.Trim();
            if (string.IsNullOrWhiteSpace(bridgeLogin))
            {
                return (false, string.Empty, null);
            }

            var characterName = httpContext.Request.Headers["X-HNMO-Player-Character"].FirstOrDefault()?.Trim();
            return (true, bridgeLogin, characterName);
        }

        var accountKey = user.FindFirstValue("account")
            ?? user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue(ClaimTypes.Name)
            ?? user.Identity.Name
            ?? string.Empty;

        var claimChar = user.FindFirstValue("character")
            ?? user.FindFirstValue("characterName");

        return !string.IsNullOrWhiteSpace(accountKey)
            ? (true, accountKey, claimChar)
            : (false, string.Empty, null);
    }
}

/// <summary>Abstraction for reading live AFK companion state and executing own-character quick actions.</summary>
public interface IAfkCompanionProvider
{
    /// <summary>Finds an online character owned by <paramref name="accountKey"/>.</summary>
    ValueTask<AfkCharacterSnapshot?> GetOwnCharacterAsync(string realmKey, string accountKey, string? characterName, CancellationToken cancellationToken = default);

    /// <summary>Executes a validated quick action on the player's own character.</summary>
    ValueTask<AfkQuickActionExecution> ExecuteActionAsync(string realmKey, string accountKey, string characterName, string action, string? lootFilterPreset, CancellationToken cancellationToken = default);

    /// <summary>Gets the active <see cref="AutoPlayHostPolicy"/> for <paramref name="realmKey"/>.</summary>
    AutoPlayHostPolicy GetHostPolicy(string realmKey);

    /// <summary>Loads the saved loot filters for an owned character, or <see langword="null"/> if not found.</summary>
    ValueTask<CharacterSavedLootFilters?> GetSavedLootFiltersAsync(string realmKey, string accountKey, string? characterName, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<CharacterSavedLootFilters?>(null);

    /// <summary>Saves or updates a named loot filter for an owned character.</summary>
    ValueTask<SavedLootFilterMutationResult> SaveLootFilterAsync(string realmKey, string accountKey, string? characterName, string name, SavedLootFilterFields fields, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(SavedLootFilterMutationResult.Fail("character_not_found", new CharacterSavedLootFilters()));

    /// <summary>Deletes a named loot filter for an owned character.</summary>
    ValueTask<SavedLootFilterMutationResult> DeleteLootFilterAsync(string realmKey, string accountKey, string? characterName, string name, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(SavedLootFilterMutationResult.Fail("character_not_found", new CharacterSavedLootFilters()));
}

/// <summary>Live <see cref="GameServer"/> implementation of <see cref="IAfkCompanionProvider"/>.</summary>
public sealed class GameServerAfkCompanionProvider(IDictionary<int, IGameServer> servers) : IAfkCompanionProvider
{
    private static string ResolveRealmKey() => HnmoSeasonInstance.Current;

    private static bool MatchesRealm(GameServer gs, string? realmKey)
    {
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return true;
        }

        var normalized = realmKey.Trim().ToLowerInvariant();
        return string.Equals(ResolveRealmKey(), normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(gs.Id.ToString(), normalized, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public AutoPlayHostPolicy GetHostPolicy(string realmKey)
    {
        var normalized = string.IsNullOrWhiteSpace(realmKey) ? "s6" : realmKey.Trim().ToLowerInvariant();
        var gs = servers.Values.OfType<GameServer>().FirstOrDefault(s => MatchesRealm(s, normalized));
        var muCfg = gs?.Context.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration;
        var enabled = muCfg?.Enabled ?? !ClassicRules.Active;
        var offLevelAllowed = HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:offlevel") && enabled;
        return AutoPlayHostPolicy.CreateDefaultSafe() with
        {
            RealmKey = normalized,
            Enabled = enabled,
            FreeTierLevelCap = muCfg?.MaxLevel ?? 400,
            ClassicAutoPlayLockedOff = ClassicRules.Active && !enabled,
            OffAttack = new OffAttackGuardrails(
                Enabled: offLevelAllowed,
                MaxHoursPerDay: offLevelAllowed ? 24 : 0,
                AllowedMapIds: Array.Empty<int>()),
        };
    }

    private async ValueTask<(GameServer? Server, Player? Player)> FindOwnPlayerAsync(string realmKey, string accountKey, string? characterName)
    {
        foreach (var gs in servers.Values.OfType<GameServer>().Where(s => MatchesRealm(s, realmKey)))
        {
            var players = await gs.Context.GetPlayersAsync().ConfigureAwait(false);
            var match = players.FirstOrDefault(p =>
                p.IsConnected
                && p.SelectedCharacter is { } ch
                && p.Account is { } acc
                && string.Equals(acc.LoginName, accountKey, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(characterName) || string.Equals(ch.Name, characterName, StringComparison.OrdinalIgnoreCase)));

            if (match is not null)
            {
                return (gs, match);
            }
        }

        return (null, null);
    }

    /// <inheritdoc />
    public async ValueTask<AfkCharacterSnapshot?> GetOwnCharacterAsync(string realmKey, string accountKey, string? characterName, CancellationToken cancellationToken = default)
    {
        var (_, match) = await this.FindOwnPlayerAsync(realmKey, accountKey, characterName).ConfigureAwait(false);
        if (match?.SelectedCharacter is not { } selected)
        {
            return null;
        }

        var attrs = match.Attributes;
        var mapId = match.CurrentMap?.MapId ?? (int)(selected.CurrentMap?.Number ?? 0);
        var mapName = match.CurrentMap?.Definition?.Name ?? $"Map {mapId}";
        var freeSlots = match.Inventory is { } inv
            ? Math.Max(0, 64 - inv.ItemStorage.Items.Count(i => i.ItemSlot >= 12 && i.ItemSlot < 76))
            : 0;
        var potionsLeft = match.Inventory is { } invPot
            ? invPot.ItemStorage.Items
                .Where(i => i.ItemSlot >= 12 && i.Definition is { Group: 14, Number: >= 0 and <= 6 })
                .Sum(i => Math.Max(1, (int)Math.Ceiling(i.Durability)))
            : 0;

        var tracker = match.LiveSessionTracker;
        var metrics = tracker.GetMetrics(match.Money, 0, TimeSpan.FromMinutes(5));
        var durationSeconds = Math.Max(0L, (long)(DateTimeOffset.UtcNow - tracker.StartedUtc).TotalSeconds);
        var lootItems = tracker.GetLoot("all")
            .Take(20)
            .Select(l => new AfkLootFeedItemDto
            {
                ItemName = l.Item.NameEn,
                TooltipSummary = string.Empty,
                Level = l.Item.Level,
                IsExcellent = l.Item.ExcellentFlags != 0,
                IsAncient = !string.IsNullOrWhiteSpace(l.Item.AncientSet),
                IsRare = LiveCharacterSessionTracker.IsRare(l.Item),
                DroppedAtUtc = l.TimestampUtc,
            })
            .ToList();

        var savedFilters = SavedLootFilterStore.Load(selected.Id);
        return new AfkCharacterSnapshot
        {
            AccountKey = accountKey,
            CharacterName = selected.Name,
            Level = (int)(attrs?[Stats.Level] ?? 1),
            Reset = (int)(attrs?[Stats.Resets] ?? 0),
            ExpPerHour = (long)Math.Max(0, Math.Round(metrics.ExpPerHour)),
            Hp = (int)(attrs?[Stats.CurrentHealth] ?? 0),
            MaxHp = (int)(attrs?[Stats.MaximumHealth] ?? 1),
            Mp = (int)(attrs?[Stats.CurrentMana] ?? 0),
            MaxMp = (int)(attrs?[Stats.MaximumMana] ?? 1),
            Sd = (int)(attrs?[Stats.CurrentShield] ?? 0),
            MaxSd = (int)(attrs?[Stats.MaximumShield] ?? 0),
            MapId = mapId,
            MapName = mapName,
            X = match.Position.X,
            Y = match.Position.Y,
            PotionsLeft = potionsLeft,
            FreeBagSlots = freeSlots,
            AutoPlayEnabled = (attrs?[Stats.IsMuHelperActive] ?? 0) > 0 || match is OfflinePlayer,
            OffLevelEnabled = match is OfflinePlayer,
            ActiveLootFilter = savedFilters.ActiveFilter,
            SavedLootFilters = savedFilters.Filters.Select(f => f.Name).ToList(),
            Summary = new AfkCompanionSummaryDto
            {
                DurationSeconds = durationSeconds,
                Deaths = metrics.Deaths,
                ZenDelta = metrics.ZenGained - metrics.ZenSpent,
            },
            LootFeed = lootItems,
        };
    }

    /// <inheritdoc />
    public async ValueTask<AfkQuickActionExecution> ExecuteActionAsync(string realmKey, string accountKey, string characterName, string action, string? lootFilterPreset, CancellationToken cancellationToken = default)
    {
        var (gs, match) = await this.FindOwnPlayerAsync(realmKey, accountKey, characterName).ConfigureAwait(false);
        if (gs is null || match is null)
        {
            return new AfkQuickActionExecution(false, "character_offline", false);
        }

        var muCfg = gs.Context.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration;
        return await ExecutePlayerActionAsync(gs.Context.OfflinePlayerManager, match, accountKey, action, lootFilterPreset, muCfg).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<CharacterSavedLootFilters?> GetSavedLootFiltersAsync(string realmKey, string accountKey, string? characterName, CancellationToken cancellationToken = default)
    {
        var (_, match) = await this.FindOwnPlayerAsync(realmKey, accountKey, characterName).ConfigureAwait(false);
        if (match?.SelectedCharacter is not { } selected)
        {
            return null;
        }

        return SavedLootFilterStore.Load(selected.Id);
    }

    /// <inheritdoc />
    public async ValueTask<SavedLootFilterMutationResult> SaveLootFilterAsync(string realmKey, string accountKey, string? characterName, string name, SavedLootFilterFields fields, CancellationToken cancellationToken = default)
    {
        var (_, match) = await this.FindOwnPlayerAsync(realmKey, accountKey, characterName).ConfigureAwait(false);
        if (match?.SelectedCharacter is not { } selected)
        {
            return SavedLootFilterMutationResult.Fail("character_not_found", new CharacterSavedLootFilters());
        }

        return SavedLootFilterStore.SaveFilter(selected.Id, name, fields);
    }

    /// <inheritdoc />
    public async ValueTask<SavedLootFilterMutationResult> DeleteLootFilterAsync(string realmKey, string accountKey, string? characterName, string name, CancellationToken cancellationToken = default)
    {
        var (_, match) = await this.FindOwnPlayerAsync(realmKey, accountKey, characterName).ConfigureAwait(false);
        if (match?.SelectedCharacter is not { } selected)
        {
            return SavedLootFilterMutationResult.Fail("character_not_found", new CharacterSavedLootFilters());
        }

        return SavedLootFilterStore.DeleteFilter(selected.Id, name);
    }

    internal static async ValueTask<AfkQuickActionExecution> ExecutePlayerActionAsync(
        OfflinePlayerManager offlinePlayerManager,
        Player match,
        string accountKey,
        string action,
        string? lootFilterPreset = null,
        MuHelperConfiguration? muHelperConfig = null,
        string? lootFilterStatePath = null)
    {
        // ToggleOffLevel runs OUTSIDE RunPersistenceExclusiveAsync because stopping an offline session waits
        // for OfflinePlayerMuHelper's loop, which itself acquires RunPersistenceExclusiveAsync for each tick.
        if (string.Equals(action, "ToggleOffLevel", StringComparison.OrdinalIgnoreCase))
        {
            if (match is OfflinePlayer)
            {
                await offlinePlayerManager.StopForOwnerAsync(accountKey).ConfigureAwait(false);
                return new AfkQuickActionExecution(true, "stopped_offlevel", false);
            }

            var started = await offlinePlayerManager.StartAsync(match, accountKey).ConfigureAwait(false);
            return new AfkQuickActionExecution(started, started ? "started_offlevel" : "offlevel_start_refused", started);
        }

        var result = new AfkQuickActionExecution(false, "unsupported_action", false);
        await match.RunPersistenceExclusiveAsync(async () =>
        {
            if (string.Equals(action, "SafeTown", StringComparison.OrdinalIgnoreCase))
            {
                if (HnmoWarpGuard.SafeTownRefusal(match) is { } refusal)
                {
                    var isVi = string.Equals(match.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                    result = new AfkQuickActionExecution(false, isVi ? refusal.Vi : refusal.En, false);
                    return;
                }

                if (match.PlayerState.CurrentState != PlayerState.EnteredWorld)
                {
                    result = new AfkQuickActionExecution(false, "character_not_in_world", false);
                    return;
                }

                await match.WarpToSafezoneAsync().ConfigureAwait(false);
                result = new AfkQuickActionExecution(true, "recalled_to_safezone", true);
                return;
            }

            if (string.Equals(action, "ToggleAutoPlay", StringComparison.OrdinalIgnoreCase))
            {
                var isRunning = (match.Attributes?[Stats.IsMuHelperActive] ?? 0) > 0;
                if (isRunning)
                {
                    await match.MuHelper.StopAsync().ConfigureAwait(false);
                    result = new AfkQuickActionExecution(true, "stopped_autoplay", false);
                    return;
                }

                if (match.MuHelperSettings is null)
                {
                    result = new AfkQuickActionExecution(false, "autoplay_settings_not_configured", false);
                    return;
                }

                var started = await match.MuHelper.TryStartAsync().ConfigureAwait(false);
                result = new AfkQuickActionExecution(started, started ? "started_autoplay" : "autoplay_start_refused", started);
                return;
            }

            if (string.Equals(action, "SwitchLootFilter", StringComparison.OrdinalIgnoreCase))
            {
                if (match.SelectedCharacter is not { } selected)
                {
                    result = new AfkQuickActionExecution(false, "character_not_found", false);
                    return;
                }

                var activated = SavedLootFilterStore.SetActiveFilter(selected.Id, lootFilterPreset, lootFilterStatePath);
                if (!activated.Ok || activated.Preset is null)
                {
                    result = new AfkQuickActionExecution(false, "invalid_loot_filter_preset", false);
                    return;
                }

                var updatedBlob = MuHelperBlobCodec.ApplyLootFields(selected.MuHelperConfiguration, activated.Preset.ToFields());
                if (muHelperConfig is not null)
                {
                    updatedBlob = MuHelperFeaturePolicy.SanitizeForPlayer(match, updatedBlob);
                }

                selected.MuHelperConfiguration = updatedBlob;
                result = new AfkQuickActionExecution(true, "loot_filter_switched", true);
            }
        }).ConfigureAwait(false);

        return result;
    }
}

/// <summary>Result of executing a quick action against the game world.</summary>
public readonly record struct AfkQuickActionExecution(bool Success, string Message, bool NewState);

/// <summary>Internal character snapshot for Mobile AFK Companion (never serialized directly with PII).</summary>
public sealed class AfkCharacterSnapshot
{
    /// <summary>Gets or sets the owning account key (never emitted in JSON).</summary>
    public string AccountKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the character name.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the character level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the reset count.</summary>
    public int Reset { get; set; }

    /// <summary>Gets or sets EXP/hour.</summary>
    public long ExpPerHour { get; set; }

    /// <summary>Gets or sets current HP.</summary>
    public int Hp { get; set; }

    /// <summary>Gets or sets maximum HP.</summary>
    public int MaxHp { get; set; }

    /// <summary>Gets or sets current MP.</summary>
    public int Mp { get; set; }

    /// <summary>Gets or sets maximum MP.</summary>
    public int MaxMp { get; set; }

    /// <summary>Gets or sets current SD.</summary>
    public int Sd { get; set; }

    /// <summary>Gets or sets maximum SD.</summary>
    public int MaxSd { get; set; }

    /// <summary>Gets or sets current map ID.</summary>
    public int MapId { get; set; }

    /// <summary>Gets or sets current map display name.</summary>
    public string MapName { get; set; } = string.Empty;

    /// <summary>Gets or sets X coordinate.</summary>
    public byte X { get; set; }

    /// <summary>Gets or sets Y coordinate.</summary>
    public byte Y { get; set; }

    /// <summary>Gets or sets potions remaining.</summary>
    public int PotionsLeft { get; set; }

    /// <summary>Gets or sets free bag slots.</summary>
    public int FreeBagSlots { get; set; }

    /// <summary>Gets or sets a value indicating whether AutoPlay is active.</summary>
    public bool AutoPlayEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Off-Level is active.</summary>
    public bool OffLevelEnabled { get; set; }

    /// <summary>Gets or sets active loot filter preset.</summary>
    public string ActiveLootFilter { get; set; } = "default";

    /// <summary>Gets or sets saved loot filter presets.</summary>
    public List<string> SavedLootFilters { get; set; } = [];

    /// <summary>Gets or sets AFK session summary.</summary>
    public AfkCompanionSummaryDto Summary { get; set; } = new();

    /// <summary>Gets or sets recent loot feed items (zero itemSerial/PII).</summary>
    public List<AfkLootFeedItemDto> LootFeed { get; set; } = [];

    /// <summary>Gets or sets active alerts.</summary>
    public List<AfkAlertDto> Alerts { get; set; } = [];
}

/// <summary>
/// Service backing <see cref="MobileAfkCompanionEndpoints"/> with Hub gate, own-character isolation,
/// rate limiting, <c>C2-F5-57</c> <see cref="AutoPlayHostPolicy"/> enforcement, and audit logging.
/// </summary>
public sealed class MobileAfkCompanionService
{
    private readonly IAfkCompanionProvider _provider;
    private readonly Func<bool> _isFeatureEnabled;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly int _maxRequestsPerWindow;
    private readonly TimeSpan _rateWindow;
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _rateBuckets = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _auditLog = new();

    /// <summary>Initializes a new instance of the <see cref="MobileAfkCompanionService"/> class.</summary>
    public MobileAfkCompanionService(
        IAfkCompanionProvider provider,
        Func<bool>? isFeatureEnabled = null,
        Func<DateTimeOffset>? utcNow = null,
        int maxRequestsPerWindow = 30,
        TimeSpan? rateWindow = null)
    {
        this._provider = provider ?? throw new ArgumentNullException(nameof(provider));
        this._isFeatureEnabled = isFeatureEnabled ?? (() => PlayerInspectService.IsHubSwitchEnabled(MobileAfkCompanionEndpoints.FeatureSwitchKey, DeveloperHub.EvaluateFeaturePolicy()));
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._maxRequestsPerWindow = Math.Max(1, maxRequestsPerWindow);
        this._rateWindow = rateWindow ?? TimeSpan.FromMinutes(1);
    }

    /// <summary>Gets recorded quick-action audit entries (for verification/diagnostics; contains zero PII).</summary>
    public IReadOnlyCollection<string> AuditEntries => this._auditLog.ToArray();

    /// <summary>Gets the live AFK Companion status for the authenticated player's own character.</summary>
    public async ValueTask<AfkCompanionOutcome> GetStatusAsync(
        string? realmKey,
        string accountKey,
        string? claimCharacter,
        string? requestedCharacter,
        CancellationToken cancellationToken = default)
    {
        if (!this._isFeatureEnabled())
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "feature_disabled", MobileAfkCompanionEndpoints.FeatureSwitchKey);
        }

        if (!this.TryConsumeRateLimit(accountKey))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status429TooManyRequests, "rate_limited");
        }

        if (!string.IsNullOrWhiteSpace(claimCharacter)
            && !string.IsNullOrWhiteSpace(requestedCharacter)
            && !string.Equals(claimCharacter.Trim(), requestedCharacter.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "forbidden_other_character");
        }

        var normalizedRealm = string.IsNullOrWhiteSpace(realmKey) ? "s6" : realmKey.Trim().ToLowerInvariant();
        var targetCharacter = string.IsNullOrWhiteSpace(requestedCharacter) ? claimCharacter : requestedCharacter.Trim();
        var snapshot = await this._provider.GetOwnCharacterAsync(normalizedRealm, accountKey, targetCharacter, cancellationToken).ConfigureAwait(false);
        if (snapshot is null)
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status404NotFound, "character_not_found");
        }

        if (!string.Equals(snapshot.AccountKey, accountKey, StringComparison.OrdinalIgnoreCase))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "forbidden_other_character");
        }

        var dto = new AfkCompanionStatusDto
        {
            SchemaVersion = 1,
            RealmKey = normalizedRealm,
            CharacterName = snapshot.CharacterName,
            Level = snapshot.Level,
            Reset = snapshot.Reset,
            ExpPerHour = snapshot.ExpPerHour,
            Hp = snapshot.Hp,
            MaxHp = snapshot.MaxHp,
            Mp = snapshot.Mp,
            MaxMp = snapshot.MaxMp,
            Sd = snapshot.Sd,
            MaxSd = snapshot.MaxSd,
            MapId = snapshot.MapId,
            MapName = WebUtility.HtmlEncode(snapshot.MapName),
            X = snapshot.X,
            Y = snapshot.Y,
            PotionsLeft = snapshot.PotionsLeft,
            FreeBagSlots = snapshot.FreeBagSlots,
            AutoPlayEnabled = snapshot.AutoPlayEnabled,
            OffLevelEnabled = snapshot.OffLevelEnabled,
            ActiveLootFilter = snapshot.ActiveLootFilter,
            SavedLootFilters = snapshot.SavedLootFilters.ToList(),
            Summary = snapshot.Summary,
            LootFeed = snapshot.LootFeed.Select(SanitizeLootItem).ToList(),
            Alerts = snapshot.Alerts
                .Where(a => MobileAfkCompanionEndpoints.SupportedAlertTypes.Contains(a.Type))
                .ToList(),
        };

        return AfkCompanionOutcome.OkStatus(dto);
    }

    /// <summary>Executes one of the 4 validated Remote Quick Actions on the authenticated player's own character.</summary>
    public async ValueTask<AfkCompanionOutcome> ExecuteQuickActionAsync(
        string accountKey,
        string? claimCharacter,
        AfkQuickActionRequestDto? request,
        CancellationToken cancellationToken = default)
    {
        if (!this._isFeatureEnabled())
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "feature_disabled", MobileAfkCompanionEndpoints.FeatureSwitchKey);
        }

        if (!this.TryConsumeRateLimit(accountKey))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status429TooManyRequests, "rate_limited");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Action) || !MobileAfkCompanionEndpoints.SupportedActions.Contains(request.Action.Trim()))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status400BadRequest, "invalid_action");
        }

        if (!string.IsNullOrWhiteSpace(claimCharacter)
            && !string.IsNullOrWhiteSpace(request.CharacterName)
            && !string.Equals(claimCharacter.Trim(), request.CharacterName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "forbidden_other_character");
        }

        if (string.IsNullOrWhiteSpace(request.Realm))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status400BadRequest, "missing_realm");
        }

        var normalizedRealm = request.Realm.Trim().ToLowerInvariant();
        var targetCharacter = string.IsNullOrWhiteSpace(request.CharacterName) ? claimCharacter : request.CharacterName.Trim();
        var snapshot = await this._provider.GetOwnCharacterAsync(normalizedRealm, accountKey, targetCharacter, cancellationToken).ConfigureAwait(false);
        if (snapshot is null)
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status404NotFound, "character_not_found");
        }

        if (!string.Equals(snapshot.AccountKey, accountKey, StringComparison.OrdinalIgnoreCase))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "forbidden_other_character");
        }

        var action = request.Action.Trim();
        var hostPolicy = this._provider.GetHostPolicy(normalizedRealm).Normalize();
        if (string.Equals(action, "ToggleOffLevel", StringComparison.OrdinalIgnoreCase)
            && (!hostPolicy.Enabled || !hostPolicy.OffAttack.Enabled))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "offlevel_blocked_by_host_policy");
        }

        if (string.Equals(action, "SwitchLootFilter", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(request.LootFilterPreset)
                || !snapshot.SavedLootFilters.Any(f => string.Equals(f, request.LootFilterPreset.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return AfkCompanionOutcome.Error(StatusCodes.Status400BadRequest, "invalid_loot_filter_preset");
            }
        }

        var exec = await this._provider.ExecuteActionAsync(
            normalizedRealm,
            accountKey,
            snapshot.CharacterName,
            action,
            request.LootFilterPreset?.Trim(),
            cancellationToken).ConfigureAwait(false);

        if (!exec.Success)
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status409Conflict, exec.Message);
        }

        this._auditLog.Enqueue($"{this._utcNow():O}|{normalizedRealm}|{snapshot.CharacterName}|{action}|{exec.NewState}");

        return AfkCompanionOutcome.OkAction(new AfkQuickActionResultDto
        {
            Success = true,
            Action = action,
            AppliedState = exec.NewState,
            Message = exec.Message,
        });
    }

    /// <summary>Gets saved loot filters for the authenticated player's own character.</summary>
    public async ValueTask<AfkCompanionOutcome> GetLootFiltersAsync(
        string? realmKey,
        string accountKey,
        string? claimCharacter,
        string? requestedCharacter,
        CancellationToken cancellationToken = default)
    {
        if (!this._isFeatureEnabled())
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "feature_disabled", MobileAfkCompanionEndpoints.FeatureSwitchKey);
        }

        if (!string.IsNullOrWhiteSpace(claimCharacter)
            && !string.IsNullOrWhiteSpace(requestedCharacter)
            && !string.Equals(claimCharacter.Trim(), requestedCharacter.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "forbidden_other_character");
        }

        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status400BadRequest, "missing_realm");
        }

        var normalizedRealm = realmKey.Trim().ToLowerInvariant();
        var targetCharacter = string.IsNullOrWhiteSpace(requestedCharacter) ? claimCharacter : requestedCharacter.Trim();
        var state = await this._provider.GetSavedLootFiltersAsync(normalizedRealm, accountKey, targetCharacter, cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status404NotFound, "character_not_found");
        }

        return AfkCompanionOutcome.OkLootFilters(ToLootFiltersDto(state));
    }

    /// <summary>Saves or updates a named loot filter for the authenticated player's own character.</summary>
    public async ValueTask<AfkCompanionOutcome> SaveLootFilterAsync(
        string accountKey,
        string? claimCharacter,
        AfkSaveLootFilterRequestDto? request,
        CancellationToken cancellationToken = default)
    {
        if (!this._isFeatureEnabled())
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "feature_disabled", MobileAfkCompanionEndpoints.FeatureSwitchKey);
        }

        if (!this.TryConsumeRateLimit(accountKey))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status429TooManyRequests, "rate_limited");
        }

        if (request is null)
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status400BadRequest, "invalid_request");
        }

        if (!string.IsNullOrWhiteSpace(claimCharacter)
            && !string.IsNullOrWhiteSpace(request.CharacterName)
            && !string.Equals(claimCharacter.Trim(), request.CharacterName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "forbidden_other_character");
        }

        if (string.IsNullOrWhiteSpace(request.Realm))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status400BadRequest, "missing_realm");
        }

        var normalizedRealm = request.Realm.Trim().ToLowerInvariant();
        var targetCharacter = string.IsNullOrWhiteSpace(request.CharacterName) ? claimCharacter : request.CharacterName.Trim();
        var fields = new SavedLootFilterFields(
            request.ObtainRange,
            request.PickAllItems,
            request.PickSelectItems,
            request.PickJewel,
            request.PickAncient,
            request.PickExcellent,
            request.PickZen,
            request.PickExtraItems,
            request.ExtraItemNames ?? []);

        var res = await this._provider.SaveLootFilterAsync(normalizedRealm, accountKey, targetCharacter, request.Name, fields, cancellationToken).ConfigureAwait(false);
        if (!res.Ok)
        {
            var code = res.ErrorCode == "character_not_found" ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest;
            return AfkCompanionOutcome.Error(code, res.ErrorCode);
        }

        return AfkCompanionOutcome.OkLootFilters(ToLootFiltersDto(res.State));
    }

    /// <summary>Deletes a named loot filter for the authenticated player's own character.</summary>
    public async ValueTask<AfkCompanionOutcome> DeleteLootFilterAsync(
        string? realmKey,
        string accountKey,
        string? claimCharacter,
        string? requestedCharacter,
        string? name,
        CancellationToken cancellationToken = default)
    {
        if (!this._isFeatureEnabled())
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "feature_disabled", MobileAfkCompanionEndpoints.FeatureSwitchKey);
        }

        if (!this.TryConsumeRateLimit(accountKey))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status429TooManyRequests, "rate_limited");
        }

        if (!string.IsNullOrWhiteSpace(claimCharacter)
            && !string.IsNullOrWhiteSpace(requestedCharacter)
            && !string.Equals(claimCharacter.Trim(), requestedCharacter.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status403Forbidden, "forbidden_other_character");
        }

        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return AfkCompanionOutcome.Error(StatusCodes.Status400BadRequest, "missing_realm");
        }

        var normalizedRealm = realmKey.Trim().ToLowerInvariant();
        var targetCharacter = string.IsNullOrWhiteSpace(requestedCharacter) ? claimCharacter : requestedCharacter.Trim();
        var res = await this._provider.DeleteLootFilterAsync(normalizedRealm, accountKey, targetCharacter, name ?? string.Empty, cancellationToken).ConfigureAwait(false);
        if (!res.Ok)
        {
            var code = res.ErrorCode is "character_not_found" or "filter_not_found" ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest;
            return AfkCompanionOutcome.Error(code, res.ErrorCode);
        }

        return AfkCompanionOutcome.OkLootFilters(ToLootFiltersDto(res.State));
    }

    private static AfkLootFiltersDto ToLootFiltersDto(CharacterSavedLootFilters state) => new()
    {
        ActiveLootFilter = state.ActiveFilter,
        Filters = state.Filters.ToList(),
        MaxFilters = SavedLootFilterStore.MaxFiltersPerCharacter,
        MaxNameLength = SavedLootFilterStore.MaxFilterNameLength,
    };

    private static AfkLootFeedItemDto SanitizeLootItem(AfkLootFeedItemDto item) => new()
    {
        ItemName = WebUtility.HtmlEncode(item.ItemName),
        TooltipSummary = WebUtility.HtmlEncode(item.TooltipSummary),
        Level = item.Level,
        IsExcellent = item.IsExcellent,
        IsAncient = item.IsAncient,
        IsRare = item.IsRare,
        DroppedAtUtc = item.DroppedAtUtc,
    };

    private bool TryConsumeRateLimit(string accountKey)
    {
        var now = this._utcNow();
        var bucket = this._rateBuckets.GetOrAdd(accountKey, _ => new Queue<DateTimeOffset>());
        lock (bucket)
        {
            while (bucket.Count > 0 && (now - bucket.Peek()) >= this._rateWindow)
            {
                bucket.Dequeue();
            }

            if (bucket.Count >= this._maxRequestsPerWindow)
            {
                return false;
            }

            bucket.Enqueue(now);
            return true;
        }
    }
}

/// <summary>Service outcome wrapper.</summary>
public sealed class AfkCompanionOutcome
{
    /// <summary>Gets or sets HTTP status code.</summary>
    public int StatusCode { get; init; }

    /// <summary>Gets or sets status payload.</summary>
    public AfkCompanionStatusDto? StatusPayload { get; init; }

    /// <summary>Gets or sets action payload.</summary>
    public AfkQuickActionResultDto? ActionPayload { get; init; }

    /// <summary>Gets or sets loot filters payload.</summary>
    public AfkLootFiltersDto? LootFiltersPayload { get; init; }

    /// <summary>Gets or sets error payload.</summary>
    public AfkCompanionErrorDto? ErrorPayload { get; init; }

    /// <summary>Creates a 200 OK status outcome.</summary>
    public static AfkCompanionOutcome OkStatus(AfkCompanionStatusDto payload) => new() { StatusCode = StatusCodes.Status200OK, StatusPayload = payload };

    /// <summary>Creates a 200 OK action outcome.</summary>
    public static AfkCompanionOutcome OkAction(AfkQuickActionResultDto payload) => new() { StatusCode = StatusCodes.Status200OK, ActionPayload = payload };

    /// <summary>Creates a 200 OK loot filters outcome.</summary>
    public static AfkCompanionOutcome OkLootFilters(AfkLootFiltersDto payload) => new() { StatusCode = StatusCodes.Status200OK, LootFiltersPayload = payload };

    /// <summary>Creates an error outcome.</summary>
    public static AfkCompanionOutcome Error(int statusCode, string error, string? feature = null) => new()
    {
        StatusCode = statusCode,
        ErrorPayload = new AfkCompanionErrorDto { Error = error, Feature = feature },
    };
}

/// <summary>Obfuscar-safe error DTO.</summary>
public sealed class AfkCompanionErrorDto
{
    /// <summary>Gets or sets error code.</summary>
    [JsonPropertyName("error")]
    public string Error { get; set; } = string.Empty;

    /// <summary>Gets or sets optional feature key.</summary>
    [JsonPropertyName("feature")]
    public string? Feature { get; set; }
}

/// <summary>Obfuscar-safe AFK session summary DTO.</summary>
public sealed class AfkCompanionSummaryDto
{
    /// <summary>Gets or sets session duration in seconds.</summary>
    [JsonPropertyName("durationSeconds")]
    public long DurationSeconds { get; set; }

    /// <summary>Gets or sets levels gained.</summary>
    [JsonPropertyName("levelsGained")]
    public int LevelsGained { get; set; }

    /// <summary>Gets or sets resets gained.</summary>
    [JsonPropertyName("resetsGained")]
    public int ResetsGained { get; set; }

    /// <summary>Gets or sets rare drop names.</summary>
    [JsonPropertyName("rareDrops")]
    public List<string> RareDrops { get; set; } = [];

    /// <summary>Gets or sets death count.</summary>
    [JsonPropertyName("deaths")]
    public int Deaths { get; set; }

    /// <summary>Gets or sets net Zen delta.</summary>
    [JsonPropertyName("zenDelta")]
    public long ZenDelta { get; set; }
}

/// <summary>Obfuscar-safe loot feed item DTO (contains zero <c>itemSerial</c> and zero PII).</summary>
public sealed class AfkLootFeedItemDto
{
    /// <summary>Gets or sets HTML-escaped item name.</summary>
    [JsonPropertyName("itemName")]
    public string ItemName { get; set; } = string.Empty;

    /// <summary>Gets or sets HTML-escaped tooltip summary.</summary>
    [JsonPropertyName("tooltipSummary")]
    public string TooltipSummary { get; set; } = string.Empty;

    /// <summary>Gets or sets upgrade level.</summary>
    [JsonPropertyName("level")]
    public int Level { get; set; }

    /// <summary>Gets or sets a value indicating whether item is Excellent.</summary>
    [JsonPropertyName("isExcellent")]
    public bool IsExcellent { get; set; }

    /// <summary>Gets or sets a value indicating whether item is Ancient.</summary>
    [JsonPropertyName("isAncient")]
    public bool IsAncient { get; set; }

    /// <summary>Gets or sets a value indicating whether item is rare.</summary>
    [JsonPropertyName("isRare")]
    public bool IsRare { get; set; }

    /// <summary>Gets or sets UTC timestamp.</summary>
    [JsonPropertyName("droppedAtUtc")]
    public DateTimeOffset DroppedAtUtc { get; set; }
}

/// <summary>Obfuscar-safe AFK alert DTO.</summary>
public sealed class AfkAlertDto
{
    /// <summary>Gets or sets alert type (<c>death</c>, <c>bag_full</c>, <c>low_potions</c>, <c>rare_drop</c>, <c>upcoming_event</c>).</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>Gets or sets alert message.</summary>
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    /// <summary>Gets or sets UTC timestamp.</summary>
    [JsonPropertyName("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>Obfuscar-safe Live AFK Companion status DTO.</summary>
public sealed class AfkCompanionStatusDto
{
    /// <summary>Gets or sets schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets realm key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = string.Empty;

    /// <summary>Gets or sets character name.</summary>
    [JsonPropertyName("characterName")]
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets character level.</summary>
    [JsonPropertyName("level")]
    public int Level { get; set; }

    /// <summary>Gets or sets reset count.</summary>
    [JsonPropertyName("reset")]
    public int Reset { get; set; }

    /// <summary>Gets or sets EXP/hour.</summary>
    [JsonPropertyName("expPerHour")]
    public long ExpPerHour { get; set; }

    /// <summary>Gets or sets current HP.</summary>
    [JsonPropertyName("hp")]
    public int Hp { get; set; }

    /// <summary>Gets or sets max HP.</summary>
    [JsonPropertyName("maxHp")]
    public int MaxHp { get; set; }

    /// <summary>Gets or sets current MP.</summary>
    [JsonPropertyName("mp")]
    public int Mp { get; set; }

    /// <summary>Gets or sets max MP.</summary>
    [JsonPropertyName("maxMp")]
    public int MaxMp { get; set; }

    /// <summary>Gets or sets current SD.</summary>
    [JsonPropertyName("sd")]
    public int Sd { get; set; }

    /// <summary>Gets or sets max SD.</summary>
    [JsonPropertyName("maxSd")]
    public int MaxSd { get; set; }

    /// <summary>Gets or sets map ID.</summary>
    [JsonPropertyName("mapId")]
    public int MapId { get; set; }

    /// <summary>Gets or sets map name.</summary>
    [JsonPropertyName("mapName")]
    public string MapName { get; set; } = string.Empty;

    /// <summary>Gets or sets X coordinate.</summary>
    [JsonPropertyName("x")]
    public byte X { get; set; }

    /// <summary>Gets or sets Y coordinate.</summary>
    [JsonPropertyName("y")]
    public byte Y { get; set; }

    /// <summary>Gets or sets remaining potions.</summary>
    [JsonPropertyName("potionsLeft")]
    public int PotionsLeft { get; set; }

    /// <summary>Gets or sets free bag slots.</summary>
    [JsonPropertyName("freeBagSlots")]
    public int FreeBagSlots { get; set; }

    /// <summary>Gets or sets a value indicating whether AutoPlay is enabled.</summary>
    [JsonPropertyName("autoPlayEnabled")]
    public bool AutoPlayEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Off-Level is enabled.</summary>
    [JsonPropertyName("offLevelEnabled")]
    public bool OffLevelEnabled { get; set; }

    /// <summary>Gets or sets active loot filter preset.</summary>
    [JsonPropertyName("activeLootFilter")]
    public string ActiveLootFilter { get; set; } = string.Empty;

    /// <summary>Gets or sets saved loot filter presets.</summary>
    [JsonPropertyName("savedLootFilters")]
    public List<string> SavedLootFilters { get; set; } = [];

    /// <summary>Gets or sets AFK session summary.</summary>
    [JsonPropertyName("summary")]
    public AfkCompanionSummaryDto Summary { get; set; } = new();

    /// <summary>Gets or sets recent loot feed.</summary>
    [JsonPropertyName("lootFeed")]
    public List<AfkLootFeedItemDto> LootFeed { get; set; } = [];

    /// <summary>Gets or sets instant alerts.</summary>
    [JsonPropertyName("alerts")]
    public List<AfkAlertDto> Alerts { get; set; } = [];
}

/// <summary>Obfuscar-safe quick action request DTO.</summary>
public sealed class AfkQuickActionRequestDto
{
    /// <summary>Gets or sets realm key.</summary>
    [JsonPropertyName("realm")]
    public string? Realm { get; set; }

    /// <summary>Gets or sets character name.</summary>
    [JsonPropertyName("characterName")]
    public string? CharacterName { get; set; }

    /// <summary>Gets or sets quick action name.</summary>
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    /// <summary>Gets or sets optional loot filter preset (for <c>SwitchLootFilter</c>).</summary>
    [JsonPropertyName("lootFilterPreset")]
    public string? LootFilterPreset { get; set; }
}

/// <summary>Obfuscar-safe quick action response DTO.</summary>
public sealed class AfkQuickActionResultDto
{
    /// <summary>Gets or sets a value indicating whether the action succeeded.</summary>
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    /// <summary>Gets or sets the executed action name.</summary>
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    /// <summary>Gets or sets the resulting state flag.</summary>
    [JsonPropertyName("appliedState")]
    public bool AppliedState { get; set; }

    /// <summary>Gets or sets status message.</summary>
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

/// <summary>Response DTO for saved loot filters endpoints.</summary>
public sealed class AfkLootFiltersDto
{
    /// <summary>Gets or sets active loot filter preset name.</summary>
    [JsonPropertyName("activeLootFilter")]
    public string ActiveLootFilter { get; set; } = string.Empty;

    /// <summary>Gets or sets saved loot filter presets.</summary>
    [JsonPropertyName("filters")]
    public List<SavedLootFilterPreset> Filters { get; set; } = [];

    /// <summary>Gets or sets maximum saved filters per character.</summary>
    [JsonPropertyName("maxFilters")]
    public int MaxFilters { get; set; } = SavedLootFilterStore.MaxFiltersPerCharacter;

    /// <summary>Gets or sets maximum filter name length.</summary>
    [JsonPropertyName("maxNameLength")]
    public int MaxNameLength { get; set; } = SavedLootFilterStore.MaxFilterNameLength;
}

/// <summary>Request DTO to save or update a named loot filter.</summary>
public sealed class AfkSaveLootFilterRequestDto
{
    /// <summary>Gets or sets realm key.</summary>
    [JsonPropertyName("realm")]
    public string? Realm { get; set; }

    /// <summary>Gets or sets character name.</summary>
    [JsonPropertyName("characterName")]
    public string? CharacterName { get; set; }

    /// <summary>Gets or sets filter name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets pickup radius (0..8).</summary>
    [JsonPropertyName("obtainRange")]
    public int ObtainRange { get; set; } = 8;

    /// <summary>Gets or sets a value indicating whether to pick all items.</summary>
    [JsonPropertyName("pickAllItems")]
    public bool PickAllItems { get; set; }

    /// <summary>Gets or sets a value indicating whether to pick selected item types.</summary>
    [JsonPropertyName("pickSelectItems")]
    public bool PickSelectItems { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick jewels.</summary>
    [JsonPropertyName("pickJewel")]
    public bool PickJewel { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick ancient items.</summary>
    [JsonPropertyName("pickAncient")]
    public bool PickAncient { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick excellent items.</summary>
    [JsonPropertyName("pickExcellent")]
    public bool PickExcellent { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick Zen.</summary>
    [JsonPropertyName("pickZen")]
    public bool PickZen { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to pick extra named items.</summary>
    [JsonPropertyName("pickExtraItems")]
    public bool PickExtraItems { get; set; }

    /// <summary>Gets or sets extra item names (up to 12).</summary>
    [JsonPropertyName("extraItemNames")]
    public List<string>? ExtraItemNames { get; set; }
}
