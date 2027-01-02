// <copyright file="PlayerRankingPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PlayerRanking;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// In-game Player Ranking panel (<c>Shift+H</c> / <c>/rank</c>) and bulk Add Stats window (<c>Shift+A</c>) plug-in.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerRankingPlugIn_Name), Description = nameof(PlugInResources.PlayerRankingPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8B5C1F42-9E04-4A7D-B621-3C8F9D0E2A45")]
public sealed class PlayerRankingPlugIn :
    IFeaturePlugIn,
    IPeriodicTaskPlugIn,
    IAttackableGotKilledPlugIn,
    ICharacterDeletedPlugIn,
    ISupportCustomConfiguration<PlayerRankingConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private static readonly TimeSpan PlayTimeTickInterval = TimeSpan.FromMinutes(1);

    private readonly IncreaseStatsAction _increaseStatsAction = new();
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private readonly object _storeLock = new();
    private readonly ConcurrentDictionary<byte, DateTime> _nextPlayTimeTickByServer = new();
    private StoreBinding? _storeBinding;
    private CachedSnapshot? _cached;

    /// <inheritdoc />
    public PlayerRankingConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets the active <see cref="PlayerRankingPlugIn"/> from <paramref name="gameContext"/>, or <c>null</c> when disabled.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in instance, or <c>null</c>.</returns>
    public static PlayerRankingPlugIn? Get(IGameContext gameContext) =>
        gameContext?.FeaturePlugIns?.GetPlugIn<PlayerRankingPlugIn>();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PlayerRankingConfiguration();

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        var player = killer as Player ?? (killer as IPlayerSurrogate)?.Owner ?? (killer as Monster)?.SummonedBy;
        if (player is null
            || player is OfflinePlayer
            || player.IsTemplatePlayer
            || player.Account is not { IsBot: false }
            || player.SelectedCharacter is not { CharacterStatus: CharacterStatus.Normal } killerChar
            || string.IsNullOrWhiteSpace(killerChar.Name))
        {
            return ValueTask.CompletedTask;
        }

        if (killed is Player victim
            && !ReferenceEquals(victim, player)
            && !victim.IsTemplatePlayer
            && victim.Account?.IsBot != true
            && victim.SelectedCharacter is not null
            && victim.DuelRoom is null
            && victim.CurrentMiniGame is null
            && !string.Equals(victim.Account?.LoginName, player.Account.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            var stats = this.GetStatsStore();
            stats.RecordDefeatedPlayer(killerChar.Name, DateTime.UtcNow);
            stats.EndStreak(victim.SelectedCharacter.Name);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var serverId = (gameContext as IGameServerContext)?.Id ?? 0;
        var now = DateTime.UtcNow;
        if (this._nextPlayTimeTickByServer.TryGetValue(serverId, out var nextAt) && now < nextAt)
        {
            return;
        }

        this._nextPlayTimeTickByServer[serverId] = now + PlayTimeTickInterval;
        await this.RecordPlayTimeTickAsync(gameContext, now, 1).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart() => this._nextPlayTimeTickByServer.Clear();

    /// <summary>
    /// Sends the current ranking and add-stats state to <paramref name="player"/>.
    /// </summary>
    /// <param name="player">The requesting player.</param>
    /// <param name="requested">Whether the request originated from a web client packet.</param>
    public async ValueTask SendStateAsync(Player player, bool requested = true)
    {
        var cfg = this.Configuration ?? new PlayerRankingConfiguration();
        var topCount = Math.Clamp(cfg.TopCount, 5, 100);
        var isVi = player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

        if (!cfg.EnableRankings && !cfg.EnableBulkAddStats)
        {
            await player.ShowBlueMessageAsync(isVi
                ? "Bảng xếp hạng và Cộng điểm nhanh hiện đang tắt bởi quản trị viên."
                : "Rankings and bulk Add Stats are currently disabled by the administrator.").ConfigureAwait(false);
            return;
        }

        var showBots = BotFairnessRules.ShouldShowBotsOnRankings(player.GameContext);
        var snapshot = cfg.EnableRankings
            ? await this.GetOrRefreshSnapshotAsync(player.GameContext, cfg, topCount, showBots).ConfigureAwait(false)
            : new CachedSnapshot(DateTimeOffset.UtcNow, topCount, false, false, false, false, false, false, [], [], [], [], [], []);

        var onlinePlayers = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var realOnlineNames = new HashSet<string>(
            onlinePlayers
                .Where(p => p.SelectedCharacter is not null && p.Account?.IsBot != true)
                .Select(p => p.SelectedCharacter!.Name),
            StringComparer.OrdinalIgnoreCase);
        var rankingOnlineNames = showBots
            ? new HashSet<string>(
                onlinePlayers
                    .Where(p => p.SelectedCharacter is not null)
                    .Select(p => p.SelectedCharacter!.Name),
                StringComparer.OrdinalIgnoreCase)
            : realOnlineNames;

        var characters = snapshot.Characters.Select((c, index) => new
        {
            rank = index + 1,
            name = c.Name,
            className = c.ClassName,
            level = c.Level,
            masterLevel = c.MasterLevel,
            resets = c.Resets,
            online = cfg.ShowOnlineStatus && rankingOnlineNames.Contains(c.Name),
        }).ToList();

        var byClass = cfg.ShowClassRankings
            ? snapshot.ByClass.Select(board => new
            {
                className = board.ClassName,
                entries = board.Entries.Select((c, index) => new
                {
                    rank = index + 1,
                    name = c.Name,
                    className = c.ClassName,
                    level = c.Level,
                    masterLevel = c.MasterLevel,
                    resets = c.Resets,
                    online = cfg.ShowOnlineStatus && rankingOnlineNames.Contains(c.Name),
                }).ToList(),
            }).ToList()
            : [];

        var defeated = cfg.ShowDefeatedRankings
            ? snapshot.Defeated.Select((c, index) => new
            {
                rank = index + 1,
                name = c.Name,
                className = c.ClassName,
                level = c.Level,
                masterLevel = c.MasterLevel,
                resets = c.Resets,
                defeatedPlayers = c.DefeatedPlayers,
                online = cfg.ShowOnlineStatus && realOnlineNames.Contains(c.Name),
            }).ToList()
            : [];

        var playTime = cfg.ShowPlayTimeRankings
            ? snapshot.PlayTime.Select((c, index) => new
            {
                rank = index + 1,
                name = c.Name,
                className = c.ClassName,
                level = c.Level,
                masterLevel = c.MasterLevel,
                resets = c.Resets,
                playMinutes = c.PlayMinutes,
                online = cfg.ShowOnlineStatus && realOnlineNames.Contains(c.Name),
            }).ToList()
            : [];

        var online = cfg.ShowOnlineLeaderboard
            ? PlayerRankingEngine.BuildOnlineRanking(onlinePlayers, topCount, excludeBots: !showBots)
            : [];

        var myName = player.SelectedCharacter?.Name ?? string.Empty;
        var myFound = characters.FirstOrDefault(c => c.name.Equals(myName, StringComparison.OrdinalIgnoreCase));
        var myStats = this.GetStatsStore(cfg).GetCharacter(myName);
        var myRank = new
        {
            name = myName,
            rank = myFound?.rank ?? 0,
            level = (int)(player.Attributes?[Stats.Level] ?? player.Level),
            masterLevel = (int)(player.Attributes?[Stats.MasterLevel] ?? 0),
            resets = (int)(player.Attributes?[Stats.Resets] ?? 0),
            levelUpPoints = player.SelectedCharacter?.LevelUpPoints ?? 0,
            defeatedPlayers = myStats?.DefeatedPlayers ?? 0,
            playMinutes = myStats?.PlayMinutes ?? 0L,
        };

        var payload = new
        {
            enableRankings = cfg.EnableRankings,
            enableBulkAddStats = cfg.EnableBulkAddStats,
            showByClass = cfg.ShowClassRankings,
            showDefeated = cfg.ShowDefeatedRankings,
            showPlayTime = cfg.ShowPlayTimeRankings,
            showOnline = cfg.ShowOnlineLeaderboard,
            showGuilds = cfg.ShowGuildRankings,
            showEvents = cfg.ShowEventRankings,
            topCount,
            updatedAtUtc = snapshot.UpdatedAtUtc.ToString("O"),
            myRank,
            characters,
            byClass,
            defeated,
            playTime,
            online,
            guilds = snapshot.Guilds,
            events = snapshot.Events,
        };

        await player.InvokeViewPlugInAsync<IHnmoRankingViewPlugIn>(
            p => p.ShowRankingStateAsync(PlayerRankingEngine.SerializeAscii(payload), requested)).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates and distributes multiple stat points from the Add Stats window in a single request.
    /// </summary>
    /// <param name="player">The player distributing stat points.</param>
    /// <param name="payload">JSON allocation payload (<c>str</c>, <c>agi</c>, <c>vit</c>, <c>ene</c>, <c>cmd</c>).</param>
    public async ValueTask HandleBulkAddStatsAsync(Player player, string payload)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        var cfg = this.Configuration ?? new PlayerRankingConfiguration();
        var isVi = player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

        if (!cfg.EnableBulkAddStats)
        {
            await player.ShowBlueMessageAsync(isVi
                ? "Cửa sổ cộng điểm nhanh hiện đang tắt."
                : "Bulk Add Stats is currently disabled.").ConfigureAwait(false);
            return;
        }

        if (player.CurrentMiniGame is not null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AddingMultiplePointsWhileMiniGameNotAllowed)).ConfigureAwait(false);
            return;
        }

        var allowsCommand = character.CharacterClass?.GetStatAttribute(Stats.BaseLeadership)?.IncreasableByPlayer == true;
        var plan = PlayerRankingEngine.PlanBulkAddStats(payload, character.LevelUpPoints, allowsCommand);
        if (!plan.Valid)
        {
            var errMsg = plan.ErrorCode switch
            {
                "insufficient_points" => isVi
                    ? "Số điểm cộng vượt quá số điểm tiềm năng hiện có."
                    : "Requested points exceed your available Level-Up Points.",
                "no_command" => isVi
                    ? "Nhân vật của bạn không có chỉ số Mệnh Lệnh (Command)."
                    : "Your character class cannot add points to Command.",
                "negative" => isVi
                    ? "Số điểm cộng không được là số âm."
                    : "Stat point amounts cannot be negative.",
                _ => isVi
                    ? "Vui lòng nhập số điểm hợp lệ để cộng."
                    : "Please enter valid stat points to allocate.",
            };
            await player.ShowBlueMessageAsync(errMsg).ConfigureAwait(false);
            return;
        }

        var allocations = new (AttributeDefinition Attr, int Amount, string LabelEn, string LabelVi)[]
        {
            (Stats.BaseStrength, plan.Strength, "STR", "Sức mạnh"),
            (Stats.BaseAgility, plan.Agility, "AGI", "Nhanh nhẹn"),
            (Stats.BaseVitality, plan.Vitality, "VIT", "Thể lực"),
            (Stats.BaseEnergy, plan.Energy, "ENE", "Năng lượng"),
            (Stats.BaseLeadership, plan.Command, "CMD", "Mệnh Lệnh"),
        };

        var appliedParts = new List<string>();
        foreach (var (attr, amount, labelEn, labelVi) in allocations)
        {
            if (amount <= 0)
            {
                continue;
            }

            var remaining = amount;
            while (remaining > 0 && character.LevelUpPoints > 0)
            {
                var before = (int)(player.Attributes?[attr] ?? 0);
                var chunk = (ushort)Math.Min(remaining, ushort.MaxValue);
                await this._increaseStatsAction.IncreaseStatsAsync(player, attr, chunk).ConfigureAwait(false);
                var added = Math.Max(0, (int)(player.Attributes?[attr] ?? 0) - before);
                if (added == 0)
                {
                    break;
                }

                remaining -= added;
            }

            var actualAdded = amount - remaining;
            if (actualAdded > 0)
            {
                appliedParts.Add($"+{actualAdded:N0} {(isVi ? labelVi : labelEn)}");
            }
        }

        if (appliedParts.Count > 0)
        {
            var summary = string.Join(", ", appliedParts);
            await player.ShowBlueMessageAsync(isVi
                ? $"Đã cộng điểm thành công: {summary}. Còn lại: {character.LevelUpPoints:N0} điểm."
                : $"Added stats: {summary}. Remaining points: {character.LevelUpPoints:N0}.").ConfigureAwait(false);
        }

        await this.SendStateAsync(player, requested: true).ConfigureAwait(false);
    }

    private static async ValueTask<IReadOnlyList<GuildEntry>> LoadGuildRankingsAsync(IGameContext gameContext, IPlayerContext context, int topCount)
    {
        try
        {
            using var guildCtx = gameContext.PersistenceContextProvider.CreateNewGuildContext();
            var all = await guildCtx.GetAsync<HNMO.DataModel.Entities.Guild>().ConfigureAwait(false);

            // The guilds which bots founded are no rivals of the players.
            var masters = await guildCtx.GetGuildMasterNamesAsync().ConfigureAwait(false);
            var bots = await context.ReadBotAccountKeysAsync().ConfigureAwait(false);
            return all
                .Where(g => !string.IsNullOrWhiteSpace(g.Name) && !(masters.TryGetValue(g.Id, out var master) && bots.Contains(master)))
                .OrderByDescending(g => g.Score)
                .ThenByDescending(g => g.Members?.Count ?? 0)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Take(topCount)
                .Select((g, idx) => new GuildEntry
                {
                    Rank = idx + 1,
                    Name = g.Name!,
                    Score = g.Score,
                    MemberCount = g.Members?.Count ?? 0,
                    Alliance = g.Hostility?.Name ?? string.Empty,
                })
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static async ValueTask<IReadOnlyList<EventBoardEntry>> LoadEventRankingsAsync(IGameContext gameContext, IPlayerContext context, int perEventCount)
    {
        var boards = new List<EventBoardEntry>();
        try
        {
            var classNames = gameContext.Configuration.CharacterClasses
                .ToDictionary(c => c.GetId(), c => c.Name.ToString() ?? string.Empty);

            var groupedDefs = gameContext.Configuration.MiniGameDefinitions
                .Where(d => d.SaveRankingStatistics)
                .GroupBy(d => d.Type)
                .OrderBy(g => g.Key);

            foreach (var group in groupedDefs)
            {
                var ids = group.Select(d => d.GetId()).ToList();
                if (ids.Count == 0)
                {
                    continue;
                }

                var rows = await context.GetMiniGameLeaderboardAsync(ids, null, perEventCount).ConfigureAwait(false);
                var entries = rows
                    .Select((r, idx) => new EventPlayerEntry
                    {
                        Rank = idx + 1,
                        Name = r.CharacterName,
                        ClassName = r.CharacterClassId is { } cid && classNames.TryGetValue(cid, out var cls) ? cls : string.Empty,
                        TotalScore = r.TotalScore,
                        GameCount = r.GameCount,
                    })
                    .ToList();
                boards.Add(new EventBoardEntry { EventType = group.Key.ToString(), Entries = entries });
            }
        }
        catch
        {
            // Keep characters/guilds available even if mini-game leaderboard query isn't populated.
        }

        return boards;
    }

    /// <inheritdoc />
    public void CharacterDeleted(Player player, Character deletedCharacter)
    {
        // A new character with the same name must not inherit the deleted character's kills or play time.
        this.ForgetCharacter(deletedCharacter?.Name);
    }

    internal bool ForgetCharacter(string? characterName)
    {
        var removed = this.GetStatsStore().ForgetCharacter(characterName);
        this._cached = null;
        return removed;
    }

    internal static void ForgetDeletedCharacterWhenInactive(IGameContext gameContext, string? characterName)
    {
        if (gameContext is null || string.IsNullOrWhiteSpace(characterName) || Get(gameContext) is not null)
        {
            return;
        }

        var fileName = HnmoStateStore.StateFileName;
        var rawConfig = gameContext.PlugInManager?.GetConfiguration(typeof(PlayerRankingPlugIn).GUID)?.CustomConfiguration
            ?? gameContext.Configuration?.PlugInConfigurations
                ?.FirstOrDefault(p => p.TypeId == typeof(PlayerRankingPlugIn).GUID)
                ?.CustomConfiguration;
        if (!string.IsNullOrWhiteSpace(rawConfig))
        {
            try
            {
                var parsed = System.Text.Json.JsonSerializer.Deserialize<PlayerRankingConfiguration>(rawConfig);
                if (!string.IsNullOrWhiteSpace(parsed?.FileName))
                {
                    fileName = parsed.FileName;
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // Fall back to default state file name.
            }
        }

        PlayerRankingStatsStore.Open(fileName).ForgetCharacter(characterName);
    }

    internal PlayerRankingStatsStore GetStatsStore(PlayerRankingConfiguration? config = null)
    {
        var cfg = config ?? this.Configuration ?? new PlayerRankingConfiguration();
        var fileName = cfg.FileName ?? string.Empty;
        lock (this._storeLock)
        {
            if (this._storeBinding is { } existing && string.Equals(existing.FileName, fileName, StringComparison.Ordinal))
            {
                return existing.Store;
            }

            var store = PlayerRankingStatsStore.Open(fileName);
            this._storeBinding = new StoreBinding(fileName, store);
            return store;
        }
    }

    internal async ValueTask RecordPlayTimeTickAsync(IGameContext gameContext, DateTime utcNow, long minutes = 1)
    {
        var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
        var activeNames = players
            .Where(p => p is not OfflinePlayer
                     && p.Account is { IsBot: false }
                     && !p.IsTemplatePlayer
                     && p.PlayerState.CurrentState == PlayerState.EnteredWorld
                     && p.SelectedCharacter is { CharacterStatus: CharacterStatus.Normal } c
                     && !string.IsNullOrWhiteSpace(c.Name))
            .Select(p => p.SelectedCharacter!.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (activeNames.Count > 0)
        {
            this.GetStatsStore().RecordPlayMinutes(activeNames, minutes, utcNow);
        }
    }

    private static async ValueTask<IReadOnlyList<ClassBoardEntry>> LoadByClassRankingsAsync(
        IGameContext gameContext,
        IPlayerContext context,
        int perClassCount,
        bool includeBots)
    {
        var allClasses = gameContext.Configuration.CharacterClasses.ToList();
        var activeById = allClasses
            .Where(c => c.IsActive && (!ClassicRules.Active || ClassicRules.AllowedCharacterClassNumbers.Contains(c.Number)))
            .ToDictionary(c => c.GetId());
        if (activeById.Count == 0)
        {
            return [];
        }

        var nextIds = activeById.Values
            .Where(c => c.NextGenerationClass is not null)
            .Select(c => c.NextGenerationClass!.GetId())
            .ToHashSet();

        var roots = activeById.Values
            .Where(c => !nextIds.Contains(c.GetId()))
            .OrderBy(c => c.Number)
            .ThenBy(c => c.Name.ToString(), StringComparer.Ordinal)
            .ToList();

        var boards = new List<ClassBoardEntry>(roots.Count);
        foreach (var root in roots)
        {
            var ids = new List<Guid>();
            var visited = new HashSet<Guid>();
            var current = root;
            while (current is not null && visited.Add(current.GetId()))
            {
                if (activeById.ContainsKey(current.GetId()))
                {
                    ids.Add(current.GetId());
                }

                current = current.NextGenerationClass;
            }

            if (ids.Count == 0)
            {
                continue;
            }

            var rows = await context.GetCharacterRankingsByClassAsync(
                ids,
                Stats.Level.Id,
                Stats.MasterLevel.Id,
                Stats.Resets.Id,
                perClassCount,
                includeBots).ConfigureAwait(false);
            var entries = rows
                .Select(c => new CharacterEntry(c.Name, c.CharacterClassName, c.Level, c.MasterLevel, c.Resets))
                .ToList();
            boards.Add(new ClassBoardEntry(root.Name.ToString() ?? string.Empty, entries));
        }

        return boards;
    }

    private static async ValueTask<(IReadOnlyList<DefeatedEntry> Defeated, IReadOnlyList<PlayTimeEntry> PlayTime)> LoadTrackedStatsRankingsAsync(
        IPlayerContext context,
        PlayerRankingStatsStore store,
        PlayerRankingConfiguration cfg,
        int topCount)
    {
        var candidateLimit = Math.Min(200, Math.Max(topCount * 3, 50));
        var topDefeatedRecords = cfg.ShowDefeatedRankings ? store.GetTopDefeated(candidateLimit) : [];
        var topPlayRecords = cfg.ShowPlayTimeRankings ? store.GetTopPlayTime(candidateLimit) : [];

        var allNames = topDefeatedRecords
            .Select(r => r.CharacterName)
            .Concat(topPlayRecords.Select(r => r.CharacterName))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (allNames.Count == 0)
        {
            return ([], []);
        }

        var summaries = await context.GetCharacterSummariesByNamesAsync(
            allNames,
            Stats.Level.Id,
            Stats.MasterLevel.Id,
            Stats.Resets.Id).ConfigureAwait(false);

        var defeated = topDefeatedRecords
            .Where(r => summaries.ContainsKey(r.CharacterName))
            .Take(topCount)
            .Select(r =>
            {
                var summary = summaries[r.CharacterName];
                return new DefeatedEntry(summary.Name, summary.CharacterClassName, summary.Level, summary.MasterLevel, summary.Resets, r.DefeatedPlayers);
            })
            .ToList();

        var playTime = topPlayRecords
            .Where(r => summaries.ContainsKey(r.CharacterName))
            .Take(topCount)
            .Select(r =>
            {
                var summary = summaries[r.CharacterName];
                return new PlayTimeEntry(summary.Name, summary.CharacterClassName, summary.Level, summary.MasterLevel, summary.Resets, r.PlayMinutes);
            })
            .ToList();

        return (defeated, playTime);
    }

    private async Task<CachedSnapshot> GetOrRefreshSnapshotAsync(IGameContext gameContext, PlayerRankingConfiguration cfg, int topCount, bool showBots)
    {
        static bool Matches(CachedSnapshot s, PlayerRankingConfiguration cfg, int topCount, bool showBots) =>
            s.TopCount == topCount
            && s.ShowByClass == cfg.ShowClassRankings
            && s.ShowDefeated == cfg.ShowDefeatedRankings
            && s.ShowPlayTime == cfg.ShowPlayTimeRankings
            && s.ShowGuilds == cfg.ShowGuildRankings
            && s.ShowEvents == cfg.ShowEventRankings
            && s.ShowBots == showBots;

        var cacheSpan = TimeSpan.FromSeconds(Math.Clamp(cfg.CacheSeconds, 0, 300));
        var now = DateTimeOffset.UtcNow;
        if (this._cached is { } existing && Matches(existing, cfg, topCount, showBots) && cacheSpan > TimeSpan.Zero && now - existing.UpdatedAtUtc < cacheSpan)
        {
            return existing;
        }

        await this._cacheLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._cached is { } fresh && Matches(fresh, cfg, topCount, showBots) && cacheSpan > TimeSpan.Zero && DateTimeOffset.UtcNow - fresh.UpdatedAtUtc < cacheSpan)
            {
                return fresh;
            }

            using var context = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
            var charRows = await context.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, topCount, showBots).ConfigureAwait(false);
            var characters = charRows
                .Select(c => new CharacterEntry(c.Name, c.CharacterClassName, c.Level, c.MasterLevel, c.Resets))
                .ToList();

            var byClass = cfg.ShowClassRankings
                ? await LoadByClassRankingsAsync(gameContext, context, Math.Min(10, topCount), showBots).ConfigureAwait(false)
                : [];

            var statsStore = this.GetStatsStore(cfg);
            var (defeated, playTime) = cfg.ShowDefeatedRankings || cfg.ShowPlayTimeRankings
                ? await LoadTrackedStatsRankingsAsync(context, statsStore, cfg, topCount).ConfigureAwait(false)
                : ([], []);

            var guilds = cfg.ShowGuildRankings
                ? await LoadGuildRankingsAsync(gameContext, context, topCount).ConfigureAwait(false)
                : [];

            var events = cfg.ShowEventRankings
                ? await LoadEventRankingsAsync(gameContext, context, Math.Min(10, topCount)).ConfigureAwait(false)
                : [];

            var snapshot = new CachedSnapshot(
                DateTimeOffset.UtcNow,
                topCount,
                cfg.ShowClassRankings,
                cfg.ShowDefeatedRankings,
                cfg.ShowPlayTimeRankings,
                cfg.ShowGuildRankings,
                cfg.ShowEventRankings,
                showBots,
                characters,
                byClass,
                defeated,
                playTime,
                guilds,
                events);
            this._cached = snapshot;
            return snapshot;
        }
        finally
        {
            this._cacheLock.Release();
        }
    }

    private sealed record StoreBinding(string FileName, PlayerRankingStatsStore Store);

    private sealed record CachedSnapshot(
        DateTimeOffset UpdatedAtUtc,
        int TopCount,
        bool ShowByClass,
        bool ShowDefeated,
        bool ShowPlayTime,
        bool ShowGuilds,
        bool ShowEvents,
        bool ShowBots,
        IReadOnlyList<CharacterEntry> Characters,
        IReadOnlyList<ClassBoardEntry> ByClass,
        IReadOnlyList<DefeatedEntry> Defeated,
        IReadOnlyList<PlayTimeEntry> PlayTime,
        IReadOnlyList<GuildEntry> Guilds,
        IReadOnlyList<EventBoardEntry> Events);

    private sealed record CharacterEntry(string Name, string ClassName, int Level, int MasterLevel, int Resets);

    private sealed record ClassBoardEntry(string ClassName, IReadOnlyList<CharacterEntry> Entries);

    private sealed record DefeatedEntry(string Name, string ClassName, int Level, int MasterLevel, int Resets, int DefeatedPlayers);

    private sealed record PlayTimeEntry(string Name, string ClassName, int Level, int MasterLevel, int Resets, long PlayMinutes);

    private sealed class GuildEntry
    {
        [JsonPropertyName("rank")]
        public int Rank { get; init; }

        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;

        [JsonPropertyName("score")]
        public int Score { get; init; }

        [JsonPropertyName("memberCount")]
        public int MemberCount { get; init; }

        [JsonPropertyName("alliance")]
        public string Alliance { get; init; } = string.Empty;
    }

    private sealed class EventBoardEntry
    {
        [JsonPropertyName("eventType")]
        public string EventType { get; init; } = string.Empty;

        [JsonPropertyName("entries")]
        public IReadOnlyList<EventPlayerEntry> Entries { get; init; } = [];
    }

    private sealed class EventPlayerEntry
    {
        [JsonPropertyName("rank")]
        public int Rank { get; init; }

        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;

        [JsonPropertyName("className")]
        public string ClassName { get; init; } = string.Empty;

        [JsonPropertyName("totalScore")]
        public long TotalScore { get; init; }

        [JsonPropertyName("gameCount")]
        public int GameCount { get; init; }
    }
}
