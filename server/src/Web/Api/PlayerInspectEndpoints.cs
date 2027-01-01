// <copyright file="PlayerInspectEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System.Security.Claims;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Inspect;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Maps authenticated player-portal endpoints for Equipment Inspect (<c>QOL-AE-01</c>):
/// <c>GET /portal/inspect</c> and <c>GET/PUT /portal/account/inspect-privacy</c>.
/// </summary>
public static class PlayerInspectEndpoints
{
    /// <summary>
    /// Registers <see cref="PlayerInspectService"/> and <see cref="IPortalEventsScheduleProvider"/> services.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddPortalQolServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IPlayerInspectPrivacyStore>(sp =>
        {
            var backend = sp.GetService<IHnmoPlayerStateRowBackend>()
                ?? HnmoPlayerStateRowStoreRegistry.GetBackend(
                    System.IO.Path.Combine(
                        AppContext.BaseDirectory,
                        "save",
                        HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName));
            return new StateRowPlayerInspectPrivacyStore(backend);
        });
        services.TryAddSingleton<IInspectWorldProvider>(sp =>
            new GameServerInspectWorldProvider(sp.GetService<IDictionary<int, IGameServer>>() ?? new Dictionary<int, IGameServer>()));
        services.TryAddSingleton<PlayerInspectService>();
        services.TryAddSingleton<IPortalEventsScheduleProvider, LivePortalEventsScheduleProvider>();
        return services;
    }
    /// <summary>
    /// Maps <c>/portal/inspect</c> and <c>/portal/account/inspect-privacy</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapPlayerInspectEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/portal/inspect", HandleInspectAsync)
            .AllowAnonymous();

        endpoints.MapGet("/portal/account/inspect-privacy", HandleGetPrivacyAsync)
            .AllowAnonymous();

        endpoints.MapPut("/portal/account/inspect-privacy", HandlePutPrivacyAsync)
            .AllowAnonymous()
            .DisableAntiforgery();

        return endpoints;
    }

    /// <summary>Handles <c>GET /portal/inspect?realm={realmKey}&amp;target={characterName}</c>.</summary>
    public static async Task<IResult> HandleInspectAsync(
        HttpContext httpContext,
        PlayerInspectService service,
        string? realm = null,
        string? target = null,
        string? lang = null)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        if (!TryGetAuthenticatedPlayer(httpContext, out var accountKey, out var requesterCharacterName))
        {
            return Results.Json(new InspectErrorDto { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var effectiveLang = ResolveLanguage(lang, httpContext);
        var outcome = await service.InspectAsync(
            realm,
            accountKey,
            requesterCharacterName,
            target,
            effectiveLang,
            httpContext.RequestAborted).ConfigureAwait(false);

        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.Payload is not null)
        {
            return Results.Json(outcome.Payload, statusCode: StatusCodes.Status200OK);
        }

        return Results.Json(outcome.ErrorPayload ?? new InspectErrorDto { Error = "not_found_or_out_of_range" }, statusCode: outcome.StatusCode);
    }

    /// <summary>Handles <c>GET /portal/account/inspect-privacy</c>.</summary>
    public static Task<IResult> HandleGetPrivacyAsync(
        HttpContext httpContext,
        PlayerInspectService service,
        string? realm = null,
        string? characterName = null)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        if (!TryGetAuthenticatedPlayer(httpContext, out var accountKey, out var claimCharacter))
        {
            return Task.FromResult(Results.Json(new InspectErrorDto { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized));
        }

        var effectiveChar = string.IsNullOrWhiteSpace(characterName) ? claimCharacter : characterName;
        var outcome = service.GetPrivacy(realm, accountKey, effectiveChar);
        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.Payload is not null)
        {
            return Task.FromResult(Results.Json(outcome.Payload, statusCode: StatusCodes.Status200OK));
        }

        return Task.FromResult(Results.Json(outcome.ErrorPayload ?? new InspectErrorDto { Error = "invalid_request" }, statusCode: outcome.StatusCode));
    }

    /// <summary>Handles <c>PUT /portal/account/inspect-privacy</c>.</summary>
    public static Task<IResult> HandlePutPrivacyAsync(
        HttpContext httpContext,
        PlayerInspectService service,
        InspectPrivacyDto? request)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        if (!TryGetAuthenticatedPlayer(httpContext, out var accountKey, out var claimCharacter))
        {
            return Task.FromResult(Results.Json(new InspectErrorDto { Error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized));
        }

        if (request is not null && string.IsNullOrWhiteSpace(request.CharacterName) && !string.IsNullOrWhiteSpace(claimCharacter))
        {
            request.CharacterName = claimCharacter;
        }

        var outcome = service.SetPrivacy(request, accountKey);
        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.Payload is not null)
        {
            return Task.FromResult(Results.Json(outcome.Payload, statusCode: StatusCodes.Status200OK));
        }

        return Task.FromResult(Results.Json(outcome.ErrorPayload ?? new InspectErrorDto { Error = "invalid_request" }, statusCode: outcome.StatusCode));
    }

    private static bool TryGetAuthenticatedPlayer(HttpContext httpContext, out string accountKey, out string? characterName)
    {
        accountKey = string.Empty;
        characterName = null;

        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        // Requests forwarded from the Web Bridge authenticate via X-Api-Key ("HNMO.ApiKey")
        // and stamp the verified player session login in X-HNMO-Player-Login.
        var isApiKeyClient = user.HasClaim(c => c.Type == "hnmo:api-client-id")
            || string.Equals(user.Identity.AuthenticationType, "HNMO.ApiKey", StringComparison.OrdinalIgnoreCase);
        if (isApiKeyClient)
        {
            var bridgeLogin = httpContext.Request.Headers["X-HNMO-Player-Login"].FirstOrDefault()?.Trim();
            if (string.IsNullOrWhiteSpace(bridgeLogin))
            {
                return false;
            }

            accountKey = bridgeLogin;
            characterName = httpContext.Request.Headers["X-HNMO-Player-Character"].FirstOrDefault()?.Trim();
            return true;
        }

        accountKey = user.FindFirstValue("account")
            ?? user.FindFirstValue("AccountId")
            ?? user.FindFirstValue("account_id")
            ?? user.FindFirstValue("PlayerSession")
            ?? user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue(ClaimTypes.Name)
            ?? user.Identity.Name
            ?? string.Empty;

        characterName = user.FindFirstValue("character")
            ?? user.FindFirstValue("characterName")
            ?? user.FindFirstValue("CharacterName")
            ?? user.FindFirstValue("character_name");

        return !string.IsNullOrWhiteSpace(accountKey);
    }

    private static string ResolveLanguage(string? queryLang, HttpContext httpContext)
    {
        if (string.Equals(queryLang, "vi", StringComparison.OrdinalIgnoreCase))
        {
            return "vi";
        }

        if (string.Equals(queryLang, "en", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        var accept = httpContext.Request.Headers.AcceptLanguage.ToString();
        return accept.StartsWith("vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
    }
}

/// <summary>Live <see cref="GameServer"/> implementation of <see cref="IInspectWorldProvider"/>.</summary>
public sealed class GameServerInspectWorldProvider(IDictionary<int, IGameServer> servers) : IInspectWorldProvider
{
    /// <inheritdoc />
    public async ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerAsync(string realmKey, string characterName, CancellationToken cancellationToken = default)
    {
        foreach (var gs in servers.Values.OfType<GameServer>())
        {
            var players = await gs.Context.GetPlayersAsync().ConfigureAwait(false);
            var match = players.FirstOrDefault(p =>
                p.IsConnected
                && p.SelectedCharacter is { } ch
                && ch.CharacterStatus != HNMO.DataModel.Entities.CharacterStatus.GameMaster
                && string.Equals(ch.Name, characterName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return await ToSnapshotAsync(gs, match).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerByAccountAsync(string realmKey, string accountKey, CancellationToken cancellationToken = default)
    {
        foreach (var gs in servers.Values.OfType<GameServer>())
        {
            var players = await gs.Context.GetPlayersAsync().ConfigureAwait(false);
            var match = players.FirstOrDefault(p =>
                p.IsConnected
                && p.SelectedCharacter is { } ch
                && ch.CharacterStatus != HNMO.DataModel.Entities.CharacterStatus.GameMaster
                && p.Account is { } acc
                && string.Equals(acc.LoginName, accountKey, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return await ToSnapshotAsync(gs, match).ConfigureAwait(false);
            }
        }

        return null;
    }

    private static async ValueTask<InspectPlayerSnapshot> ToSnapshotAsync(GameServer gs, Player player)
    {
        var ch = player.SelectedCharacter!;
        var mapId = player.CurrentMap?.MapId ?? (int)(ch.CurrentMap?.Number ?? 0);
        var pos = player.Position;
        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var resets = (int)(player.Attributes?[Stats.Resets] ?? 0);
        var serverRealm = string.IsNullOrWhiteSpace(HnmoSeasonInstance.Current)
            ? "s6"
            : HnmoSeasonInstance.Current.Trim().ToLowerInvariant();

        string? guildName = null;
        if (player.GuildStatus is { } guildStatus)
        {
            var guild = await gs.Context.GuildServer.GetGuildAsync(guildStatus.GuildId).ConfigureAwait(false);
            guildName = guild?.Name;
        }

        var slots = new Dictionary<int, InspectEquippedItem>();
        if (player.Inventory is { } inv)
        {
            foreach (var item in inv.ItemStorage.Items)
            {
                if (item.ItemSlot >= PlayerInspectService.SlotKeys.Count || item.Definition is null)
                {
                    continue;
                }

                slots[item.ItemSlot] = InspectItemExtractor.Extract(item);
            }
        }

        return new InspectPlayerSnapshot
        {
            RealmKey = serverRealm,
            AccountKey = player.Account?.LoginName ?? ch.Name,
            CharacterName = ch.Name,
            ClassNumber = ch.CharacterClass?.Number ?? 0,
            Level = level,
            ResetCount = resets,
            MasterResetCount = 0,
            GuildName = guildName,
            MapId = mapId,
            PositionX = pos.X,
            PositionY = pos.Y,
            IsGameMaster = ch.CharacterStatus == HNMO.DataModel.Entities.CharacterStatus.GameMaster,
            EquippedSlots = slots,
        };
    }
}
