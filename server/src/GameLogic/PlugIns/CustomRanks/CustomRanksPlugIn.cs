// <copyright file="CustomRanksPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CustomRanks;

using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Custom ranks and titles plug-in (OFF by default): evaluates tiers by level, master level,
/// resets, VIP tier, and completed achievements/missions, displaying active badges beside character names.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CustomRanksPlugIn_Name), Description = nameof(PlugInResources.CustomRanksPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B74F2D19-6A8C-4E05-9F31-1E8B4A7C2D53")]
public sealed class CustomRanksPlugIn :
    IPlayerStateChangedPlugIn,
    IPeriodicTaskPlugIn,
    ICharacterDeletedPlugIn,
    ISupportCustomConfiguration<CustomRankConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly Dictionary<string, string> _lastResolved = new(StringComparer.OrdinalIgnoreCase);

    private (CustomRankConfiguration Config, string PackKey, CustomRankEngine Engine)? _engine;

    /// <summary>The time of the next run, for each game server: they share this instance.</summary>
    private readonly PerServerSchedule _schedule = new();

    /// <inheritdoc />
    public CustomRankConfiguration? Configuration { get; set; }

    /// <summary>Gets the active <see cref="CustomRanksPlugIn"/> for <paramref name="gameContext"/>, or <c>null</c> when disabled.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c>.</returns>
    public static CustomRanksPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<CustomRanksPlugIn>().FirstOrDefault();

    /// <summary>Builds the character subject snapshot used to evaluate custom rank tiers.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The subject snapshot.</returns>
    public static CustomRankSubject BuildSubject(Player player)
    {
        var ch = player.SelectedCharacter;
        var name = ch?.Name ?? string.Empty;
        var level = player.Level;
        var masterLevel = (int)(player.Attributes?[Stats.MasterLevel] ?? 0f);
        var resets = (int)(player.Attributes?[Stats.Resets] ?? 0f);
        var vipLevel = 0;
        if (HNMO.GameLogic.PlugIns.Vip.VipPlugIn.ArePerksAllowed(player.GameContext))
        {
            var fromAttr = (int)(player.Attributes?[Stats.IsVip] ?? 0f);
            var fromAcct = player.Account is { } acc
                ? (int)acc.GetAccountAttributeValue(Stats.IsVip, DateTime.UtcNow)
                : 0;
            vipLevel = Math.Max(fromAttr, fromAcct);
        }

        var missionsClaimed = 0;
        if (ch is not null && MissionsPlugIn.Get(player.GameContext) is { } missions)
        {
            missionsClaimed = missions.GetEngine().GetAchievementCount(ch.Id.ToString("N"));
        }

        // The HNMO Arena's ranked rating, from the shared database (a copy refreshed every minute).
        var arenaRating = 0;
        if (player.Account?.LoginName is { Length: > 0 } login && Persistence.ArenaShared.Current is { } arena)
        {
            try
            {
                arenaRating = arena.GetRating(login) ?? 0;
            }
            catch (Exception ex)
            {
                player.Logger.LogDebug(ex, "Custom ranks: the arena rating couldn't be read.");
            }
        }

        return new CustomRankSubject(name, level, masterLevel, resets, vipLevel, missionsClaimed, arenaRating);
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new CustomRankConfiguration();

    /// <inheritdoc />
    public void ForceStart() => this._schedule.ForceStart();

    /// <summary>Gets or creates the engine paired with the active configuration and current Studio pack slice.</summary>
    /// <returns>The custom rank engine.</returns>
    public CustomRankEngine GetEngine()
    {
        var cfg = this.Configuration ??= new CustomRankConfiguration();
        var studioSlice = CustomVisualsSliceBuilder.BuildSlice(ResolveCurrentRealmKey(), DateTimeOffset.UtcNow);
        var packKey = studioSlice.Enabled
            ? $"{studioSlice.Revision}:{studioSlice.ExpiresAtUtc?.UtcTicks ?? 0}:{studioSlice.Titles.Count}:{studioSlice.RankBadges.Count}"
            : "off";
        if (this._engine is { } cached && ReferenceEquals(cached.Config, cfg) && cached.PackKey == packKey)
        {
            return cached.Engine;
        }

        var store = CustomRankStore.Open(cfg.FileName);
        var effectiveConfig = MergeWithStudioPack(cfg, studioSlice);
        var engine = new CustomRankEngine(effectiveConfig, store);
        this._engine = (cfg, packKey, engine);
        return engine;
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld && player.SelectedCharacter is not null)
        {
            await this.BroadcastSnapshotAsync(player.GameContext).ConfigureAwait(false);
        }
        else if (previousState == PlayerState.EnteredWorld && currentState != PlayerState.EnteredWorld && player.SelectedCharacter is { } left)
        {
            lock (this._lastResolved)
            {
                this._lastResolved.Remove(left.Name);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (!this._schedule.TryStartRun(gameContext, TimeSpan.FromSeconds(15)))
        {
            return;
        }

        var cfg = this.Configuration ?? new CustomRankConfiguration();
        if (!cfg.Enabled)
        {
            return;
        }

        var engine = this.GetEngine();
        var changed = false;
        var online = await gameContext.GetPlayersAsync().ConfigureAwait(false);
        lock (this._lastResolved)
        {
            foreach (var p in online)
            {
                if (p.SelectedCharacter is null)
                {
                    continue;
                }

                var subject = BuildSubject(p);
                var activeId = engine.ResolveActiveTier(subject)?.Id ?? string.Empty;
                if (!this._lastResolved.TryGetValue(subject.CharacterName, out var prev)
                    || !string.Equals(prev, activeId, StringComparison.OrdinalIgnoreCase))
                {
                    this._lastResolved[subject.CharacterName] = activeId;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            await this.BroadcastSnapshotAsync(gameContext).ConfigureAwait(false);
        }
    }

    /// <summary>Selects a rank tier (or <c>auto</c>) for <paramref name="player"/> and broadcasts updated state.</summary>
    /// <param name="player">The requesting player.</param>
    /// <param name="rankId">Requested rank id or empty/<c>auto</c>.</param>
    /// <returns>Outcome tuple with localized messages.</returns>
    public async ValueTask<(bool Ok, string MessageEn, string MessageVi)> SelectRankAsync(Player player, string? rankId)
    {
        var cfg = this.Configuration ?? new CustomRankConfiguration();
        var engine = this.GetEngine();
        if (!cfg.Enabled)
        {
            return (false, "Custom ranks are currently disabled.", "Danh hiệu tùy chỉnh hiện đang tắt.");
        }

        var subject = BuildSubject(player);
        if (!engine.TrySelectRank(subject, rankId, out var errorEn, out var errorVi))
        {
            return (false, errorEn, errorVi);
        }

        var active = engine.ResolveActiveTier(subject);
        lock (this._lastResolved)
        {
            this._lastResolved[subject.CharacterName] = active?.Id ?? string.Empty;
        }

        await this.BroadcastSnapshotAsync(player.GameContext).ConfigureAwait(false);
        return active is null
            ? (true, "Active title cleared (no rank unlocked yet).", "Đã đặt lại danh hiệu tự động (chưa mở khóa cấp nào).")
            : (true, $"Active title set to {active.TitleEn}.", $"Đã chọn danh hiệu: {active.TitleVi}.");
    }

    /// <summary>Sends the custom rank snapshot directly to <paramref name="player"/>.</summary>
    /// <param name="player">Target player.</param>
    /// <param name="requested">Whether requested by a web packet.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendStateAsync(Player player, bool requested = true)
    {
        var online = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var studioSlice = CustomVisualsSliceBuilder.BuildSlice(ResolveCurrentRealmKey(), DateTimeOffset.UtcNow);
        var json = this.BuildPayloadJson(player, online, studioSlice);
        await player.InvokeViewPlugInAsync<IHnmoCustomRanksViewPlugIn>(v => v.ShowCustomRanksStateAsync(json, requested)).ConfigureAwait(false);
    }

    /// <summary>Broadcasts updated active titles to all connected web clients that support the packet.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The task.</returns>
    public async ValueTask BroadcastSnapshotAsync(IGameContext gameContext)
    {
        var online = await gameContext.GetPlayersAsync().ConfigureAwait(false);
        var studioSlice = CustomVisualsSliceBuilder.BuildSlice(ResolveCurrentRealmKey(), DateTimeOffset.UtcNow);
        foreach (var viewer in online)
        {
            if (viewer.SelectedCharacter is null)
            {
                continue;
            }

            var json = this.BuildPayloadJson(viewer, online, studioSlice);
            await viewer.InvokeViewPlugInAsync<IHnmoCustomRanksViewPlugIn>(v => v.ShowCustomRanksStateAsync(json, requested: false)).ConfigureAwait(false);
        }
    }

    private static string EscapeNonAscii(string json)
    {
        var sb = new StringBuilder(json.Length);
        foreach (var c in json)
        {
            if (c <= 0x7F)
            {
                sb.Append(c);
            }
            else
            {
                sb.Append("\\u").Append(((int)c).ToString("x4"));
            }
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    public void CharacterDeleted(Player player, Character deletedCharacter)
    {
        if (deletedCharacter?.Name is not { Length: > 0 } name)
        {
            return;
        }

        var cfg = this.Configuration ?? new CustomRankConfiguration();
        CustomRankStore.Open(cfg.FileName).DeleteCharacter(name);
        lock (this._lastResolved)
        {
            this._lastResolved.Remove(name);
        }
    }

    /// <summary>Removes a deleted character's titles/badges when <see cref="CustomRanksPlugIn"/> is inactive (matching <see cref="PlayerRanking.PlayerRankingPlugIn.ForgetDeletedCharacterWhenInactive"/>).</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="characterName">The deleted character name.</param>
    internal static void ForgetDeletedCharacterWhenInactive(IGameContext gameContext, string? characterName)
    {
        if (gameContext is null || string.IsNullOrWhiteSpace(characterName) || Get(gameContext) is not null)
        {
            return;
        }

        var fileName = new CustomRankConfiguration().FileName;
        var rawConfig = gameContext.PlugInManager?.GetConfiguration(typeof(CustomRanksPlugIn).GUID)?.CustomConfiguration
            ?? gameContext.Configuration?.PlugInConfigurations
                ?.FirstOrDefault(p => p.TypeId == typeof(CustomRanksPlugIn).GUID)
                ?.CustomConfiguration;
        if (!string.IsNullOrWhiteSpace(rawConfig))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<CustomRankConfiguration>(rawConfig);
                if (!string.IsNullOrWhiteSpace(parsed?.FileName))
                {
                    fileName = parsed.FileName;
                }
            }
            catch (JsonException)
            {
                // Fall back to default state file name.
            }
        }

        CustomRankStore.Open(fileName).DeleteCharacter(characterName);
    }

    /// <summary>Merges active Studio pack titles and badges next to configured tiers without mutating <paramref name="config"/>.</summary>
    /// <param name="config">The host's custom rank configuration.</param>
    /// <param name="studioSlice">The active Studio visuals slice, or <c>null</c> / disabled when missing or expired.</param>
    /// <returns>A configuration containing configured tiers plus active Studio pack entries.</returns>
    public static CustomRankConfiguration MergeWithStudioPack(
        CustomRankConfiguration config,
        CustomVisualsSliceBuilder.CustomVisualsSlice? studioSlice)
    {
        if (studioSlice is not { Enabled: true } || (studioSlice.Titles.Count == 0 && studioSlice.RankBadges.Count == 0))
        {
            return config;
        }

        var merged = new List<CustomRankTierConfig>(config.Tiers ?? []);
        var seenIds = new HashSet<string>(
            merged.Select(t => t.Id).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.OrdinalIgnoreCase);

        foreach (var title in studioSlice.Titles)
        {
            var sanitizedId = CustomRankStore.SanitizeKey(title.Id);
            if (sanitizedId is null || !seenIds.Add(sanitizedId))
            {
                continue;
            }

            merged.Add(new CustomRankTierConfig
            {
                Id = sanitizedId,
                Enabled = true,
                Priority = 100,
                TitleEn = title.TitleEn,
                TitleVi = title.TitleVi,
                ColorHex = title.ColorHex,
                RequiredAchievementKey = sanitizedId,
            });
        }

        foreach (var badge in studioSlice.RankBadges)
        {
            var badgeId = $"badge_{badge.TierIndex}";
            if (!seenIds.Add(badgeId))
            {
                continue;
            }

            merged.Add(new CustomRankTierConfig
            {
                Id = badgeId,
                Enabled = true,
                Priority = 50 + badge.TierIndex,
                TitleEn = $"Badge Tier {badge.TierIndex}",
                TitleVi = $"Huy hiệu bậc {badge.TierIndex}",
                ColorHex = "#ffd166",
                RequiredAchievementKey = badgeId,
            });
        }

        return new CustomRankConfiguration
        {
            Enabled = config.Enabled,
            ShowByNameplate = config.ShowByNameplate,
            ShowInChat = config.ShowInChat,
            FileName = config.FileName,
            Tiers = merged,
        };
    }

    /// <summary>Builds the shared JSON state payload delivered to both web and installed game clients (<c>F5 49</c>).</summary>
    /// <param name="config">The custom rank configuration.</param>
    /// <param name="store">The single custom rank store.</param>
    /// <param name="viewer">Optional viewer subject snapshot.</param>
    /// <param name="onlineSubjects">Active online player subjects.</param>
    /// <param name="studioSlice">Optional active Studio pack visuals slice for the season.</param>
    /// <returns>ASCII-escaped JSON payload.</returns>
    public static string BuildSharedPayloadJson(
        CustomRankConfiguration config,
        CustomRankStore store,
        CustomRankSubject? viewer,
        IReadOnlyList<CustomRankSubject> onlineSubjects,
        CustomVisualsSliceBuilder.CustomVisualsSlice? studioSlice = null)
    {
        var effectiveConfig = MergeWithStudioPack(config, studioSlice);
        var engine = new CustomRankEngine(effectiveConfig, store);
        var activePlayers = new List<object>();

        if (effectiveConfig.Enabled)
        {
            foreach (var sub in onlineSubjects)
            {
                var tier = engine.ResolveActiveTier(sub);
                if (tier is null)
                {
                    continue;
                }

                activePlayers.Add(new
                {
                    name = sub.CharacterName,
                    rankId = tier.Id,
                    titleEn = tier.TitleEn,
                    titleVi = tier.TitleVi,
                    colorHex = tier.ColorHex,
                });
            }
        }

        object? me = null;
        if (viewer is not null)
        {
            var record = store.GetCharacter(viewer.CharacterName);
            var unlocked = effectiveConfig.Enabled ? engine.GetUnlockedTiers(viewer) : [];
            var resolved = effectiveConfig.Enabled ? engine.ResolveActiveTier(viewer) : null;
            var grantedIds = record?.AchievementKeys is { Count: > 0 } keys ? keys.ToList() : [];
            var activeId = resolved?.Id ?? string.Empty;
            me = new
            {
                character = viewer.CharacterName,
                selectedRankId = record?.SelectedRankId ?? string.Empty,
                resolvedRankId = activeId,
                activeTitleId = activeId,
                activeBadgeId = activeId,
                grantedIds,
                titleEn = resolved?.TitleEn ?? string.Empty,
                titleVi = resolved?.TitleVi ?? string.Empty,
                colorHex = resolved?.ColorHex ?? "#ffd166",
                unlockedIds = unlocked.Select(t => t.Id).ToList(),
                stats = new
                {
                    level = viewer.Level,
                    masterLevel = viewer.MasterLevel,
                    resets = viewer.Resets,
                    vipLevel = viewer.VipLevel,
                    missionsClaimed = viewer.MissionsClaimed,
                    achievementKeys = grantedIds,
                },
            };
        }

        var tiers = (effectiveConfig.Tiers ?? []).Where(t => t.Enabled).OrderByDescending(t => t.Priority).Select(t => new
        {
            id = t.Id,
            priority = t.Priority,
            titleEn = t.TitleEn,
            titleVi = t.TitleVi,
            colorHex = t.ColorHex,
            minLevel = t.MinLevel,
            minMasterLevel = t.MinMasterLevel,
            minResets = t.MinResets,
            minVipLevel = t.MinVipLevel,
            minMissionsClaimed = t.MinMissionsClaimed,
            requiredAchievementKey = t.RequiredAchievementKey,
        }).ToList();

        var payload = new
        {
            v = 1,
            enabled = config.Enabled,
            showByNameplate = config.ShowByNameplate,
            showInChat = config.ShowInChat,
            me,
            tiers,
            players = activePlayers,
        };

        return EscapeNonAscii(JsonSerializer.Serialize(payload, JsonOptions));
    }

    /// <summary>Resolves the current server's Studio realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    /// <returns>The normalized realm key.</returns>
    public static string ResolveCurrentRealmKey()
    {
        var instance = HnmoSeasonInstance.Current?.Trim().ToLowerInvariant();
        return instance switch
        {
            "classic-0.97d" or "0.97d" or "classic" => "classic",
            "s9" or "season9" => "s9",
            "arena" => "arena",
            _ => "s6",
        };
    }

    private string BuildPayloadJson(Player viewer, IList<Player> online, CustomVisualsSliceBuilder.CustomVisualsSlice studioSlice)
    {
        var cfg = this.Configuration ?? new CustomRankConfiguration();
        var store = CustomRankStore.Open(cfg.FileName);
        var onlineSubjects = online.Where(p => p.SelectedCharacter is not null).Select(BuildSubject).ToList();
        var mySub = viewer.SelectedCharacter is not null ? BuildSubject(viewer) : null;
        return BuildSharedPayloadJson(cfg, store, mySub, onlineSubjects, studioSlice);
    }
}
