// <copyright file="LuckyNumberPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LuckyNumber;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Persistence;

/// <summary>Daily lucky number draw with coin and queued jewel rewards.</summary>
[Guid("2B8F7E31-1D94-4C05-B87E-442A691E73D0")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LuckyNumberPlugIn_Name), Description = nameof(PlugInResources.LuckyNumberPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class LuckyNumberPlugIn : IPeriodicTaskPlugIn, IPlayerStateChangedPlugIn, ISupportCustomConfiguration<LuckyNumberConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <summary>The JSON section key inside <c>hnmo-state.json</c>.</summary>
    public const string SectionKey = "luckyNumber";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ConditionalWeakTable<GameContext, TickGate> _gates = [];
    private int _forced;

    /// <inheritdoc />
    public LuckyNumberConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <summary>Gets or sets an optional override determining whether cash shop is available for paid picks.</summary>
    public Func<IGameContext, bool>? IsCashShopAvailableOverride { get; set; }

    /// <summary>Gets or sets an optional override determining whether the database is available for immediate payouts.</summary>
    public Func<Player, bool>? IsDatabaseAvailableOverride { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new LuckyNumberConfiguration();

    /// <inheritdoc />
    public void ForceStart() => System.Threading.Interlocked.Increment(ref this._forced);

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var gate = this._gates.GetValue(gameContext, _ => new());
        var now = gameContext.Clock.UtcNow;
        if (System.Threading.Interlocked.Exchange(ref this._forced, 0) == 0
            && gate.LastCheckUtc != DateTime.MinValue
            && now - gate.LastCheckUtc < TimeSpan.FromSeconds(15))
        {
            return;
        }

        gate.LastCheckUtc = now;
        var cfg = this.Configuration ?? new LuckyNumberConfiguration();
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZoneId);
        var (roundKey, drawUtc) = GetCurrentRound(cfg, now, tz);
        if (now < drawUtc)
        {
            return;
        }

        LuckyNumberState.DrawEntry? draw = null;
        var payouts = new List<(string Login, CashShopCoinType CoinType, int Coins, string Reference)>();

        this.StateStore.Update<LuckyNumberState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new LuckyNumberState();
                if (state.RecentDraws.Any(d => string.Equals(d.DateKey, roundKey, StringComparison.Ordinal)))
                {
                    return state;
                }

                var min = Math.Min(cfg.MinNumber, cfg.MaxNumber);
                var max = Math.Max(cfg.MinNumber, cfg.MaxNumber);
                var winningNumber = Rand.GetRandomizer().NextInt(min, max + 1);

                var winners = new List<LuckyNumberState.WinnerEntry>();
                var pickCount = 0;

                foreach (var (login, picks) in state.PicksByAccount)
                {
                    pickCount += picks.Count;
                    for (var i = 0; i < picks.Count; i++)
                    {
                        var pick = picks[i];
                        var isExact = pick.Number == winningNumber;
                        var isLastDigit = !isExact && cfg.EnableLastDigitPrize && Math.Abs(pick.Number % 10) == Math.Abs(winningNumber % 10);
                        if (!isExact && !isLastDigit)
                        {
                            continue;
                        }

                        var tier = isExact ? "exact" : "lastDigit";
                        var coins = isExact ? cfg.ExactMatchCoins : cfg.LastDigitCoins;
                        var coinType = isExact ? cfg.ExactMatchCoinType : cfg.LastDigitCoinType;
                        var jewelGroup = isExact ? cfg.ExactMatchJewelGroup : cfg.LastDigitJewelGroup;
                        var jewelNumber = isExact ? cfg.ExactMatchJewelNumber : cfg.LastDigitJewelNumber;
                        var jewelCount = isExact ? cfg.ExactMatchJewelCount : cfg.LastDigitJewelCount;

                        if (coins > 0)
                        {
                            payouts.Add((login, coinType, coins, $"lucky:{roundKey}:{login}:{i}"));
                        }

                        if (jewelCount > 0)
                        {
                            if (!state.OwedByAccount.TryGetValue(login, out var owedList))
                            {
                                owedList = [];
                                state.OwedByAccount[login] = owedList;
                            }

                            owedList.Add(new LuckyNumberState.OwedJewelEntry
                            {
                                DateKey = roundKey,
                                Tier = tier,
                                Group = jewelGroup,
                                Number = jewelNumber,
                                Count = jewelCount,
                                Name = $"{jewelGroup}:{jewelNumber}",
                            });
                        }

                        winners.Add(new LuckyNumberState.WinnerEntry
                        {
                            Name = string.IsNullOrWhiteSpace(pick.CharacterName) ? login : pick.CharacterName,
                            Number = pick.Number,
                            Tier = tier,
                            Coins = coins,
                            CoinType = coinType,
                            JewelCount = jewelCount,
                        });
                    }
                }

                draw = new LuckyNumberState.DrawEntry
                {
                    DateKey = roundKey,
                    WinningNumber = winningNumber,
                    DrawnAtUtc = now,
                    PickCount = pickCount,
                    Winners = winners,
                };

                state.RecentDraws.Insert(0, draw);
                if (state.RecentDraws.Count > 10)
                {
                    state.RecentDraws.RemoveRange(10, state.RecentDraws.Count - 10);
                }

                state.PicksByAccount.Clear();
                state.RoundKey = roundKey;
                return state;
            });

        if (draw is not null && payouts.Count > 0)
        {
            var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
            foreach (var (login, coinType, coins, reference) in payouts)
            {
                var target = players.FirstOrDefault(p => p.Account is { } acc && string.Equals(acc.LoginName, login, StringComparison.OrdinalIgnoreCase));
                var dbAvailable = target is not null && !target.SavesDisabled && (this.IsDatabaseAvailableOverride?.Invoke(target) ?? true);
                if (dbAvailable && target is not null)
                {
                    var outcome = await HnmoRewardHelper.TryGrantCoinsDetailedAsync(target, coinType, coins, reference, "LuckyNumber").ConfigureAwait(false);
                    if (outcome != CoinGrantOutcome.Failed)
                    {
                        continue;
                    }
                }

                this.QueuePendingPayout(cfg, login, coinType, coins, reference, now);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState != PlayerState.EnteredWorld || player.SelectedCharacter is null)
        {
            return;
        }

        await this.DeliverOwedJewelsAsync(player).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: false, eventNotice: null).ConfigureAwait(false);
    }

    /// <summary>Submits a number pick for <paramref name="player"/> in the active daily round.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The chosen number.</param>
    /// <returns><c>true</c> if the pick was accepted.</returns>
    public async ValueTask<bool> SubmitPickAsync(Player player, int number)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Account is not { } account || player.SelectedCharacter is not { } character)
        {
            return false;
        }

        var cfg = this.Configuration ?? new LuckyNumberConfiguration();
        if (cfg.EntryCostCoins > 0 && cfg.RequireCashShopForPaidPick && !this.IsCashShopAvailable(player.GameContext))
        {
            await this.SendStateAsync(player, true, new { result = "cashShopUnavailable", textEn = "Cash shop is unavailable for paid picks.", textVi = "Cửa hàng tiền mặt hiện không khả dụng." }).ConfigureAwait(false);
            return false;
        }

        if (cfg.EntryCostCoins > 0 && (player.SavesDisabled || (this.IsDatabaseAvailableOverride?.Invoke(player) is false)))
        {
            await this.SendStateAsync(player, true, new { result = "deferredDbUnavailable", textEn = "Database unavailable; please retry shortly.", textVi = "Cơ sở dữ liệu tạm gián đoạn; vui lòng thử lại." }).ConfigureAwait(false);
            return false;
        }

        var min = Math.Min(cfg.MinNumber, cfg.MaxNumber);
        var max = Math.Max(cfg.MinNumber, cfg.MaxNumber);
        if (number < min || number > max)
        {
            await this.SendStateAsync(player, true, new { result = "invalidNumber", textEn = "Number out of range.", textVi = "Số nằm ngoài phạm vi." }).ConfigureAwait(false);
            return false;
        }

        var now = player.GameContext.Clock.UtcNow;
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZoneId);
        var (roundKey, _) = GetCurrentRound(cfg, now, tz);
        var login = account.LoginName;

        var currentCount = 0;
        this.StateStore.Update<LuckyNumberState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new LuckyNumberState();
                if (!string.Equals(state.RoundKey, roundKey, StringComparison.Ordinal))
                {
                    state.RoundKey = roundKey;
                    state.PicksByAccount.Clear();
                }

                currentCount = state.PicksByAccount.TryGetValue(login, out var list) ? list.Count : 0;
                return state;
            });

        if (currentCount >= Math.Max(1, cfg.MaxPicksPerAccountPerDay))
        {
            await this.SendStateAsync(player, true, new { result = "limitReached", textEn = "Daily pick limit reached.", textVi = "Đã đạt giới hạn chọn số hôm nay." }).ConfigureAwait(false);
            return false;
        }

        if (cfg.EntryCostZen > 0 && !player.TryRemoveMoney(cfg.EntryCostZen))
        {
            await this.SendStateAsync(player, true, new { result = "notEnoughZen", textEn = "Not enough Zen.", textVi = "Không đủ Zen." }).ConfigureAwait(false);
            return false;
        }

        var accepted = false;
        this.StateStore.Update<LuckyNumberState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new LuckyNumberState();
                if (!string.Equals(state.RoundKey, roundKey, StringComparison.Ordinal))
                {
                    state.RoundKey = roundKey;
                    state.PicksByAccount.Clear();
                }

                if (!state.PicksByAccount.TryGetValue(login, out var list))
                {
                    list = [];
                    state.PicksByAccount[login] = list;
                }

                if (list.Count < Math.Max(1, cfg.MaxPicksPerAccountPerDay))
                {
                    list.Add(new LuckyNumberState.PickEntry
                    {
                        Number = number,
                        Source = "game",
                        AtUtc = now,
                        CharacterName = character.Name,
                    });
                    accepted = true;
                }

                return state;
            });

        if (!accepted && cfg.EntryCostZen > 0)
        {
            player.TryAddMoney(cfg.EntryCostZen);
            return false;
        }

        await this.SendStateAsync(player, true, new { result = "picked", textEn = $"Picked {number}.", textVi = $"Đã chọn số {number}." }).ConfigureAwait(false);
        return true;
    }

    /// <summary>Delivers queued owed jewels to <paramref name="player"/> when inventory space allows.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The number of owed entries delivered.</returns>
    public async ValueTask<int> DeliverOwedJewelsAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Account is not { } account || player.Inventory is null)
        {
            return 0;
        }

        var cfg = this.Configuration ?? new LuckyNumberConfiguration();
        var state = this.StateStore.Read<LuckyNumberState>(cfg.FileName, SectionKey);
        if (state is null || !state.OwedByAccount.TryGetValue(account.LoginName, out var owed) || owed.Count == 0)
        {
            return 0;
        }

        var deliveredIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in owed)
        {
            var itemDef = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == entry.Group && i.Number == entry.Number);
            if (itemDef is null)
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
            item.Definition = itemDef;
            item.Durability = Math.Max((byte)1, (byte)Math.Min(entry.Count, itemDef.Durability));
            if (!await player.Inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                break;
            }

            var saved = await HNMO.GameLogic.CashShop.CashShopReceipts.LeaveIfUnknownAsync(player, await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
            if (saved is true)
            {
                deliveredIds.Add(entry.Id);
            }
            else
            {
                if (saved is false)
                {
                    await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                }

                break;
            }
        }

        if (deliveredIds.Count > 0)
        {
            this.StateStore.Update<LuckyNumberState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var s = existing ?? new LuckyNumberState();
                    if (s.OwedByAccount.TryGetValue(account.LoginName, out var list))
                    {
                        list.RemoveAll(o => deliveredIds.Contains(o.Id));
                    }

                    return s;
                });
        }

        return deliveredIds.Count;
    }

    /// <summary>Queues a deferred coin payout when the database or player save path is unavailable.</summary>
    /// <param name="cfg">The active configuration.</param>
    /// <param name="login">The recipient account login.</param>
    /// <param name="coinType">The coin currency.</param>
    /// <param name="coins">The coin amount.</param>
    /// <param name="reference">The idempotency reference.</param>
    /// <param name="nowUtc">The UTC timestamp.</param>
    public void QueuePendingPayout(
        LuckyNumberConfiguration cfg,
        string login,
        CashShopCoinType coinType,
        int coins,
        string reference,
        DateTime nowUtc)
    {
        if (coins <= 0 || string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(reference))
        {
            return;
        }

        this.StateStore.Update<LuckyNumberState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new LuckyNumberState();
                if (!state.PendingPayouts.Any(p => string.Equals(p.Reference, reference, StringComparison.Ordinal)))
                {
                    state.PendingPayouts.Add(new LuckyNumberState.PendingPayoutEntry
                    {
                        Login = login,
                        CoinType = coinType,
                        Coins = coins,
                        Reference = reference,
                        QueuedAtUtc = nowUtc.ToUniversalTime(),
                    });
                }

                return state;
            });
    }

    /// <summary>Sends the <c>HnmoLuckyNumberState</c> JSON snapshot to <paramref name="player"/>.</summary>
    public async ValueTask SendStateAsync(Player player, bool requested, object? eventNotice = null)
    {
        var cfg = this.Configuration ?? new LuckyNumberConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var tz = BonusEventsPlugIn.ResolveTimeZone(cfg.TimeZoneId);
        var (roundKey, nextDrawUtc) = GetCurrentRound(cfg, now, tz);
        var state = this.StateStore.Read<LuckyNumberState>(cfg.FileName, SectionKey) ?? new LuckyNumberState();
        var login = player.Account?.LoginName ?? string.Empty;

        var myPicks = state.PicksByAccount.TryGetValue(login, out var p) ? p : [];
        var owed = state.OwedByAccount.TryGetValue(login, out var o) ? o : [];
        var totalRange = Math.Max(1, Math.Abs(cfg.MaxNumber - cfg.MinNumber) + 1);
        var exactPercent = Math.Round(100.0 / totalRange, 2);
        var lastDigitPercent = cfg.EnableLastDigitPrize ? Math.Round(900.0 / (totalRange * 10.0), 2) : 0.0;

        var payload = new
        {
            v = 1,
            enabled = true,
            allowWebsite = cfg.AllowWebsite,
            now = new DateTimeOffset(DateTime.SpecifyKind(now.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            timeZone = tz.Id,
            drawTime = cfg.DrawTime,
            roundKey,
            nextDrawAt = new DateTimeOffset(nextDrawUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
            minNumber = cfg.MinNumber,
            maxNumber = cfg.MaxNumber,
            maxPicksPerDay = cfg.MaxPicksPerAccountPerDay,
            entryCostZen = cfg.EntryCostZen,
            odds = new { exactPercent, lastDigitPercent },
            prizes = new
            {
                exact = new
                {
                    coins = cfg.ExactMatchCoins,
                    coinType = cfg.ExactMatchCoinType.ToString(),
                    jewelCount = cfg.ExactMatchJewelCount,
                    jewelName = $"{cfg.ExactMatchJewelGroup}:{cfg.ExactMatchJewelNumber}",
                },
                lastDigit = new
                {
                    enabled = cfg.EnableLastDigitPrize,
                    coins = cfg.LastDigitCoins,
                    coinType = cfg.LastDigitCoinType.ToString(),
                    jewelCount = cfg.LastDigitJewelCount,
                    jewelName = $"{cfg.LastDigitJewelGroup}:{cfg.LastDigitJewelNumber}",
                },
            },
            totalPicksToday = state.PicksByAccount.Values.Sum(x => x.Count),
            myPicks = myPicks.Select(x => new
            {
                number = x.Number,
                source = x.Source,
                at = new DateTimeOffset(DateTime.SpecifyKind(x.AtUtc.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            }),
            owed = owed.Select(x => new
            {
                id = x.Id,
                dateKey = x.DateKey,
                tier = x.Tier,
                group = x.Group,
                number = x.Number,
                count = x.Count,
                name = x.Name,
            }),
            recentDraws = state.RecentDraws.Select(d => new
            {
                dateKey = d.DateKey,
                winningNumber = d.WinningNumber,
                drawnAt = new DateTimeOffset(DateTime.SpecifyKind(d.DrawnAtUtc.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
                pickCount = d.PickCount,
                winners = d.Winners.Select(w => new
                {
                    name = w.Name,
                    number = w.Number,
                    tier = w.Tier,
                    coins = w.Coins,
                    coinType = w.CoinType.ToString(),
                    jewelCount = w.JewelCount,
                }),
            }),
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoLuckyNumberViewPlugIn>(v => v.ShowLuckyNumberAsync(json, requested)).ConfigureAwait(false);
    }

    private static (string RoundKey, DateTime DrawUtc) GetCurrentRound(LuckyNumberConfiguration cfg, DateTime utcNow, TimeZoneInfo tz)
    {
        var utc = DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        var drawTod = TimeSpan.TryParseExact(cfg.DrawTime?.Trim(), ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : new TimeSpan(20, 0, 0);

        var drawLocal = localNow.Date + drawTod;
        var drawUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(drawLocal, DateTimeKind.Unspecified), tz);
        return (localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), drawUtc);
    }

    private bool IsCashShopAvailable(IGameContext context)
        => this.IsCashShopAvailableOverride?.Invoke(context)
            ?? (context.Realm != RealmKind.Arena
                && context.Configuration.CashShopConfiguration is not null
                && CashShopFeaturePlugIn.GetSettings(context) is not null);

    private sealed class TickGate
    {
        public DateTime LastCheckUtc { get; set; } = DateTime.MinValue;
    }
}
