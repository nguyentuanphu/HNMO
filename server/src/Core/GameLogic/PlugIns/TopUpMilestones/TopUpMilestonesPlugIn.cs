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
            owed = Array.Empty<object>(),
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
    }

    public sealed class MilestoneHistoryEntry
    {
        public DateTime AtUtc { get; set; }
        public string Kind { get; set; } = string.Empty;
        public long AmountVnd { get; set; }
        public string Detail { get; set; } = string.Empty;
    }
}
