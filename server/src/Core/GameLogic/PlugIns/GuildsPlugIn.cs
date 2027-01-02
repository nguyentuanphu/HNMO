// <copyright file="GuildsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Tracks guild experience, levels, passive member blessings, and ladder rankings.</summary>
[Guid("6b4e2d91-3a7c-4f18-9e05-c2d8b1a7f463")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildsPlugIn_Name), Description = nameof(PlugInResources.GuildsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GuildsPlugIn :
    IFeaturePlugIn,
    IPlayerStateChangedPlugIn,
    IAttackableGotKilledPlugIn,
    IMiniGameEndedPlugIn,
    ICastleSiegeStateChangedPlugIn,
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<GuildsConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "guilds";
    private readonly ConditionalWeakTable<Player, HnmoAttributeModifierHelper> _buffs = [];
    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextOnlineTick = [];
    private readonly ConditionalWeakTable<Player, StrongBox<int>> _onlineSeconds = [];

    /// <inheritdoc />
    public GuildsConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the persistent state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new GuildsConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld)
        {
            await this.RefreshPlayerBuffAsync(player).ConfigureAwait(false);
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
        else if (currentState == PlayerState.Disconnected || currentState == PlayerState.CharacterSelection)
        {
            if (this._buffs.TryGetValue(player, out var helper))
            {
                helper.Clear(player.Attributes);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        var settings = this.Configuration ??= new();
        if (killed is not Monster monster || killer is not Player killerPlayer)
        {
            return;
        }

        if (killerPlayer.GuildStatus is not { GuildId: > 0 and var guildId })
        {
            return;
        }

        var isBoss = killerPlayer.GameContext.BossRules.IsBoss(monster.Definition, monster);
        var source = isBoss ? settings.WorldBossKill : settings.MonsterKill;
        if (!source.Enabled || source.Xp <= 0)
        {
            return;
        }

        await this.AwardGuildXpAsync(killerPlayer, guildId, source.Xp, isBoss ? "worldBossKill" : "monsterKill").ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        var settings = this.Configuration ??= new();
        foreach (var player in finishers)
        {
            if (player.GuildStatus is not { GuildId: > 0 and var guildId })
            {
                continue;
            }

            var isWinner = winner == player;
            var source = isWinner ? settings.EventWin : settings.EventFinish;
            if (!source.Enabled || source.Xp <= 0)
            {
                continue;
            }

            await this.AwardGuildXpAsync(player, guildId, source.Xp, isWinner ? "eventWin" : "eventFinish").ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask CastleSiegeStateChangedAsync(IGameContext gameContext, CastleSiegeContext context, CastleSiegeState previousState)
    {
        var settings = this.Configuration ??= new();
        if (context.State != CastleSiegeState.End || !settings.CastleSiege.Enabled || context.OwnerGuildId is not { } ownerGuid)
        {
            return;
        }

        var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
        var checkedGuilds = new HashSet<uint>();
        foreach (var p in players)
        {
            if (p.GuildStatus is not { GuildId: > 0 and var guildId } || !checkedGuilds.Add(guildId) || p.SelectedCharacter is null)
            {
                continue;
            }

            if (await gameContext.GuildRules.OwnsCastleAsync(guildId).ConfigureAwait(false))
            {
                await this.AddGuildXpDirectAsync(
                    gameContext,
                    guildId,
                    settings.CastleSiege.Xp + settings.CastleSiegeLadderBonus,
                    guildName: null).ConfigureAwait(false);
                break;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new();
        if (!settings.OnlineTime.Enabled || settings.OnlineTime.Xp <= 0 || settings.OnlineMinutes <= 0)
        {
            return;
        }

        var now = gameContext.Clock.UtcNow;
        var next = this._nextOnlineTick.GetValue(gameContext, _ => new(now));
        if (now < next.Value)
        {
            return;
        }

        next.Value = now.AddMinutes(1);
        var requiredSeconds = settings.OnlineMinutes * 60;
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter is null
                || player.PlayerState.CurrentState != PlayerState.EnteredWorld
                || player is Offline.OfflinePlayer
                || player.GuildStatus is not { GuildId: > 0 and var guildId })
            {
                continue;
            }

            var acc = this._onlineSeconds.GetValue(player, _ => new(0));
            acc.Value += 60;
            if (acc.Value >= requiredSeconds)
            {
                acc.Value -= requiredSeconds;
                await this.AwardGuildXpAsync(player, guildId, settings.OnlineTime.Xp, "onlineTime").ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    /// <summary>Awards mission XP to the player's guild when configured.</summary>
    /// <param name="player">The player who completed or claimed a mission.</param>
    /// <returns>Awarded XP.</returns>
    public ValueTask<int> AwardMissionXpAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Mission.Enabled || settings.Mission.Xp <= 0 || player.GuildStatus is not { GuildId: > 0 and var guildId })
        {
            return new(0);
        }

        return this.AwardGuildXpAsync(player, guildId, settings.Mission.Xp, "mission");
    }

    /// <summary>Awards XP toward a guild, enforcing <see cref="GuildsConfiguration.DailyCapPerMember"/>.</summary>
    /// <param name="player">The contributing guild member.</param>
    /// <param name="guildId">The guild id.</param>
    /// <param name="rawXp">Requested XP amount.</param>
    /// <param name="source">Source label.</param>
    /// <returns>Actual XP credited.</returns>
    public async ValueTask<int> AwardGuildXpAsync(Player player, uint guildId, int rawXp, string source)
    {
        var settings = this.Configuration ??= new();
        if (guildId == 0 || rawXp <= 0 || player.SelectedCharacter is not { } character)
        {
            return 0;
        }

        var today = HnmoRewardHelper.GetLocalDate(player.GameContext.Clock.UtcNow, settings.TimeZone).ToString("yyyy-MM-dd");
        var granted = 0;
        var leveledUpTo = 0;

        this.StateStore.Update<GuildsState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var guildKey = guildId.ToString();
            if (!next.Guilds.TryGetValue(guildKey, out var guild))
            {
                guild = new GuildProgressEntry { GuildId = guildId, Level = 1 };
                next.Guilds[guildKey] = guild;
            }

            var contribKey = $"{today}:{guildId}:{character.Name}";
            next.DailyMemberContributions.TryGetValue(contribKey, out var usedToday);
            var cap = settings.DailyCapPerMember > 0 ? settings.DailyCapPerMember : int.MaxValue;
            var remaining = Math.Max(0, cap - usedToday);
            granted = Math.Min(rawXp, remaining);
            if (granted <= 0)
            {
                return next;
            }

            next.DailyMemberContributions[contribKey] = usedToday + granted;
            var oldLevel = guild.Level;
            guild.TotalXp += granted;
            guild.LadderXp += granted;
            guild.Level = this.ResolveGuildLevel(guild.TotalXp, settings);
            if (guild.Level > oldLevel)
            {
                leveledUpTo = guild.Level;
            }

            return next;
        });

        if (leveledUpTo > 0)
        {
            await this.OnGuildLeveledUpAsync(player.GameContext, guildId, leveledUpTo).ConfigureAwait(false);
        }

        return granted;
    }

    /// <summary>Refreshes active guild blessing attributes for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask RefreshPlayerBuffAsync(Player player)
    {
        var settings = this.Configuration ??= new();
        var helper = this._buffs.GetOrCreateValue(player);
        if (!settings.BuffsEnabled || player.GuildStatus is not { GuildId: > 0 and var guildId })
        {
            helper.Clear(player.Attributes);
            return default;
        }

        var levelConfig = this.GetGuildLevelConfig(guildId, settings);
        helper.ApplyBonuses(player.Attributes, levelConfig.ExperiencePercent, levelConfig.ZenPercent, levelConfig.Defense);
        return default;
    }

    /// <summary>Enqueues an owed guild reward for <paramref name="login"/> to be claimed in game.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="zen">Zen amount owed.</param>
    /// <param name="coins">Optional coin amount owed.</param>
    /// <param name="coinType">Coin currency type.</param>
    /// <param name="reason">Reason label.</param>
    public void EnqueueOwedReward(string login, long zen, int coins = 0, CashShopCoinType coinType = CashShopCoinType.GoblinPoints, string reason = "GuildLadder")
    {
        if (string.IsNullOrWhiteSpace(login) || (zen <= 0 && coins <= 0))
        {
            return;
        }

        var settings = this.Configuration ??= new();
        this.StateStore.Update<GuildsState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var key = login.Trim();
            if (!next.OwedByAccount.TryGetValue(key, out var list))
            {
                list = [];
                next.OwedByAccount[key] = list;
            }

            list.Add(new OwedGuildReward
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                Zen = Math.Max(0, zen),
                Coins = Math.Max(0, coins),
                CoinType = coinType,
                Reason = reason,
            });
            return next;
        });
    }

    /// <summary>Checks whether <paramref name="login"/> has any pending guild rewards to claim.</summary>
    /// <param name="login">The account login name.</param>
    /// <returns><c>true</c> if at least one owed reward exists.</returns>
    public bool HasOwedRewards(string login)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return false;
        }

        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<GuildsState>(settings.FileName, SectionKey);
        return state is not null && state.OwedByAccount.TryGetValue(login.Trim(), out var list) && list.Count > 0;
    }

    /// <summary>Claims any owed guild rewards for <paramref name="player"/> under the persistence lock.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Number of reward entries claimed.</returns>
    public async ValueTask<int> ClaimRewardsAsync(Player player)
    {
        if (player.Account is not { } account)
        {
            return 0;
        }

        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            var settings = this.Configuration ??= new();
            var pending = new List<OwedGuildReward>();
            this.StateStore.Update<GuildsState>(settings.FileName, SectionKey, current =>
            {
                var next = current ?? new();
                if (next.OwedByAccount.TryGetValue(account.LoginName, out var list) && list.Count > 0)
                {
                    pending.AddRange(list);
                }

                return next;
            });

            if (pending.Count == 0)
            {
                return 0;
            }

            var claimedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reward in pending)
            {
                var zenAmount = reward.Zen > 0 ? (int)Math.Min(int.MaxValue, reward.Zen) : 0;
                if (zenAmount > 0 && !player.TryAddMoney(zenAmount))
                {
                    continue;
                }

                var coinsOk = true;
                if (reward.Coins > 0)
                {
                    var outcome = await HnmoRewardHelper.TryGrantCoinsDetailedAsync(
                        player,
                        reward.CoinType,
                        reward.Coins,
                        $"guild:owed:{account.LoginName}:{reward.Id}",
                        reward.Reason).ConfigureAwait(false);
                    coinsOk = outcome is CoinGrantOutcome.Granted or CoinGrantOutcome.AlreadyGranted;
                    if (!coinsOk && zenAmount > 0 && !player.SavesDisabled)
                    {
                        player.TryRemoveMoney(zenAmount);
                    }
                }
                else if (zenAmount > 0)
                {
                    var saved = await HNMO.GameLogic.CashShop.CashShopReceipts.LeaveIfUnknownAsync(player, await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
                    if (saved is not true)
                    {
                        if (saved is false)
                        {
                            player.TryRemoveMoney(zenAmount);
                        }

                        coinsOk = false;
                        break;
                    }
                }

                if (coinsOk)
                {
                    claimedIds.Add(reward.Id);
                }
            }

            if (claimedIds.Count > 0)
            {
                this.StateStore.Update<GuildsState>(settings.FileName, SectionKey, current =>
                {
                    var next = current ?? new();
                    if (next.OwedByAccount.TryGetValue(account.LoginName, out var list))
                    {
                        list.RemoveAll(r => claimedIds.Contains(r.Id));
                    }

                    return next;
                });
            }

            return claimedIds.Count;
        }).ConfigureAwait(false);
    }

    /// <summary>Gets current ladder entries ordered by <c>LadderXp</c> descending.</summary>
    /// <returns>Sorted guild ladder entries.</returns>
    public IReadOnlyList<GuildLadderSnapshot> GetLadder()
    {
        var settings = this.Configuration ??= new();
        if (!settings.LadderEnabled)
        {
            return [];
        }

        var state = this.StateStore.Read<GuildsState>(settings.FileName, SectionKey) ?? new();
        return
        [
            .. state.Guilds.Values
                .Where(g => g.LadderXp >= settings.LadderMinimumXp)
                .OrderByDescending(g => g.LadderXp)
                .ThenByDescending(g => g.TotalXp)
                .ThenBy(g => g.GuildId)
                .Select((g, i) => new GuildLadderSnapshot(i + 1, g.GuildId, g.GuildName, g.Level, g.TotalXp, g.LadderXp)),
        ];
    }

    /// <summary>Sends guild progression, blessings, and ladder JSON to <see cref="IHnmoGuildsViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <returns>The task.</returns>
    public ValueTask SendStateAsync(Player player, bool requested = true)
    {
        var settings = this.Configuration ??= new();
        var state = this.StateStore.Read<GuildsState>(settings.FileName, SectionKey) ?? new();
        var guildId = player.GuildStatus?.GuildId ?? 0;
        GuildProgressEntry? myGuild = null;
        if (guildId > 0)
        {
            state.Guilds.TryGetValue(guildId.ToString(), out myGuild);
        }

        var levelCfg = this.ResolveLevelConfig(myGuild?.Level ?? 1, settings);
        var maxLevel = settings.Levels.Count > 0 ? settings.Levels.Max(l => l.Level) : 10;
        var nextCfg = settings.Levels.OrderBy(l => l.Level).FirstOrDefault(l => l.Level > levelCfg.Level);
        var ladder = this.GetLadder();
        var myLadderRank = guildId > 0 ? (ladder.FirstOrDefault(x => x.GuildId == guildId)?.Rank ?? 0) : 0;
        var today = HnmoRewardHelper.GetLocalDate(player.GameContext.Clock.UtcNow, settings.TimeZone).ToString("yyyy-MM-dd");
        var myToday = 0;
        if (guildId > 0 && player.SelectedCharacter is { Name: { } cname })
        {
            state.DailyMemberContributions.TryGetValue($"{today}:{guildId}:{cname}", out myToday);
        }

        var nowMs = new DateTimeOffset(DateTime.SpecifyKind(player.GameContext.Clock.UtcNow, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        var json = JsonSerializer.Serialize(new
        {
            v = 1,
            now = nowMs,
            inGuild = guildId > 0,
            guildName = myGuild?.GuildName ?? string.Empty,
            level = levelCfg.Level,
            maxLevel,
            xp = myGuild?.TotalXp ?? 0,
            levelXp = levelCfg.Xp,
            nextXp = nextCfg?.Xp,
            weekXp = myGuild?.LadderXp ?? 0,
            rank = myLadderRank,
            myWeekXp = myToday,
            today = myToday,
            dailyCap = settings.DailyCapPerMember,
            weekEnds = nowMs,
            buffNameEn = settings.BuffNameEn,
            buffNameVi = settings.BuffNameVi,
            buff = settings.BuffsEnabled ? new { expPercent = levelCfg.ExperiencePercent, zenPercent = levelCfg.ZenPercent, defense = levelCfg.Defense } : null,
            nextBuff = nextCfg is null ? null : new { expPercent = nextCfg.ExperiencePercent, zenPercent = nextCfg.ZenPercent, defense = nextCfg.Defense },
            ladderOn = settings.LadderEnabled,
            ladder = ladder.Select(x => new
            {
                rank = x.Rank,
                name = !string.IsNullOrEmpty(x.GuildName) ? x.GuildName : $"Guild #{x.GuildId}",
                xp = x.LadderXp,
                level = x.Level,
            }),
            rewards = settings.LadderRewards.Select(r => new
            {
                rankFrom = r.RankFrom,
                rankTo = r.RankTo,
                coinsPerMember = r.CoinsPerMember,
                masterBonusCoins = r.MasterBonusCoins,
                coinType = HnmoRewardHelper.ToCoinTypeName(r.CoinType),
                zenPerMember = r.ZenPerMember,
            }),
            owed = player.Account is { } acc && state.OwedByAccount.TryGetValue(acc.LoginName, out var owedList)
                ? owedList.Select(o => new
                {
                    id = o.Id,
                    zen = o.Zen,
                    coins = o.Coins,
                    coinType = HnmoRewardHelper.ToCoinTypeName(o.CoinType),
                    reason = o.Reason,
                }).ToArray<object>()
                : Array.Empty<object>(),
        });

        return player.InvokeViewPlugInAsync<IHnmoGuildsViewPlugIn>(x => x.ShowGuildsAsync(json, requested));
    }

    internal static GuildsPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<GuildsPlugIn>();

    private async ValueTask AddGuildXpDirectAsync(IGameContext gameContext, uint guildId, int xp, string? guildName)
    {
        if (guildId == 0 || xp <= 0)
        {
            return;
        }

        var settings = this.Configuration ??= new();
        var leveledUpTo = 0;
        this.StateStore.Update<GuildsState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var key = guildId.ToString();
            if (!next.Guilds.TryGetValue(key, out var guild))
            {
                guild = new GuildProgressEntry { GuildId = guildId, Level = 1 };
                next.Guilds[key] = guild;
            }

            if (!string.IsNullOrEmpty(guildName))
            {
                guild.GuildName = guildName;
            }

            var oldLevel = guild.Level;
            guild.TotalXp += xp;
            guild.LadderXp += xp;
            guild.Level = this.ResolveGuildLevel(guild.TotalXp, settings);
            if (guild.Level > oldLevel)
            {
                leveledUpTo = guild.Level;
            }

            return next;
        });

        if (leveledUpTo > 0)
        {
            await this.OnGuildLeveledUpAsync(gameContext, guildId, leveledUpTo).ConfigureAwait(false);
        }
    }

    private async ValueTask OnGuildLeveledUpAsync(IGameContext gameContext, uint guildId, int newLevel)
    {
        var settings = this.Configuration ??= new();
        foreach (var member in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (member.GuildStatus?.GuildId == guildId)
            {
                await this.RefreshPlayerBuffAsync(member).ConfigureAwait(false);
                if (settings.AnnounceInGame)
                {
                    member.ShowMessage(() => member.GetText(
                        $"Your guild reached Level {newLevel}!",
                        $"Bang hội của bạn đã đạt Cấp {newLevel}!"));
                }
            }
        }
    }

    private GuildLevelConfig GetGuildLevelConfig(uint guildId, GuildsConfiguration settings)
    {
        var state = this.StateStore.Read<GuildsState>(settings.FileName, SectionKey);
        var level = state is not null && state.Guilds.TryGetValue(guildId.ToString(), out var entry) ? entry.Level : 1;
        return this.ResolveLevelConfig(level, settings);
    }

    private int ResolveGuildLevel(int totalXp, GuildsConfiguration settings)
        => settings.Levels
            .Where(l => totalXp >= l.Xp)
            .OrderByDescending(l => l.Level)
            .Select(l => l.Level)
            .FirstOrDefault(1);

    private GuildLevelConfig ResolveLevelConfig(int level, GuildsConfiguration settings)
        => settings.Levels
            .Where(l => l.Level <= level)
            .OrderByDescending(l => l.Level)
            .FirstOrDefault() ?? new GuildLevelConfig();

    /// <summary>Snapshot entry for the guild ladder.</summary>
    /// <param name="Rank">1-based rank.</param>
    /// <param name="GuildId">Runtime guild id.</param>
    /// <param name="GuildName">Optional guild name.</param>
    /// <param name="Level">Current guild level.</param>
    /// <param name="TotalXp">Lifetime guild XP.</param>
    /// <param name="LadderXp">Seasonal ladder XP.</param>
    public sealed record GuildLadderSnapshot(int Rank, uint GuildId, string GuildName, int Level, int TotalXp, int LadderXp);

    private sealed class GuildsState
    {
        public Dictionary<string, GuildProgressEntry> Guilds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> DailyMemberContributions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, List<OwedGuildReward>> OwedByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class OwedGuildReward
    {
        public string Id { get; set; } = string.Empty;

        public long Zen { get; set; }

        public int Coins { get; set; }

        public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

        public string Reason { get; set; } = string.Empty;
    }

    private sealed class GuildProgressEntry
    {
        public uint GuildId { get; set; }

        public string GuildName { get; set; } = string.Empty;

        public int TotalXp { get; set; }

        public int LadderXp { get; set; }

        public int Level { get; set; } = 1;
    }
}
