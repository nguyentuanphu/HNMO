// <copyright file="MultiVaultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MultiVault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Manages multiple vault pages per account and <c>/vault</c> switching/purchasing.</summary>
[Guid("9D1E4F28-7A3B-4C95-B812-6F0E3C7D9A24")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MultiVaultPlugIn_Name), Description = nameof(PlugInResources.MultiVaultPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MultiVaultPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<MultiVaultConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "multiVault.account";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public MultiVaultConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Finds the active <see cref="MultiVaultPlugIn"/> on <paramref name="context"/>.</summary>
    public static MultiVaultPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<MultiVaultPlugIn>();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MultiVaultConfiguration();

    /// <summary>Computes the number of unlocked vault pages for <paramref name="player"/>.</summary>
    public int GetUnlockedCount(Player player)
    {
        var cfg = this.Configuration ?? new MultiVaultConfiguration();
        var isVip = (player.Attributes?[Stats.IsVip] ?? 0) > 0;
        var extra = 0;
        if (player.Account is { } account)
        {
            var state = this.StateStore.Read<MultiVaultState>(cfg.FileName, SectionKey);
            if (state is not null && state.Accounts.TryGetValue(account.LoginName, out var rec))
            {
                extra = rec.PurchasedExtraVaults;
            }
        }

        return Math.Clamp(cfg.DefaultVaultCount + (isVip ? cfg.VipExtraVaults : 0) + extra, 1, Math.Max(1, cfg.MaxVaultsPerAccount));
    }

    /// <summary>Switches <paramref name="player"/>'s active 0-based vault page or buys an extra page.</summary>
    public async ValueTask HandleCommandAsync(Player player, string? argument)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new MultiVaultConfiguration();
        if (!cfg.Enabled)
        {
            var disabledJson = JsonSerializer.Serialize(new { enabled = false }, JsonOptions);
            await player.ShowAsync<IHnmoVaultPageViewPlugIn>(v => v.ShowVaultPagesAsync(disabledJson)).ConfigureAwait(false);
            return;
        }

        if (player.Account is not { } account)
        {
            return;
        }

        var arg = argument?.Trim() ?? string.Empty;
        var success = true;
        var message = string.Empty;

        if (string.Equals(arg, "buy", StringComparison.OrdinalIgnoreCase))
        {
            var unlocked = this.GetUnlockedCount(player);
            if (unlocked >= cfg.MaxVaultsPerAccount)
            {
                success = false;
                message = "Maximum vaults already unlocked.";
            }
            else if (cfg.PurchaseExtraVaultCost > 0 && account.GetCoins(cfg.PurchaseCoinType) < cfg.PurchaseExtraVaultCost)
            {
                success = false;
                message = "Not enough coins.";
            }
            else
            {
                var paid = cfg.PurchaseExtraVaultCost <= 0
                    || await player.ChangeCoinsAsync(cfg.PurchaseCoinType, -cfg.PurchaseExtraVaultCost, CashShopBalanceReason.ExtraVault).ConfigureAwait(false);
                if (!paid)
                {
                    success = false;
                    message = "Failed to deduct coins.";
                }
                else
                {
                    this.StateStore.Update<MultiVaultState>(
                        cfg.FileName,
                        SectionKey,
                        existing =>
                        {
                            var state = existing ?? new MultiVaultState();
                            if (!state.Accounts.TryGetValue(account.LoginName, out var rec))
                            {
                                rec = new AccountVaultMeta();
                                state.Accounts[account.LoginName] = rec;
                            }

                            rec.PurchasedExtraVaults++;
                            return state;
                        });
                    message = "Unlocked an extra vault page.";
                }
            }
        }
        else if (int.TryParse(arg, out var pageOneBased))
        {
            var unlocked = this.GetUnlockedCount(player);
            if (pageOneBased < 1 || pageOneBased > unlocked)
            {
                success = false;
                message = $"Page must be between 1 and {unlocked}.";
            }
            else
            {
                this.StateStore.Update<MultiVaultState>(
                    cfg.FileName,
                    SectionKey,
                    existing =>
                    {
                        var state = existing ?? new MultiVaultState();
                        if (!state.Accounts.TryGetValue(account.LoginName, out var rec))
                        {
                            rec = new AccountVaultMeta();
                            state.Accounts[account.LoginName] = rec;
                        }

                        rec.ActivePage = pageOneBased - 1;
                        return state;
                    });
                message = $"Switched to vault page {pageOneBased}.";
            }
        }

        var meta = this.StateStore.Read<MultiVaultState>(cfg.FileName, SectionKey)?.Accounts.GetValueOrDefault(account.LoginName);
        var active = Math.Clamp(meta?.ActivePage ?? 0, 0, Math.Max(0, this.GetUnlockedCount(player) - 1));
        var payload = new
        {
            enabled = true,
            active,
            unlocked = this.GetUnlockedCount(player),
            max = cfg.MaxVaultsPerAccount,
            price = cfg.PurchaseExtraVaultCost,
            coinType = cfg.PurchaseCoinType.ToString(),
            balance = account.GetCoins(cfg.PurchaseCoinType),
            success,
            message,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoVaultPageViewPlugIn>(v => v.ShowVaultPagesAsync(json)).ConfigureAwait(false);
    }

    public sealed class MultiVaultState
    {
        public Dictionary<string, AccountVaultMeta> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class AccountVaultMeta
    {
        public int ActivePage { get; set; }

        public int PurchasedExtraVaults { get; set; }
    }
}
