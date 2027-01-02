// <copyright file="TopUpMilestonesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.TopUpMilestones;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Tracks cumulative VND top-ups and awards milestone coin/item steps.</summary>
[Guid("8F32B710-4D6E-49B2-A517-3C8F90D14E55")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TopUpMilestonesPlugIn_Name), Description = nameof(PlugInResources.TopUpMilestonesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TopUpMilestonesPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<TopUpMilestonesConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "topUpMilestones";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public TopUpMilestonesConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new TopUpMilestonesConfiguration();

    /// <summary>Records a confirmed VND top-up for <paramref name="login"/>.</summary>
    public void RecordTopUp(string login, long amountVnd, DateTime nowUtc, string detail = "")
    {
        if (string.IsNullOrWhiteSpace(login) || amountVnd <= 0)
        {
            return;
        }

        var cfg = this.Configuration ?? new TopUpMilestonesConfiguration();
        this.StateStore.Update<MilestonesState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new MilestonesState();
                if (!state.Accounts.TryGetValue(login.Trim(), out var acc))
                {
                    acc = new AccountMilestones();
                    state.Accounts[login.Trim()] = acc;
                }

                acc.TotalVnd += amountVnd;
                acc.History.Insert(0, new MilestoneHistoryEntry
                {
                    AtUtc = nowUtc.ToUniversalTime(),
                    Kind = "topup",
                    AmountVnd = amountVnd,
                    Detail = detail,
                });
                if (acc.History.Count > 20)
                {
                    acc.History.RemoveRange(20, acc.History.Count - 20);
                }

                return state;
            });
    }

    /// <summary>Claims <paramref name="stepId"/> once <c>totalVnd &gt;= step.ThresholdVnd</c>.</summary>
    public async ValueTask<bool> TryClaimStepAsync(Player player, string stepId)
    {
        var cfg = this.Configuration ?? new TopUpMilestonesConfiguration();
        if (player.Account is not { } account)
        {
            return false;
        }

        var step = cfg.Steps.FirstOrDefault(s => string.Equals(s.Id, stepId, StringComparison.OrdinalIgnoreCase));
        if (step is null)
        {
            return false;
        }

        var canClaim = false;
        this.StateStore.Update<MilestonesState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new MilestonesState();
                if (!state.Accounts.TryGetValue(account.LoginName, out var acc)
                    || acc.TotalVnd < step.ThresholdVnd
                    || acc.ClaimedStepIds.Contains(step.Id))
                {
                    return state;
                }

                acc.ClaimedStepIds.Add(step.Id);
                canClaim = true;
                return state;
            });

        if (!canClaim)
        {
            return false;
        }

        if (step.Coins > 0)
        {
            await HnmoRewardHelper.TryGrantCoinsDetailedAsync(player, step.CoinType, step.Coins, $"milestone:{account.LoginName}:{step.Id}", $"TopUpMilestone:{step.Id}").ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Enqueues an owed milestone reward for <paramref name="login"/>.</summary>
    public void EnqueueOwedReward(string login, long zen, int coins = 0, HNMO.DataModel.Configuration.CashShopCoinType coinType = HNMO.DataModel.Configuration.CashShopCoinType.GoblinPoints, string stepId = "")
    {
        if (string.IsNullOrWhiteSpace(login) || (zen <= 0 && coins <= 0))
        {
            return;
        }

        var cfg = this.Configuration ?? new TopUpMilestonesConfiguration();
        this.StateStore.Update<MilestonesState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new MilestonesState();
                var key = login.Trim();
                if (!state.Accounts.TryGetValue(key, out var acc))
                {
                    acc = new AccountMilestones();
                    state.Accounts[key] = acc;
                }

                acc.Owed.Add(new OwedMilestoneReward
                {
                    Id = Guid.NewGuid().ToString("N")[..12],
                    StepId = stepId,
                    Zen = Math.Max(0, zen),
                    Coins = Math.Max(0, coins),
                    CoinType = coinType,
                });
                return state;
            });
    }

    /// <summary>Delivers any owed milestone rewards queued for <paramref name="player"/>.</summary>
    public async ValueTask<int> TryTakeOwedAsync(Player player)
    {
        if (player.Account is not { } account)
        {
            return 0;
        }

        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            var cfg = this.Configuration ?? new TopUpMilestonesConfiguration();
            var state = this.StateStore.Read<MilestonesState>(cfg.FileName, SectionKey);
            if (state is null || !state.Accounts.TryGetValue(account.LoginName, out var acc) || acc.Owed.Count == 0)
            {
                return 0;
            }

            var pending = acc.Owed.ToList();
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
                        $"milestone:owed:{account.LoginName}:{reward.Id}",
                        $"TopUpMilestoneOwed:{reward.StepId}").ConfigureAwait(false);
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
                this.StateStore.Update<MilestonesState>(
                    cfg.FileName,
                    SectionKey,
                    existing =>
                    {
                        var next = existing ?? new MilestonesState();
                        if (next.Accounts.TryGetValue(account.LoginName, out var target))
                        {
                            target.Owed.RemoveAll(r => claimedIds.Contains(r.Id));
                        }

                        return next;
                    });
            }

            return claimedIds.Count;
        }).ConfigureAwait(false);
    }

    /// <summary>Sends <c>HnmoTopUpMilestonesState</c> camelCase JSON via <see cref="IHnmoTopUpMilestonesViewPlugIn"/>.</summary>
    public async ValueTask SendStateAsync(Player player, string result = "ok", string messageEn = "", string messageVi = "")
    {
        var cfg = this.Configuration ?? new TopUpMilestonesConfiguration();
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.StateStore.Read<MilestonesState>(cfg.FileName, SectionKey) ?? new MilestonesState();
        state.Accounts.TryGetValue(login, out var acc);
        var totalVnd = acc?.TotalVnd ?? 0;
        var claimed = acc?.ClaimedStepIds ?? [];
        var nextThreshold = cfg.Steps.Where(s => s.ThresholdVnd > totalVnd).OrderBy(s => s.ThresholdVnd).FirstOrDefault()?.ThresholdVnd ?? 0;

        var payload = new
        {
            v = 1,
            enabled = true,
            allowWebsite = cfg.AllowWebsite,
            totalVnd,
            nextThresholdVnd = nextThreshold,
            steps = cfg.Steps.Select(s =>
            {
                var reached = totalVnd >= s.ThresholdVnd;
                var isClaimed = claimed.Contains(s.Id);
                return new
                {
                    id = s.Id,
                    thresholdVnd = s.ThresholdVnd,
                    titleEn = s.TitleEn,
                    titleVi = s.TitleVi,
                    coinType = s.CoinType.ToString(),
                    coins = s.Coins,
                    zen = s.Zen,
                    items = s.ItemQuantity > 0
                        ? new[] { new { group = s.ItemGroup, number = s.ItemNumber, level = (byte)0, optionLevel = (byte)0, withLuck = false, withSkill = false, quantity = s.ItemQuantity, name = $"{s.ItemGroup}:{s.ItemNumber}" } }
                        : Array.Empty<object>(),
                    reached,
                    claimed = isClaimed,
                    claimable = reached && !isClaimed,
                };
            }),
            owed = (acc?.Owed ?? []).Select(o => new
            {
                id = o.Id,
                stepId = o.StepId,
                zen = o.Zen,
                coins = o.Coins,
                coinType = o.CoinType.ToString(),
            }),
            history = (acc?.History ?? []).Take(20).Select(h => new
            {
                atUtc = h.AtUtc.ToString("O"),
                atSydney = h.AtUtc.ToString("O"),
                kind = h.Kind,
                amountVnd = h.AmountVnd,
                detail = h.Detail,
            }),
            result,
            messageEn,
            messageVi,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoTopUpMilestonesViewPlugIn>(v => v.ShowTopUpMilestonesAsync(json, true)).ConfigureAwait(false);
    }

    public sealed class MilestonesState
    {
        public Dictionary<string, AccountMilestones> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class AccountMilestones
    {
        public long TotalVnd { get; set; }
        public HashSet<string> ClaimedStepIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<MilestoneHistoryEntry> History { get; set; } = [];
        public List<OwedMilestoneReward> Owed { get; set; } = [];
    }

    public sealed class OwedMilestoneReward
    {
        public string Id { get; set; } = string.Empty;
        public string StepId { get; set; } = string.Empty;
        public long Zen { get; set; }
        public int Coins { get; set; }
        public HNMO.DataModel.Configuration.CashShopCoinType CoinType { get; set; } = HNMO.DataModel.Configuration.CashShopCoinType.GoblinPoints;
    }

    public sealed class MilestoneHistoryEntry
    {
        public DateTime AtUtc { get; set; }
        public string Kind { get; set; } = string.Empty;
        public long AmountVnd { get; set; }
        public string Detail { get; set; } = string.Empty;
    }
}
