// <copyright file="WorldBossesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Pathfinding;

/// <summary>Spawns scheduled world bosses, ranks damage, awards tiered prizes, and tracks weekly rankings.</summary>
[Guid("D2C7A915-48E3-4B6F-9A1D-7E0B5C3F8A64")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WorldBossesPlugIn_Name), Description = nameof(PlugInResources.WorldBossesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class WorldBossesPlugIn :
    IPeriodicTaskPlugIn,
    IAttackableGotHitPlugIn,
    IAttackableGotKilledPlugIn,
    IMiniGameEndedPlugIn,
    ICastleSiegeStateChangedPlugIn,
    IPlayerStateChangedPlugIn,
    ISupportCustomConfiguration<WorldBossesConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "worldBosses";
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OwedDeliveryInterval = TimeSpan.FromMinutes(1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ConditionalWeakTable<IGameContext, ContextRuntime> _runtimes = [];
    private int _forced;

    /// <inheritdoc />
    public WorldBossesConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new WorldBossesConfiguration();

    /// <inheritdoc />
    public void ForceStart() => System.Threading.Interlocked.Increment(ref this._forced);

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var rt = this._runtimes.GetValue(gameContext, _ => new());
        var now = gameContext.Clock.UtcNow;
        if (System.Threading.Interlocked.Exchange(ref this._forced, 0) == 0
            && rt.LastTickUtc != DateTime.MinValue
            && now - rt.LastTickUtc < TickInterval)
        {
            return;
        }

        rt.LastTickUtc = now;
        var cfg = this.Configuration ??= new WorldBossesConfiguration();
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone);
        var weekKey = GetMondayWeekKey(now, tz);
        await this.CheckWeekRolloverAsync(gameContext, cfg, weekKey).ConfigureAwait(false);

        foreach (var boss in cfg.Bosses.Where(b => b.Enabled))
        {
            var serverId = (gameContext as IGameServerContext)?.Id ?? 0;
            if (boss.GameServerId >= 0 && boss.GameServerId != serverId)
            {
                continue;
            }

            if (rt.ActiveBosses.TryGetValue(boss.Id, out var active))
            {
                if (now >= active.DespawnAtUtc)
                {
                    await active.Monster.CurrentMap.RemoveAsync(active.Monster).ConfigureAwait(false);
                    rt.ActiveBosses.Remove(boss.Id);
                    await this.AnnounceAsync(
                        gameContext,
                        cfg,
                        "escape",
                        boss.Id,
                        $"[World Boss] {boss.NameEn} has escaped!",
                        $"[Boss Thế Giới] {boss.NameVi} đã biến mất!").ConfigureAwait(false);
                }

                continue;
            }

            var (nextSpawnUtc, occurrenceKey) = GetNextSpawn(boss, now, tz);
            if (nextSpawnUtc is null)
            {
                continue;
            }

            var untilSpawn = nextSpawnUtc.Value - now;
            if (boss.AnnounceMinutesBefore > 0
                && untilSpawn > TimeSpan.Zero
                && untilSpawn <= TimeSpan.FromMinutes(boss.AnnounceMinutesBefore)
                && rt.SoonAnnounced.Add((boss.Id, occurrenceKey)))
            {
                var mins = Math.Max(1, (int)Math.Ceiling(untilSpawn.TotalMinutes));
                await this.AnnounceAsync(
                    gameContext,
                    cfg,
                    "soon",
                    boss.Id,
                    $"[World Boss] {boss.NameEn} appears in {mins} minute(s)!",
                    $"[Boss Thế Giới] {boss.NameVi} sẽ xuất hiện sau {mins} phút!").ConfigureAwait(false);
            }

            if (now >= nextSpawnUtc.Value && rt.SpawnedOccurrences.Add((boss.Id, occurrenceKey)))
            {
                await this.SpawnBossAsync(gameContext, cfg, rt, boss, now).ConfigureAwait(false);
            }
        }

        if (rt.LastOwedDeliveryUtc == DateTime.MinValue || now - rt.LastOwedDeliveryUtc >= OwedDeliveryInterval)
        {
            rt.LastOwedDeliveryUtc = now;
            foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
            {
                if (player.SelectedCharacter is not null)
                {
                    await this.DeliverOwedAsync(player).ConfigureAwait(false);
                }
            }
        }
    }

    /// <inheritdoc />
    public ValueTask AttackableGotHitAsync(IAttackable attackable, ICombatant attacker, HitInfo hitInfo)
    {
        if (attackable is not Monster monster || hitInfo.HealthDamage <= 0)
        {
            return default;
        }

        var player = (attacker as IPlayerSurrogate)?.Owner ?? attacker as Player;
        if (player?.SelectedCharacter is null || player.Account is null || monster.CurrentMap is not { GameContext: { } ctx })
        {
            return default;
        }

        var rt = this._runtimes.GetValue(ctx, _ => new());
        var active = rt.ActiveBosses.Values.FirstOrDefault(a => ReferenceEquals(a.Monster, monster));
        if (active is null)
        {
            return default;
        }

        var dmg = hitInfo.HealthDamage;
        active.TotalDamage += dmg;
        if (!active.DamageByPlayer.TryGetValue(player, out var entry))
        {
            entry = new DamageRecord(player, player.Account.LoginName, player.SelectedCharacter.Name);
            active.DamageByPlayer[player] = entry;
        }

        entry.Damage += dmg;
        return default;
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is not Monster monster || monster.CurrentMap is not { GameContext: { } ctx })
        {
            return;
        }

        var rt = this._runtimes.GetValue(ctx, _ => new());
        var active = rt.ActiveBosses.Values.FirstOrDefault(a => ReferenceEquals(a.Monster, monster));
        if (active is null)
        {
            return;
        }

        rt.ActiveBosses.Remove(active.Definition.Id);
        var cfg = this.Configuration ?? new WorldBossesConfiguration();
        var killerPlayer = (killer as IPlayerSurrogate)?.Owner ?? killer as Player;
        var ranked = BuildRanking(active);

        for (var i = 0; i < ranked.Count; i++)
        {
            var rec = ranked[i];
            var tierName = i switch
            {
                0 => "Top1",
                1 => "Top2",
                2 => "Top3",
                <= 9 => "Top10",
                _ => "Participation",
            };

            var tier = i switch
            {
                0 => active.Definition.Top1,
                1 => active.Definition.Top2,
                2 => active.Definition.Top3,
                <= 9 => active.Definition.Top10,
                _ => active.Definition.Participation,
            };

            var qualifiesParticipation = i < 10
                || rec.Damage >= active.Definition.ParticipationMinimumDamage
                || (active.TotalDamage > 0 && (rec.Damage * 100.0 / active.TotalDamage) >= active.Definition.ParticipationMinimumPercent);
            if (!qualifiesParticipation)
            {
                continue;
            }

            await this.AwardTierAsync(active.Definition, rec.Player, tierName, tier, $"{active.InstanceId}:{tierName}:{rec.Login}").ConfigureAwait(false);
            if (active.Definition.HuntPoints > 0)
            {
                this.AddWeeklyPoints(cfg, WeeklyCategory.BossHunt, rec.CharacterName, active.Definition.HuntPoints);
            }
        }

        if (killerPlayer is not null && active.DamageByPlayer.ContainsKey(killerPlayer))
        {
            await this.AwardTierAsync(active.Definition, killerPlayer, "LastHit", active.Definition.LastHit, $"{active.InstanceId}:LastHit").ConfigureAwait(false);
        }

        await this.AnnounceAsync(
            ctx,
            cfg,
            "kill",
            active.Definition.Id,
            $"[World Boss] {active.Definition.NameEn} was defeated by {killerPlayer?.SelectedCharacter?.Name ?? "heroes"}!",
            $"[Boss Thế Giới] {active.Definition.NameVi} đã bị tiêu diệt bởi {killerPlayer?.SelectedCharacter?.Name ?? "anh hùng"}!").ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        var cfg = this.Configuration ?? new WorldBossesConfiguration();
        (WeeklyCategory? category, WeeklyRankingConfiguration? ranking) = miniGame.Definition.Type switch
        {
            MiniGameType.BloodCastle => ((WeeklyCategory?)WeeklyCategory.BloodCastle, (WeeklyRankingConfiguration?)cfg.BloodCastle),
            MiniGameType.DevilSquare => ((WeeklyCategory?)WeeklyCategory.DevilSquare, (WeeklyRankingConfiguration?)cfg.DevilSquare),
            MiniGameType.ChaosCastle => ((WeeklyCategory?)WeeklyCategory.ChaosCastle, (WeeklyRankingConfiguration?)cfg.ChaosCastle),
            _ => (null, null),
        };

        if (category is null || ranking is not { Enabled: true })
        {
            return default;
        }

        foreach (var finisher in finishers)
        {
            if (finisher.SelectedCharacter is not { } ch)
            {
                continue;
            }

            var pts = ReferenceEquals(finisher, winner) ? ranking.PointsWin : ranking.PointsFinish;
            if (pts > 0)
            {
                this.AddWeeklyPoints(cfg, category.Value, ch.Name, pts);
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask CastleSiegeStateChangedAsync(IGameContext gameContext, CastleSiegeContext context, CastleSiegeState previousState)
    {
        if (previousState == CastleSiegeState.Start
            && context.State != CastleSiegeState.Start
            && context.OwnerGuildId is { } ownerId
            && context.Guilds.FirstOrDefault(g => g.GuildId == ownerId)?.GuildName is { Length: > 0 } ownerName)
        {
            var cfg = this.Configuration ?? new WorldBossesConfiguration();
            this.UpdateState(cfg, state => state.CastleSiegeGuildName = ownerName);
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState != PlayerState.EnteredWorld || player.SelectedCharacter is null)
        {
            return;
        }

        await this.DeliverOwedAsync(player).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: false, eventNotice: null).ConfigureAwait(false);
    }

    /// <summary>Sends the <c>HnmoWorldBossesState</c> camelCase JSON snapshot to <paramref name="player"/>.</summary>
    public async ValueTask SendStateAsync(Player player, bool requested, object? eventNotice = null)
    {
        var cfg = this.Configuration ?? new WorldBossesConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone);
        var state = this.ReadState(cfg);
        var rt = this._runtimes.GetValue(player.GameContext, _ => new());
        var charName = player.SelectedCharacter?.Name ?? string.Empty;
        var login = player.Account?.LoginName ?? string.Empty;

        var huntScores = state.WeeklyScores.TryGetValue(WeeklyCategory.BossHunt, out var bh)
            ? bh.OrderByDescending(k => k.Value).ToList()
            : [];
        var huntPoints = bh is not null && bh.TryGetValue(charName, out var pts) ? pts : 0;
        var huntRankIdx = huntScores.FindIndex(k => string.Equals(k.Key, charName, StringComparison.OrdinalIgnoreCase));
        var huntRank = huntRankIdx >= 0 ? huntRankIdx + 1 : 0;

        var bossesDto = cfg.Bosses.Where(b => b.Enabled).Select(b =>
        {
            var (nextSpawnUtc, _) = GetNextSpawn(b, now, tz);
            object? aliveDto = null;
            if (rt.ActiveBosses.TryGetValue(b.Id, out var active))
            {
                var ranked = BuildRanking(active);
                var myIdx = ranked.FindIndex(r => ReferenceEquals(r.Player, player));
                var myDmg = myIdx >= 0 ? ranked[myIdx].Damage : 0L;
                aliveDto = new
                {
                    x = active.Monster.Position.X,
                    y = active.Monster.Position.Y,
                    spawnedAt = new DateTimeOffset(active.SpawnedAtUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                    despawnAt = new DateTimeOffset(active.DespawnAtUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                    maximumHealth = active.MaximumHealth,
                    totalDamage = active.TotalDamage,
                    fighters = active.DamageByPlayer.Count,
                    myDamage = myDmg,
                    myRank = myIdx >= 0 ? myIdx + 1 : 0,
                    top = ranked.Take(5).Select((r, idx) => new
                    {
                        rank = idx + 1,
                        name = r.CharacterName,
                        damage = r.Damage,
                        share = active.TotalDamage > 0 ? Math.Round(r.Damage * 100.0 / active.TotalDamage, 1) : 0.0,
                    }),
                };
            }

            return new
            {
                id = b.Id,
                nameEn = b.NameEn,
                nameVi = b.NameVi,
                map = b.MapNumber,
                mapName = player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == b.MapNumber)?.Name ?? $"Map {b.MapNumber}",
                nextSpawn = nextSpawnUtc.HasValue ? new DateTimeOffset(nextSpawnUtc.Value, TimeSpan.Zero).ToUnixTimeMilliseconds() : (long?)null,
                alive = aliveDto,
            };
        });

        var owed = state.OwedByAccount.TryGetValue(login, out var o) ? o : [];
        var payload = new
        {
            v = 1,
            now = new DateTimeOffset(DateTime.SpecifyKind(now.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            huntPoints,
            huntRank,
            weekEnds = new DateTimeOffset(GetNextMondayUtc(now, tz), TimeSpan.Zero).ToUnixTimeMilliseconds(),
            bosses = bossesDto,
            owed = owed.Select(x => new
            {
                bossEn = x.BossEn,
                bossVi = x.BossVi,
                tier = x.Tier,
                reward = new { zen = x.Zen, item = x.ItemSpec },
            }),
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoWorldBossesViewPlugIn>(v => v.ShowWorldBossesAsync(json, requested)).ConfigureAwait(false);
    }

    /// <summary>Claims any owed Zen world-boss rewards for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Number of owed rewards claimed.</returns>
    public async ValueTask<int> ClaimOwedAsync(Player player)
    {
        if (player.Account is not { } account)
        {
            return 0;
        }

        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            var cfg = this.Configuration ?? new WorldBossesConfiguration();
            var snapshot = this.ReadState(cfg);
            if (!snapshot.OwedByAccount.TryGetValue(account.LoginName, out var list) || list.Count == 0)
            {
                return 0;
            }

            var claimedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var owed in list.ToList())
            {
                if (owed.Zen <= 0 || !string.IsNullOrEmpty(owed.ItemSpec))
                {
                    continue;
                }

                var amount = (int)Math.Min(int.MaxValue, owed.Zen);
                if (!player.TryAddMoney(amount))
                {
                    continue;
                }

                var saved = await HNMO.GameLogic.CashShop.CashShopReceipts.LeaveIfUnknownAsync(player, await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
                if (saved is true)
                {
                    claimedIds.Add(owed.Id);
                }
                else
                {
                    if (saved is false)
                    {
                        player.TryRemoveMoney(amount);
                    }

                    break;
                }
            }

            if (claimedIds.Count > 0)
            {
                this.UpdateState(cfg, state =>
                {
                    if (state.OwedByAccount.TryGetValue(account.LoginName, out var owedList))
                    {
                        owedList.RemoveAll(o => claimedIds.Contains(o.Id));
                    }
                });
            }

            return claimedIds.Count;
        }).ConfigureAwait(false);
    }

    private static List<(Player Player, string Login, string CharacterName, long Damage)> BuildRanking(ActiveBoss active)
    {
        if (active.Definition.RankBy == WorldBossRankBy.Party)
        {
            var partyTotals = new Dictionary<object, long>();
            foreach (var rec in active.DamageByPlayer.Values)
            {
                var key = (object?)rec.Player.Party ?? rec.Player;
                partyTotals[key] = partyTotals.GetValueOrDefault(key) + rec.Damage;
            }

            return active.DamageByPlayer.Values
                .OrderByDescending(r => partyTotals[(object?)r.Player.Party ?? r.Player])
                .ThenByDescending(r => r.Damage)
                .Select(r => (r.Player, r.Login, r.CharacterName, partyTotals[(object?)r.Player.Party ?? r.Player]))
                .ToList();
        }

        return active.DamageByPlayer.Values
            .OrderByDescending(r => r.Damage)
            .Select(r => (r.Player, r.Login, r.CharacterName, r.Damage))
            .ToList();
    }

    private static (DateTime? NextUtc, string OccurrenceKey) GetNextSpawn(WorldBossDefinition boss, DateTime utcNow, TimeZoneInfo tz)
    {
        var utc = DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        var candidates = new List<DateTime>();

        if (boss.EveryHours > 0)
        {
            var anchor = ParseTod(boss.FromTime) ?? TimeSpan.Zero;
            for (var d = -1; d <= 1; d++)
            {
                var day = localNow.Date.AddDays(d);
                if (boss.DaysOfWeek.Count > 0 && !boss.DaysOfWeek.Contains(day.DayOfWeek))
                {
                    continue;
                }

                for (var t = anchor; t < TimeSpan.FromDays(1); t += TimeSpan.FromHours(Math.Clamp(boss.EveryHours, 1, 24)))
                {
                    candidates.Add(day + t);
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(boss.FixedTimes))
        {
            var times = boss.FixedTimes.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(ParseTod)
                .Where(t => t.HasValue)
                .Select(t => t!.Value)
                .ToList();

            for (var d = 0; d <= 7; d++)
            {
                var day = localNow.Date.AddDays(d);
                if (boss.DaysOfWeek.Count > 0 && !boss.DaysOfWeek.Contains(day.DayOfWeek))
                {
                    continue;
                }

                foreach (var t in times)
                {
                    candidates.Add(day + t);
                }
            }
        }

        var despawn = TimeSpan.FromMinutes(Math.Clamp(boss.DespawnMinutes, 1, 1440));
        var chosenLocal = candidates
            .OrderBy(c => c)
            .FirstOrDefault(c => c + despawn > localNow);
        if (chosenLocal == default)
        {
            return (null, string.Empty);
        }

        var chosenUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(chosenLocal, DateTimeKind.Unspecified), tz);
        return (chosenUtc, chosenLocal.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
    }

    private static TimeSpan? ParseTod(string? raw)
        => !string.IsNullOrWhiteSpace(raw)
           && TimeSpan.TryParseExact(raw.Trim(), ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var tod)
           && tod >= TimeSpan.Zero
           && tod < TimeSpan.FromDays(1)
            ? tod
            : null;

    private static string GetMondayWeekKey(DateTime utcNow, TimeZoneInfo tz)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc), tz);
        var diff = ((int)local.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        return local.Date.AddDays(-diff).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static DateTime GetNextMondayUtc(DateTime utcNow, TimeZoneInfo tz)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc), tz);
        var diff = ((int)DayOfWeek.Monday - (int)local.DayOfWeek + 7) % 7;
        if (diff == 0)
        {
            diff = 7;
        }

        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local.Date.AddDays(diff), DateTimeKind.Unspecified), tz);
    }

    private static Point PickSpawnPoint(GameContext gameContext, GameMap map, WorldBossDefinition boss)
    {
        var spots = new List<Point>();
        if (!string.IsNullOrWhiteSpace(boss.SpawnSpots))
        {
            foreach (var part in boss.SpawnSpots.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var xy = part.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (xy.Length == 2
                    && byte.TryParse(xy[0], CultureInfo.InvariantCulture, out var x)
                    && byte.TryParse(xy[1], CultureInfo.InvariantCulture, out var y))
                {
                    spots.Add(new Point(x, y));
                }
            }
        }

        if (spots.Count > 0)
        {
            return spots[Rand.GetRandomizer().NextInt(0, spots.Count)];
        }

        var x1 = Math.Min(boss.AreaX1, boss.AreaX2);
        var x2 = Math.Max(boss.AreaX1, boss.AreaX2);
        var y1 = Math.Min(boss.AreaY1, boss.AreaY2);
        var y2 = Math.Max(boss.AreaY1, boss.AreaY2);
        for (var i = 0; i < 16; i++)
        {
            var x = (byte)Rand.GetRandomizer().NextInt(x1, x2 + 1);
            var y = (byte)Rand.GetRandomizer().NextInt(y1, y2 + 1);
            if (map.Terrain.WalkMap[x, y])
            {
                return new Point(x, y);
            }
        }

        return new Point(x1, y1);
    }

    private async ValueTask SpawnBossAsync(GameContext gameContext, WorldBossesConfiguration cfg, ContextRuntime rt, WorldBossDefinition boss, DateTime now)
    {
        var mapDef = gameContext.Configuration.Maps.FirstOrDefault(m => m.Number == boss.MapNumber);
        var monsterDef = gameContext.Configuration.Monsters.FirstOrDefault(m => m.Number == boss.MonsterNumber);
        if (mapDef is null || monsterDef is null || await gameContext.GetMapAsync(mapDef).ConfigureAwait(false) is not { } map)
        {
            return;
        }

        var point = PickSpawnPoint(gameContext, map, boss);
        var spawnArea = new MonsterSpawnArea
        {
            GameMap = mapDef,
            MonsterDefinition = monsterDef,
            Quantity = 1,
            SpawnTrigger = SpawnTrigger.ManuallyForEvent,
            X1 = point.X,
            X2 = point.X,
            Y1 = point.Y,
            Y2 = point.Y,
        };

        Monster? monster = null;
        await gameContext.MapInitializer.InitializeSpawnAsync(map, spawnArea, null, m => monster = m as Monster).ConfigureAwait(false);
        if (monster is null)
        {
            return;
        }

        var factor = Math.Clamp(boss.LifeFactor, 0.1, 1000.0);
        if (Math.Abs(factor - 1.0) > 0.001)
        {
            var baseHp = monster.Attributes[Stats.MaximumHealth];
            monster.Attributes[Stats.MaximumHealth] = Math.Max(1f, (float)(baseHp * factor));
            monster.Attributes[Stats.CurrentHealth] = monster.Attributes[Stats.MaximumHealth];
        }

        var despawnAt = now + TimeSpan.FromMinutes(Math.Clamp(boss.DespawnMinutes, 1, 1440));
        rt.ActiveBosses[boss.Id] = new ActiveBoss(boss, monster, now, despawnAt, (long)monster.Attributes[Stats.MaximumHealth]);

        await this.AnnounceAsync(
            gameContext,
            cfg,
            "spawn",
            boss.Id,
            $"[World Boss] {boss.NameEn} has appeared in {mapDef.Name} ({point.X}, {point.Y})!",
            $"[Boss Thế Giới] {boss.NameVi} đã xuất hiện tại {mapDef.Name} ({point.X}, {point.Y})!").ConfigureAwait(false);
    }

    private async ValueTask AwardTierAsync(WorldBossDefinition boss, Player player, string tierName, WorldBossRewardTier tier, string reference)
    {
        if (tier.Coins > 0)
        {
            await HnmoRewardHelper.TryGrantCoinsDetailedAsync(player, tier.CoinType, tier.Coins, reference, $"WorldBoss:{boss.Id}:{tierName}").ConfigureAwait(false);
        }

        var zenOwed = 0L;
        if (tier.Zen > 0 && !player.TryAddMoney((int)Math.Min(int.MaxValue, tier.Zen)))
        {
            zenOwed = tier.Zen;
        }

        if (zenOwed > 0 && player.Account is { } account)
        {
            var cfg = this.Configuration ?? new WorldBossesConfiguration();
            this.UpdateState(cfg, state =>
            {
                if (!state.OwedByAccount.TryGetValue(account.LoginName, out var list))
                {
                    list = [];
                    state.OwedByAccount[account.LoginName] = list;
                }

                list.Add(new WorldBossesState.OwedBossReward
                {
                    BossEn = boss.NameEn,
                    BossVi = boss.NameVi,
                    Tier = tierName,
                    Zen = zenOwed,
                    ItemSpec = tier.ItemSpec,
                });
            });
        }
    }

    private async ValueTask DeliverOwedAsync(Player player)
        => _ = await this.ClaimOwedAsync(player).ConfigureAwait(false);

    private ValueTask CheckWeekRolloverAsync(GameContext gameContext, WorldBossesConfiguration cfg, string currentWeekKey)
    {
        this.UpdateState(cfg, state =>
        {
            if (string.IsNullOrEmpty(state.WeekKey))
            {
                state.WeekKey = currentWeekKey;
                return;
            }

            if (string.Equals(state.WeekKey, currentWeekKey, StringComparison.Ordinal))
            {
                return;
            }

            state.LastWeek.Clear();
            foreach (var (cat, scores) in state.WeeklyScores)
            {
                state.LastWeek[cat] = scores.OrderByDescending(k => k.Value).Take(10).ToList();
            }

            state.LastPaidWeekKey = state.WeekKey;
            state.WeeklyScores.Clear();
            state.CastleSiegeGuildName = string.Empty;
            state.WeekKey = currentWeekKey;
        });

        return default;
    }

    private void AddWeeklyPoints(WorldBossesConfiguration cfg, WeeklyCategory category, string name, int points)
    {
        this.UpdateState(cfg, state =>
        {
            if (!state.WeeklyScores.TryGetValue(category, out var dict))
            {
                dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                state.WeeklyScores[category] = dict;
            }

            dict[name] = dict.GetValueOrDefault(name) + points;
        });
    }

    private async ValueTask AnnounceAsync(IGameContext gameContext, WorldBossesConfiguration cfg, string type, string bossId, string en, string vi)
    {
        this.UpdateState(cfg, state =>
        {
            state.Announcements.Insert(0, new WorldBossesState.BossAnnouncement
            {
                Type = type,
                BossId = bossId,
                TextEn = en,
                TextVi = vi,
                AtUtc = gameContext.Clock.UtcNow,
            });
            if (state.Announcements.Count > 8)
            {
                state.Announcements.RemoveRange(8, state.Announcements.Count - 8);
            }
        });

        if (cfg.AnnounceInGame)
        {
            var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
            foreach (var p in players)
            {
                p.ShowMessage(() => p.GetText(en, vi), MessageType.GoldenCenter);
            }
        }
    }

    private WorldBossesState ReadState(WorldBossesConfiguration cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.FileName))
        {
            return new WorldBossesState();
        }

        return this.StateStore.Read<WorldBossesState>(cfg.FileName, SectionKey) ?? new WorldBossesState();
    }

    private void UpdateState(WorldBossesConfiguration cfg, Action<WorldBossesState> mutate)
    {
        var key = string.IsNullOrWhiteSpace(cfg.FileName) ? "mem-world-bosses" : cfg.FileName;
        this.StateStore.Update<WorldBossesState>(
            key,
            SectionKey,
            existing =>
            {
                var state = existing ?? new WorldBossesState();
                mutate(state);
                return state;
            });
    }

    private sealed class ContextRuntime
    {
        public DateTime LastTickUtc { get; set; } = DateTime.MinValue;

        public DateTime LastOwedDeliveryUtc { get; set; } = DateTime.MinValue;

        public Dictionary<string, ActiveBoss> ActiveBosses { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<(string BossId, string OccurrenceKey)> SoonAnnounced { get; } = [];

        public HashSet<(string BossId, string OccurrenceKey)> SpawnedOccurrences { get; } = [];
    }

    private sealed class ActiveBoss(WorldBossDefinition definition, Monster monster, DateTime spawnedAtUtc, DateTime despawnAtUtc, long maximumHealth)
    {
        public string InstanceId { get; } = Guid.NewGuid().ToString("N")[..10];

        public WorldBossDefinition Definition { get; } = definition;

        public Monster Monster { get; } = monster;

        public DateTime SpawnedAtUtc { get; } = spawnedAtUtc;

        public DateTime DespawnAtUtc { get; } = despawnAtUtc;

        public long MaximumHealth { get; } = maximumHealth;

        public long TotalDamage { get; set; }

        public Dictionary<Player, DamageRecord> DamageByPlayer { get; } = [];
    }

    private sealed class DamageRecord(Player player, string login, string characterName)
    {
        public Player Player { get; } = player;

        public string Login { get; } = login;

        public string CharacterName { get; } = characterName;

        public long Damage { get; set; }
    }
}
