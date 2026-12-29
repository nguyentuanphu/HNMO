// <copyright file="VipPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>VIP membership tiers, EXP/Zen bonuses, daily coin claims, and state writer.</summary>
[Guid("B5EE9346-9ED8-4CC0-8CA2-2D0E27CA2081")]
[PlugIn]
[Display(Name = nameof(PlugInResources.VipPlugIn_Name), Description = nameof(PlugInResources.VipPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class VipPlugIn : IFeaturePlugIn, IExperienceCalculationPlugIn, ISupportCustomConfiguration<VipConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "vip";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public VipConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new VipConfiguration();

    /// <inheritdoc />
    public ValueTask CalculateExperienceAsync(ExperienceCalculationArgs args)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true } || args.Player.Account is not { } account)
        {
            return default;
        }

        var level = this.GetActiveLevel(account.LoginName, args.Player.GameContext.Clock.UtcNow);
        if (level is { ExperiencePercent: > 0 })
        {
            args.Experience *= 1.0 + (level.ExperiencePercent / 100.0);
        }

        return default;
    }

    /// <summary>Purchases a VIP offer for <paramref name="player"/> using idempotent coin debit.</summary>
    public async ValueTask<bool> TryPurchaseOfferAsync(Player player, int levelId, int days)
    {
        var cfg = this.Configuration ?? new VipConfiguration();
        if (!cfg.Enabled || player.Account is not { } account)
        {
            return false;
        }

        var level = cfg.Levels.FirstOrDefault(l => l.LevelId == levelId);
        var offer = level?.Offers.FirstOrDefault(o => o.Days == days);
        if (level is null || offer is null)
        {
            return false;
        }

        if (offer.Price > 0 && !await player.ChangeCoinsAsync(offer.CoinType, -offer.Price, CashShopBalanceReason.CashShopPurchase).ConfigureAwait(false))
        {
            return false;
        }

        var now = player.GameContext.Clock.UtcNow;
        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new VipState();
                state.Memberships.TryGetValue(account.LoginName, out var current);
                var baseTime = current is not null && current.UntilUtc > now ? current.UntilUtc : now;
                state.Memberships[account.LoginName] = new VipMembership
                {
                    LevelId = levelId,
                    UntilUtc = baseTime.AddDays(days),
                    LastDailyClaimDate = current?.LastDailyClaimDate ?? string.Empty,
                };
                return state;
            });

        return true;
    }

    /// <summary>Claims daily VIP coins once per UTC day.</summary>
    public async ValueTask<bool> TryClaimDailyAsync(Player player)
    {
        var cfg = this.Configuration ?? new VipConfiguration();
        if (!cfg.Enabled || player.Account is not { } account)
        {
            return false;
        }

        var now = player.GameContext.Clock.UtcNow;
        var level = this.GetActiveLevel(account.LoginName, now);
        if (level is null || level.DailyCoins <= 0)
        {
            return false;
        }

        var todayKey = now.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var canClaim = false;
        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new VipState();
                if (!state.Memberships.TryGetValue(account.LoginName, out var m) || m.UntilUtc <= now || m.LastDailyClaimDate == todayKey)
                {
                    return state;
                }

                m.LastDailyClaimDate = todayKey;
                canClaim = true;
                return state;
            });

        if (!canClaim)
        {
            return false;
        }

        await HnmoRewardHelper.TryGrantCoinsDetailedAsync(player, level.DailyCoinType, level.DailyCoins, $"vip:daily:{account.LoginName}:{todayKey}", "VipDailyCoins").ConfigureAwait(false);
        return true;
    }

    /// <summary>Sends <c>HnmoVipState</c> camelCase JSON via <see cref="IHnmoVipViewPlugIn"/>.</summary>
    public async ValueTask SendStateAsync(Player player, string status = "ok", string rule = "", uint requestId = 0)
    {
        var cfg = this.Configuration ?? new VipConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.StateStore.Read<VipState>(cfg.FileName, SectionKey) ?? new VipState();
        state.Memberships.TryGetValue(login, out var m);
        var activeLevel = m is not null && m.UntilUtc > now ? cfg.Levels.FirstOrDefault(l => l.LevelId == m.LevelId) : null;
        var todayKey = now.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var payload = new
        {
            enabled = cfg.Enabled,
            realm = player.GameContext.Realm.ToString(),
            accountKey = login,
            active = activeLevel is null ? null : new
            {
                levelId = activeLevel.LevelId,
                nameEn = activeLevel.NameEn,
                nameVi = activeLevel.NameVi,
                untilUtc = m!.UntilUtc.ToUniversalTime().ToString("O"),
                experiencePercent = activeLevel.ExperiencePercent,
                zenPercent = activeLevel.ZenPercent,
                dailyCoins = activeLevel.DailyCoins,
                dailyCoinType = activeLevel.DailyCoinType.ToString(),
            },
            legacyLevel = 0,
            offers = cfg.Levels.SelectMany(l => l.Offers.Select(o => new
            {
                levelId = l.LevelId,
                nameEn = l.NameEn,
                nameVi = l.NameVi,
                days = o.Days,
                price = o.Price,
                coinType = o.CoinType.ToString(),
                offerToken = $"{l.LevelId}:{o.Days}",
                experiencePercent = l.ExperiencePercent,
                zenPercent = l.ZenPercent,
                dailyCoins = l.DailyCoins,
                dailyCoinType = l.DailyCoinType.ToString(),
            })),
            pending = (object?)null,
            daily = new
            {
                available = activeLevel is not null && m?.LastDailyClaimDate != todayKey,
                claimed = m?.LastDailyClaimDate == todayKey,
            },
            status,
            rule,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoVipViewPlugIn>(v => v.ShowVipAsync(requestId, json)).ConfigureAwait(false);
    }

    internal VipLevelDefinition? GetActiveLevel(string login, DateTime nowUtc)
    {
        var cfg = this.Configuration ?? new VipConfiguration();
        var state = this.StateStore.Read<VipState>(cfg.FileName, SectionKey);
        if (state is null || !state.Memberships.TryGetValue(login, out var m) || m.UntilUtc <= nowUtc)
        {
            return null;
        }

        return cfg.Levels.FirstOrDefault(l => l.LevelId == m.LevelId);
    }

    public sealed class VipState
    {
        public Dictionary<string, VipMembership> Memberships { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class VipMembership
    {
        public int LevelId { get; set; }
        public DateTime UntilUtc { get; set; }
        public string LastDailyClaimDate { get; set; } = string.Empty;
    }
}
