// <copyright file="GameServer.WebsiteAccounts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>The authenticated website's account-feature channel.</summary>
public sealed partial class GameServer : IWebsiteAccountGameServer
{
    /// <summary>The viewers of all game servers of this program: the limits count for the whole season.</summary>
    private static readonly SpectatorSessionManager LiveSpectators = new(configProvider: static () => LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get());

    /// <inheritdoc />
    public ValueTask<WebsiteMissionsReply> ReadWebsiteMissionsAsync(WebsiteMissionSubject subject, CancellationToken cancellationToken)
        => new WebsiteMissionActions(this._gameContext).ReadAsync(subject, cancellationToken);

    /// <inheritdoc />
    public ValueTask<WebsiteMissionsReply> ClaimWebsiteMissionsAsync(WebsiteMissionSubject subject, string action, string argument, CancellationToken cancellationToken)
        => new WebsiteMissionActions(this._gameContext).ClaimAsync(subject, action, argument, cancellationToken);

    /// <inheritdoc />
    public ValueTask<LiveCharacterStateReply?> GetLiveCharacterStateAsync(string loginName, string characterName, string realmKey, CancellationToken cancellationToken)
    {
        if (!HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view")
            || !LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out var effectiveRealm))
        {
            return ValueTask.FromResult<LiveCharacterStateReply?>(null);
        }

        var player = this.FindOwnedPlayerIncludingOffline(loginName, characterName);
        if (player?.SelectedCharacter is not { } character)
        {
            return ValueTask.FromResult<LiveCharacterStateReply?>(null);
        }

        var offline = player as OfflinePlayer;
        var mode = offline is null
            ? "online"
            : offline.IsOffTrade
                ? "offtrade"
                : "offlevel";

        var mapId = (int)(player.CurrentMap?.Definition?.Number ?? 0);
        var mapName = player.CurrentMap?.Definition is { } currentMap ? LiveNames.English(currentMap.Name) : string.Empty;
        var hp = (int)(player.Attributes?[Stats.CurrentHealth] ?? 0).ToShownHealth();
        var maxHp = (int)(player.Attributes?[Stats.MaximumHealth] ?? 0);
        var mp = (int)(player.Attributes?[Stats.CurrentMana] ?? 0);
        var maxMp = (int)(player.Attributes?[Stats.MaximumMana] ?? 0);
        var level = (int)(player.Attributes?[Stats.Level] ?? 0);
        var masterLevel = (int)(player.Attributes?[Stats.MasterLevel] ?? 0);
        var zen = player.Money;

        var now = DateTimeOffset.UtcNow;
        var tracker = player.LiveSessionTracker;
        var (remainingSeconds, remainingSource) = LiveSessionFacts.GetRemainingTime(player, now);
        var metrics = tracker.GetMetrics(zen, 0, TimeSpan.Zero, now);

        var bagItems = player.Inventory?.Items ?? [];
        var bag = LiveItemSnapshotBuilder.BuildBagSnapshot(bagItems, effectiveRealm, character.InventoryExtensions);
        var vipLevel = LiveSessionFacts.GetVipLevel(this._gameContext, player, loginName.Trim());

        var state = new LiveCharacterState(
            CharacterName: character.Name,
            Realm: effectiveRealm,
            Mode: mode,
            Level: level,
            MasterLevel: masterLevel,
            MapId: mapId,
            MapName: mapName,
            X: player.Position.X,
            Y: player.Position.Y,
            CurrentHealth: hp,
            MaxHealth: maxHp,
            CurrentMana: mp,
            MaxMana: maxMp,
            CurrentZen: zen,
            PickupEnabled: offline?.PickupEnabled ?? true,
            ExpGained: metrics.ExpGained,
            ExpPerHour: metrics.ExpPerHour,
            ZenGained: metrics.ZenGained,
            ZenSpent: metrics.ZenSpent,
            Kills: metrics.Kills,
            Deaths: metrics.Deaths,
            TimeRemainingSeconds: remainingSeconds,
            TimeRemainingSource: remainingSource,
            OfflineTimeEnding: LiveCharacterSessionTracker.IsOfflineTimeEnding(remainingSeconds),
            UpdatedUtc: now,
            MapNameVi: player.CurrentMap?.Definition is { } mapDefinition ? LiveNames.Vietnamese(mapDefinition.Name) : string.Empty,
            SessionId: tracker.SessionId,
            SessionStartedUtc: tracker.StartedUtc,
            ActiveSeconds: tracker.ActiveSeconds,
            RareDrops: tracker.RareDrops,
            IsAutoPlayActive: LiveSessionFacts.IsAutoPlayActive(player),
            HealingPotions: LiveSessionFacts.CountHealingPotions(player),
            ExperiencePercent: LiveSessionFacts.GetExperiencePercent(player),
            HuntingArea: LiveSessionFacts.GetHuntingArea(player));

        return ValueTask.FromResult<LiveCharacterStateReply?>(new LiveCharacterStateReply(state, bag, player.IsAlive, vipLevel));
    }

    /// <inheritdoc />
    public ValueTask<LiveMinimapSnapshot?> GetLiveMinimapAsync(string loginName, string characterName, CancellationToken cancellationToken)
    {
        if (!HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view"))
        {
            return ValueTask.FromResult<LiveMinimapSnapshot?>(null);
        }

        var player = this.FindOwnedPlayerIncludingOffline(loginName, characterName);
        if (player?.CurrentMap is not { } map)
        {
            return ValueTask.FromResult<LiveMinimapSnapshot?>(null);
        }

        var markers = new List<LiveMinimapMarker>
        {
            new("player", player.Position.X, player.Position.Y, player.Name),
        };
        var range = this._gameContext.Configuration.InfoRange;
        foreach (var obj in map.GetAttackablesInRange(player.Position, range))
        {
            if (markers.Count >= LiveCharacterViewLimits.MaxMinimapMarkers)
            {
                break;
            }

            if (obj is Player otherPlayer)
            {
                if (otherPlayer == player || otherPlayer.IsInvisible)
                {
                    continue;
                }

                markers.Add(new LiveMinimapMarker("player", otherPlayer.Position.X, otherPlayer.Position.Y, otherPlayer.Name));
            }
            else if (obj is HNMO.GameLogic.NPC.Monster monster)
            {
                markers.Add(new LiveMinimapMarker("monster", monster.Position.X, monster.Position.Y, monster.Definition is { } definition ? LiveNames.English(definition.Designation) : null, monster.Definition is { } translated ? LiveNames.Vietnamese(translated.Designation) : null));
            }
        }

        foreach (var drop in map.GetDropsInRange(player.Position, range))
        {
            if (markers.Count >= LiveCharacterViewLimits.MaxMinimapMarkers)
            {
                break;
            }

            if (drop is DroppedItem di && di.Item is { } item)
            {
                markers.Add(new LiveMinimapMarker("drop", di.Position.X, di.Position.Y, item.Definition is { } definition ? LiveNames.English(definition.Name) : null, item.Definition is { } translated ? LiveNames.Vietnamese(translated.Name) : null));
            }
        }

        return ValueTask.FromResult<LiveMinimapSnapshot?>(new LiveMinimapSnapshot(
            MapId: (int)(map.Definition?.Number ?? 0),
            MapName: map.Definition is { } mapWithName ? LiveNames.English(mapWithName.Name) : string.Empty,
            CenterX: player.Position.X,
            CenterY: player.Position.Y,
            Markers: markers,
            UpdatedUtc: DateTimeOffset.UtcNow,
            MapNameVi: map.Definition is { } mapDefinition ? LiveNames.Vietnamese(mapDefinition.Name) : string.Empty));
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<LiveLootEntry>?> GetLiveLootAsync(string loginName, string characterName, string filter, int limit, CancellationToken cancellationToken)
    {
        if (!HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view"))
        {
            return ValueTask.FromResult<IReadOnlyList<LiveLootEntry>?>(null);
        }

        var player = this.FindOwnedPlayerIncludingOffline(loginName, characterName);
        if (player is null)
        {
            return ValueTask.FromResult<IReadOnlyList<LiveLootEntry>?>(null);
        }

        var boundedLimit = Math.Clamp(limit, 1, LiveCharacterSessionTracker.MaxLootEntries);
        var entries = player.LiveSessionTracker.GetLoot(filter).Take(boundedLimit).ToList();
        return ValueTask.FromResult<IReadOnlyList<LiveLootEntry>?>(entries);
    }

    /// <inheritdoc />
    public ValueTask<LiveCharacterNews?> GetLiveNewsAsync(string loginName, string characterName, string? sessionId, long lootAfter, long alertsAfter, CancellationToken cancellationToken)
        => ValueTask.FromResult(HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view")
            ? this.FindOwnedPlayerIncludingOffline(loginName, characterName)?.LiveSessionTracker.GetNews(sessionId, lootAfter, alertsAfter)
            : null);

    /// <inheritdoc />
    public string? GetLivePushPublicKey()
    {
        var settings = EventAlertsPlugIn.GetSettings(this._gameContext);
        return EventAlertStore.Open(settings.FileName).EnsureVapidKeys(settings.VapidPublicKey, settings.VapidPrivateKey).PublicKey;
    }

    /// <inheritdoc />
    public string? CheckLiveSpectatorCapacity(string loginName, string characterName, string realmKey)
    {
        if (this.FindOwnedPlayerIncludingOffline(loginName, characterName) is not { SelectedCharacter: { } character })
        {
            return LiveErrorCodes.CharacterNotFound;
        }

        return LiveSpectators.CanJoin(realmKey, loginName, character.Name);
    }

    /// <inheritdoc />
    public ValueTask<LiveSpectatorOpenResult> OpenLiveSpectatorAsync(string loginName, string characterName, string realmKey, CancellationToken cancellationToken)
    {
        if (this.FindOwnedPlayerIncludingOffline(loginName, characterName) is not { SelectedCharacter: { } character })
        {
            return ValueTask.FromResult(new LiveSpectatorOpenResult(null, LiveErrorCodes.CharacterNotFound));
        }

        var joined = LiveSpectators.TryJoin(realmKey, loginName, character.Name);
        if (joined.Session is not { } session)
        {
            return ValueTask.FromResult(new LiveSpectatorOpenResult(null, joined.ErrorCode));
        }

        try
        {
            var relay = new LiveSpectatorRelay(
                this._gameContext,
                session,
                () => this.FindOwnedPlayerIncludingOffline(session.LoginName, session.CharacterName),
                static () => HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view") && LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get().Enabled,
                player => LiveVipGateRules.IsPartAllowed(
                    LiveSessionFacts.GetVipLevel(this._gameContext, player, session.LoginName),
                    LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get().RequiredVipTierFor(LiveViewParts.WatchLive)));
            relay.Start();
            this._logger.LogInformation("Live view opened for account {LoginName} character {CharacterName}.", session.LoginName, session.CharacterName);
            return ValueTask.FromResult(new LiveSpectatorOpenResult(relay, null));
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask<LiveControlResult> ExecuteLiveControlAsync(string loginName, string characterName, LiveControlRequest request, CancellationToken cancellationToken)
    {
        var player = this.FindOwnedPlayerIncludingOffline(loginName, characterName);
        var result = await OfflinePlayer.ExecuteSafeControlAsync(
            player,
            request,
            warpToSafezoneAsync: static offline => offline.ReturnToTownAsync(),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var safeAction = SanitizeActionForLog(request.Action);
        if (result.Accepted)
        {
            this._logger.LogInformation(
                "Live control {Action} executed for account {LoginName} character {CharacterName} (stopped={Stopped}, pickupEnabled={PickupEnabled}).",
                safeAction,
                loginName,
                characterName,
                result.Stopped,
                result.PickupEnabled);
        }
        else
        {
            this._logger.LogWarning(
                "Live control {Action} rejected for account {LoginName} character {CharacterName} (status={StatusCode}, error={ErrorCode}).",
                safeAction,
                loginName,
                characterName,
                result.StatusCode,
                result.ErrorCode);
        }

        return result;
    }

    private static string SanitizeActionForLog(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return "<empty>";
        }

        var trimmed = action.Trim();
        var maxLen = Math.Min(trimmed.Length, 32);
        return string.Create(maxLen, trimmed, static (span, src) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                var c = src[i];
                span[i] = char.IsControl(c) ? '_' : c;
            }
        });
    }

    private static bool IsEligibleAccount(Player player)
        => player.Account is { IsBot: false } account
           && account.State is not (HNMO.DataModel.Entities.AccountState.Banned or HNMO.DataModel.Entities.AccountState.TemporarilyBanned);

    private Player? FindOwnedPlayerIncludingOffline(string loginName, string characterName)
    {
        var trimmedLogin = loginName?.Trim() ?? string.Empty;
        var trimmedCharacter = characterName?.Trim() ?? string.Empty;
        if (trimmedLogin.Length is 0 or > LiveCharacterViewLimits.MaxLoginNameLength
            || trimmedCharacter.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength)
        {
            return null;
        }

        // Note: GameServerAdministration.IsAvailable filters out OfflinePlayer; query OfflinePlayerManager directly.
        if (this._gameContext.OfflinePlayerManager?.TryGetPlayer(trimmedLogin, out var offline) == true
            && offline is not null
            && IsEligibleAccount(offline)
            && string.Equals(offline.SelectedCharacter?.Name, trimmedCharacter, StringComparison.OrdinalIgnoreCase))
        {
            return offline;
        }

        var online = this._gameContext.GetPlayerByCharacterName(trimmedCharacter);
        if (online is not null
            && IsEligibleAccount(online)
            && string.Equals(online.Account?.LoginName, trimmedLogin, StringComparison.OrdinalIgnoreCase))
        {
            return online;
        }

        return null;
    }
}
