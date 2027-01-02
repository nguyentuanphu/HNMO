// <copyright file="TopRacesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.TopRaces;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Tracks periodic competitive player races across resets, levels, bosses, monsters, events, and PK.</summary>
[Guid("3E7A1C52-9B84-4D06-A2F3-58C1E9D04B7A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TopRacesPlugIn_Name), Description = nameof(PlugInResources.TopRacesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TopRacesPlugIn :
    IPeriodicTaskPlugIn,
    IAttackableGotKilledPlugIn,
    ICharacterLevelUpPlugIn,
    IMiniGameEndedPlugIn,
    IPlayerStateChangedPlugIn,
    ISupportCustomConfiguration<TopRacesConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "topRaces";
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ConditionalWeakTable<GameContext, TickGate> _gates = [];
    private readonly ConditionalWeakTable<Player, CharacterBaseline> _baselines = [];
    private int _forced;

    /// <inheritdoc />
    public TopRacesConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new TopRacesConfiguration();

    /// <inheritdoc />
    public void ForceStart() => System.Threading.Interlocked.Increment(ref this._forced);

    /// <summary>Observes a character's current resets and level to record <see cref="TopRaceKind.ResetsGained"/>, <see cref="TopRaceKind.LevelsGained"/>, and <see cref="TopRaceKind.LevelReached"/>.</summary>
    /// <param name="player">The player.</param>
    public void ObserveCharacter(Player player)
    {
        if (player.SelectedCharacter is not { } ch || player.Account is null || player.Attributes is null)
        {
            return;
        }

        var baseline = this._baselines.GetValue(player, _ => new CharacterBaseline
        {
            Resets = (long)player.Attributes[Stats.Resets],
            Level = (long)player.Attributes[Stats.Level],
        });

        var currentResets = (long)player.Attributes[Stats.Resets];
        var currentLevel = (long)player.Attributes[Stats.Level];
        var resetDelta = Math.Max(0, currentResets - baseline.Resets);
        var levelDelta = Math.Max(0, currentLevel - baseline.Level);
        baseline.Resets = currentResets;
        baseline.Level = currentLevel;

        var cfg = this.Configuration ?? new TopRacesConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone);

        if (resetDelta > 0)
        {
            this.AddMetric(cfg, player, TopRaceKind.ResetsGained, resetDelta, isHighWater: false, now, tz);
        }

        if (levelDelta > 0)
        {
            this.AddMetric(cfg, player, TopRaceKind.LevelsGained, levelDelta, isHighWater: false, now, tz);
        }

        this.AddMetric(cfg, player, TopRaceKind.LevelReached, currentLevel, isHighWater: true, now, tz);
    }

    /// <summary>Records world boss hunt points into active <see cref="TopRaceKind.BossHuntPoints"/> races.</summary>
    /// <param name="player">The participating player.</param>
    /// <param name="huntPoints">The earned hunt points.</param>
    /// <returns>The task.</returns>
    public ValueTask WorldBossKilledAsync(Player player, int huntPoints)
    {
        if (huntPoints > 0 && player.SelectedCharacter is not null && player.Account is not null)
        {
            var cfg = this.Configuration ?? new TopRacesConfiguration();
            this.AddMetric(cfg, player, TopRaceKind.BossHuntPoints, huntPoints, isHighWater: false, player.GameContext.Clock.UtcNow, BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone));
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var gate = this._gates.GetValue(gameContext, _ => new());
        var now = gameContext.Clock.UtcNow;
        if (System.Threading.Interlocked.Exchange(ref this._forced, 0) == 0
            && gate.LastCheckUtc != DateTime.MinValue
            && now - gate.LastCheckUtc < TickInterval)
        {
            return;
        }

        var elapsedMinutes = gate.LastCheckUtc == DateTime.MinValue ? 0 : (int)Math.Floor((now - gate.LastCheckUtc).TotalMinutes);
        gate.LastCheckUtc = now;
        var cfg = this.Configuration ??= new TopRacesConfiguration();
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone);

        if (elapsedMinutes >= 1)
        {
            foreach (var p in await gameContext.GetPlayersAsync().ConfigureAwait(false))
            {
                if (p.SelectedCharacter is not null && p.Account is not null)
                {
                    this.AddMetric(cfg, p, TopRaceKind.OnlineMinutes, elapsedMinutes, isHighWater: false, now, tz);
                }
            }
        }

        await this.SettleEndedRacesAsync(gameContext, cfg, now).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        var killerPlayer = (killer as IPlayerSurrogate)?.Owner ?? killer as Player;
        if (killerPlayer?.SelectedCharacter is null || killerPlayer.Account is null)
        {
            return default;
        }

        var cfg = this.Configuration ?? new TopRacesConfiguration();
        var now = killerPlayer.GameContext.Clock.UtcNow;
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone);

        if (killed is Monster)
        {
            this.AddMetric(cfg, killerPlayer, TopRaceKind.MonsterKills, 1, isHighWater: false, now, tz);
        }
        else if (killed is Player victim && !ReferenceEquals(victim, killerPlayer) && killerPlayer.DuelRoom is null)
        {
            this.AddMetric(cfg, killerPlayer, TopRaceKind.PkKills, 1, isHighWater: false, now, tz);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask CharacterLeveledUpAsync(Player player)
    {
        this.ObserveCharacter(player);
        return default;
    }

    /// <inheritdoc />
    public ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        if (winner?.SelectedCharacter is null || winner.Account is null)
        {
            return default;
        }

        var cfg = this.Configuration ?? new TopRacesConfiguration();
        var now = winner.GameContext.Clock.UtcNow;
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone);

        foreach (var race in cfg.Races.Where(r => r.Enabled && r.Kind == TopRaceKind.EventWins))
        {
            var matches = race.EventFilter switch
            {
                TopRaceEvent.Any => true,
                TopRaceEvent.BloodCastle => miniGame.Definition.Type == MiniGameType.BloodCastle,
                TopRaceEvent.DevilSquare => miniGame.Definition.Type == MiniGameType.DevilSquare,
                TopRaceEvent.ChaosCastle => miniGame.Definition.Type == MiniGameType.ChaosCastle,
                _ => false,
            };

            if (matches)
            {
                this.AddMetricToRace(cfg, race, winner, 1, isHighWater: false, now, tz);
            }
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

        this.ObserveCharacter(player);
        await this.ClaimAsync(player).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: false, eventNotice: null).ConfigureAwait(false);
    }

    /// <summary>Claims any owed Zen rewards for <paramref name="player"/>.</summary>
    public async ValueTask<int> ClaimAsync(Player player)
    {
        if (player.Account is not { } account)
        {
            return 0;
        }

        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            var cfg = this.Configuration ?? new TopRacesConfiguration();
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

    /// <summary>Sends the <c>HnmoTopRacesState</c> camelCase JSON snapshot to <paramref name="player"/>.</summary>
    public async ValueTask SendStateAsync(Player player, bool requested, object? eventNotice = null)
    {
        var cfg = this.Configuration ?? new TopRacesConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZone);
        var state = this.ReadState(cfg);
        var charName = player.SelectedCharacter?.Name ?? string.Empty;
        var login = player.Account?.LoginName ?? string.Empty;
        var myClass = GetBaseClassIndex(player.SelectedCharacter?.CharacterClass?.Number ?? 0);

        var activeRaces = new List<object>();
        var upcomingRaces = new List<object>();

        foreach (var race in cfg.Races.Where(r => r.Enabled))
        {
            var (periodKey, startUtc, endUtc) = GetWindow(race, now, tz);
            if (startUtc == default)
            {
                continue;
            }

            var startMs = new DateTimeOffset(startUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
            var endMs = new DateTimeOffset(endUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();

            if (now < startUtc)
            {
                upcomingRaces.Add(new { race = race.Id, start = startMs, end = endMs });
                continue;
            }

            if (now >= endUtc)
            {
                continue;
            }

            var boardKey = $"{race.Id}|{periodKey}";
            state.ActiveBoards.TryGetValue(boardKey, out var board);
            var scores = (board?.Scores.Values ?? Enumerable.Empty<TopRacesState.ParticipantScore>())
                .Where(s => race.Scope != TopRaceScope.OneClass || s.ClassIndex == race.TargetClass)
                .Where(s => race.Scope != TopRaceScope.PerClass || s.ClassIndex == myClass)
                .OrderByDescending(s => s.Value)
                .ToList();

            var myIdx = scores.FindIndex(s => string.Equals(s.Name, charName, StringComparison.OrdinalIgnoreCase));
            activeRaces.Add(new
            {
                race = race.Id,
                start = startMs,
                end = endMs,
                eligible = race.Scope != TopRaceScope.OneClass || myClass == race.TargetClass,
                table = race.Scope == TopRaceScope.PerClass ? myClass : -1,
                myRank = myIdx >= 0 ? myIdx + 1 : 0,
                myValue = myIdx >= 0 ? scores[myIdx].Value : 0L,
                top = scores.Take(10).Select((s, idx) => new { rank = idx + 1, name = s.Name, value = s.Value, cls = s.ClassIndex }),
            });
        }

        var owed = state.OwedByAccount.TryGetValue(login, out var o) ? o : [];
        var payload = new
        {
            v = 1,
            now = new DateTimeOffset(DateTime.SpecifyKind(now.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            myClass,
            races = activeRaces,
            upcoming = upcomingRaces,
            history = state.History.Take(6).Select(h => new
            {
                raceId = h.RaceId,
                titleEn = h.TitleEn,
                titleVi = h.TitleVi,
                kind = h.Kind.ToString(),
                period = h.Period.ToString(),
                periodKey = h.PeriodKey,
                start = new DateTimeOffset(h.StartUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                end = new DateTimeOffset(h.EndUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                paid = h.Paid,
                tables = new[]
                {
                    new
                    {
                        cls = -1,
                        lines = h.Top.Select((t, idx) => new { rank = idx + 1, name = t.Name, value = t.Value, cls = t.ClassIndex }),
                    },
                },
            }),
            owed = owed.Select(x => new
            {
                raceId = x.RaceId,
                titleEn = x.TitleEn,
                titleVi = x.TitleVi,
                period = x.Period,
                rank = x.Rank,
                reward = new { zen = x.Zen, items = x.ItemSpec },
            }),
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoTopRacesViewPlugIn>(v => v.ShowTopRacesAsync(json, requested)).ConfigureAwait(false);
    }

    private static (string PeriodKey, DateTime StartUtc, DateTime EndUtc) GetWindow(TopRaceDefinition race, DateTime utcNow, TimeZoneInfo tz)
    {
        var utc = DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        DateTime startLocal;
        DateTime endLocal;
        string key;

        switch (race.Period)
        {
            case TopRacePeriod.Daily:
                startLocal = localNow.Date;
                endLocal = startLocal.AddDays(1);
                key = startLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                break;

            case TopRacePeriod.Weekly:
                var diff = ((int)localNow.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
                startLocal = localNow.Date.AddDays(-diff);
                endLocal = startLocal.AddDays(7);
                key = startLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                break;

            case TopRacePeriod.Monthly:
                startLocal = new DateTime(localNow.Year, localNow.Month, 1);
                endLocal = startLocal.AddMonths(1);
                key = startLocal.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                break;

            case TopRacePeriod.Custom:
                if (!DateTime.TryParseExact(race.Start?.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out startLocal)
                    || !DateTime.TryParseExact(race.End?.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out endLocal)
                    || endLocal <= startLocal)
                {
                    return (string.Empty, default, default);
                }

                key = $"custom:{startLocal:yyyyMMddHHmm}";
                break;

            default:
                return (string.Empty, default, default);
        }

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified), tz);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(endLocal, DateTimeKind.Unspecified), tz);
        return (key, startUtc, endUtc);
    }

    private static int GetBaseClassIndex(int classNumber) => classNumber switch
    {
        0 or 1 or 2 or 3 => 0,     // Dark Wizard
        16 or 17 or 18 or 19 => 1, // Dark Knight
        32 or 33 or 34 or 35 => 2, // Fairy Elf
        48 or 49 or 50 => 3,       // Magic Gladiator
        64 or 65 or 66 => 4,       // Dark Lord
        80 or 81 or 82 or 83 => 5, // Summoner
        96 or 97 or 98 => 6,       // Rage Fighter
        _ => 0,
    };

    private void AddMetric(TopRacesConfiguration cfg, Player player, TopRaceKind kind, long value, bool isHighWater, DateTime utcNow, TimeZoneInfo tz)
    {
        foreach (var race in cfg.Races.Where(r => r.Enabled && r.Kind == kind))
        {
            this.AddMetricToRace(cfg, race, player, value, isHighWater, utcNow, tz);
        }
    }

    private void AddMetricToRace(TopRacesConfiguration cfg, TopRaceDefinition race, Player player, long value, bool isHighWater, DateTime utcNow, TimeZoneInfo tz)
    {
        var (periodKey, startUtc, endUtc) = GetWindow(race, utcNow, tz);
        if (startUtc == default || utcNow < startUtc || utcNow >= endUtc)
        {
            return;
        }

        var charName = player.SelectedCharacter!.Name;
        var login = player.Account!.LoginName;
        var cls = GetBaseClassIndex(player.SelectedCharacter.CharacterClass?.Number ?? 0);
        if (race.Scope == TopRaceScope.OneClass && cls != race.TargetClass)
        {
            return;
        }

        var boardKey = $"{race.Id}|{periodKey}";
        this.UpdateState(cfg, state =>
        {
            if (!state.ActiveBoards.TryGetValue(boardKey, out var board))
            {
                board = new TopRacesState.RaceBoard
                {
                    RaceId = race.Id,
                    PeriodKey = periodKey,
                    StartUtc = startUtc,
                    EndUtc = endUtc,
                };
                state.ActiveBoards[boardKey] = board;
            }

            if (!board.Scores.TryGetValue(charName, out var score))
            {
                score = new TopRacesState.ParticipantScore
                {
                    Login = login,
                    Name = charName,
                    ClassIndex = cls,
                };
                board.Scores[charName] = score;
            }

            score.Value = isHighWater ? Math.Max(score.Value, value) : score.Value + value;
        });
    }

    private async ValueTask SettleEndedRacesAsync(GameContext gameContext, TopRacesConfiguration cfg, DateTime now)
    {
        var endedBoards = new List<(TopRacesState.RaceBoard Board, TopRaceDefinition Race)>();
        this.UpdateState(cfg, state =>
        {
            foreach (var (key, board) in state.ActiveBoards.ToList())
            {
                if (board.Paid || now < board.EndUtc)
                {
                    continue;
                }

                var race = cfg.Races.FirstOrDefault(r => string.Equals(r.Id, board.RaceId, StringComparison.OrdinalIgnoreCase));
                if (race is null)
                {
                    state.ActiveBoards.Remove(key);
                    continue;
                }

                board.Paid = true;
                endedBoards.Add((board, race));
                state.ActiveBoards.Remove(key);

                var top = board.Scores.Values
                    .Where(s => s.Value >= Math.Max(1, race.Minimum))
                    .OrderByDescending(s => s.Value)
                    .Take(10)
                    .ToList();

                state.History.Insert(0, new TopRacesState.FinishedRaceRecord
                {
                    RaceId = race.Id,
                    TitleEn = race.TitleEn,
                    TitleVi = race.TitleVi,
                    Kind = race.Kind,
                    Period = race.Period,
                    PeriodKey = board.PeriodKey,
                    StartUtc = board.StartUtc,
                    EndUtc = board.EndUtc,
                    Paid = true,
                    Top = top,
                });

                var maxKeep = Math.Clamp(cfg.HistoryKept, 1, 500);
                if (state.History.Count > maxKeep)
                {
                    state.History.RemoveRange(maxKeep, state.History.Count - maxKeep);
                }
            }
        });

        if (endedBoards.Count == 0)
        {
            return;
        }

        var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
        foreach (var (board, race) in endedBoards)
        {
            var ranked = board.Scores.Values
                .Where(s => s.Value >= Math.Max(1, race.Minimum))
                .OrderByDescending(s => s.Value)
                .ToList();

            for (var i = 0; i < ranked.Count; i++)
            {
                var rank = i + 1;
                var prize = race.Prizes.FirstOrDefault(p => rank >= p.RankFrom && rank <= p.RankTo);
                if (prize is null)
                {
                    continue;
                }

                var winner = ranked[i];
                var target = players.FirstOrDefault(p => p.Account is { } acc && string.Equals(acc.LoginName, winner.Login, StringComparison.OrdinalIgnoreCase));
                if (target is not null && prize.Coins > 0)
                {
                    await HnmoRewardHelper.TryGrantCoinsDetailedAsync(target, prize.CoinType, prize.Coins, $"toprace:{race.Id}:{board.PeriodKey}:{rank}", $"TopRace:{race.Id}").ConfigureAwait(false);
                }

                if (prize.Zen > 0)
                {
                    this.UpdateState(cfg, state =>
                    {
                        if (!state.OwedByAccount.TryGetValue(winner.Login, out var owed))
                        {
                            owed = [];
                            state.OwedByAccount[winner.Login] = owed;
                        }

                        owed.Add(new TopRacesState.OwedRaceReward
                        {
                            RaceId = race.Id,
                            TitleEn = race.TitleEn,
                            TitleVi = race.TitleVi,
                            Period = board.PeriodKey,
                            Rank = rank,
                            Zen = prize.Zen,
                            ItemSpec = prize.ItemSpec,
                        });
                    });
                }
            }
        }
    }

    private TopRacesState ReadState(TopRacesConfiguration cfg)
        => string.IsNullOrWhiteSpace(cfg.FileName)
            ? new TopRacesState()
            : this.StateStore.Read<TopRacesState>(cfg.FileName, SectionKey) ?? new TopRacesState();

    private void UpdateState(TopRacesConfiguration cfg, Action<TopRacesState> mutate)
    {
        var key = string.IsNullOrWhiteSpace(cfg.FileName) ? "mem-top-races" : cfg.FileName;
        this.StateStore.Update<TopRacesState>(
            key,
            SectionKey,
            existing =>
            {
                var state = existing ?? new TopRacesState();
                mutate(state);
                return state;
            });
    }

    private sealed class TickGate
    {
        public DateTime LastCheckUtc { get; set; } = DateTime.MinValue;
    }

    private sealed class CharacterBaseline
    {
        public long Resets { get; set; }

        public long Level { get; set; }
    }
}
