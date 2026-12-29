// <copyright file="JewelBankPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.JewelBank;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Provides per-account Jewel Bank storage (including bound jewels) and state JSON.</summary>
[Guid("B918E2F4-40A9-4D17-9F1C-8A0E5B4C2391")]
[PlugIn]
[Display(Name = nameof(PlugInResources.JewelBankPlugIn_Name), Description = nameof(PlugInResources.JewelBankPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class JewelBankPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<JewelBankConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "jewelBank";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public JewelBankConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Finds the active <see cref="JewelBankPlugIn"/> on <paramref name="context"/>.</summary>
    public static JewelBankPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<JewelBankPlugIn>();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new JewelBankConfiguration();

    /// <summary>Deposits <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) into the account's bank.</summary>
    public bool TryDeposit(Player player, string key, int quantity, bool bound, out string error)
    {
        error = string.Empty;
        var cfg = this.Configuration ?? new JewelBankConfiguration();
        if (player.Account is not { } account || quantity <= 0)
        {
            error = "invalid";
            return false;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            error = "safeZoneOnly";
            return false;
        }

        var def = cfg.Jewels.FirstOrDefault(j => j.Enabled && string.Equals(j.Key, key, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            error = "unknownJewel";
            return false;
        }

        if (player.Inventory is not Storage inventory)
        {
            error = "noInventory";
            return false;
        }

        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var candidates = inventory.Items
            .Where(i => i.Definition?.Group == def.Group
                && i.Definition?.Number == def.Number
                && i.ExpiresAtUtc is null
                && player.GameContext.Restrictions.IsBound(i) == bound
                && (safety is null || !safety.IsItemLocked(player, i)))
            .OrderBy(i => i.ItemSlot)
            .ToList();

        static int GetPieces(Item item) => item.IsStackable() ? Math.Max(1, (int)item.Durability()) : 1;
        if (candidates.Sum(GetPieces) < quantity)
        {
            error = "notEnoughJewels";
            return false;
        }

        var balanceKey = bound ? $"bound:{def.Key}" : def.Key;
        var currentState = this.StateStore.Read<JewelBankState>(cfg.FileName, SectionKey);
        var currentBalance = currentState is not null
            && currentState.BalancesByAccount.TryGetValue(account.LoginName, out var existingBalances)
            ? existingBalances.GetValueOrDefault(balanceKey)
            : 0;
        if ((long)currentBalance + quantity > def.MaxCapacity)
        {
            error = "capacityExceeded";
            return false;
        }

        if (cfg.DepositZenFee > 0 && !player.TryRemoveMoney((int)Math.Min(int.MaxValue, cfg.DepositZenFee)))
        {
            error = "notEnoughZen";
            return false;
        }

        // Remove real jewels from inventory BEFORE crediting the bank.
        var remaining = quantity;
        var removedItems = new List<(Item Item, byte Slot)>();
        var decrementedStacks = new List<(Item Item, double OldDurability)>();
        foreach (var item in candidates)
        {
            if (remaining <= 0)
            {
                break;
            }

            var pieces = GetPieces(item);
            if (item.IsStackable() && pieces > remaining)
            {
                decrementedStacks.Add((item, item.Durability));
                item.Durability -= remaining;
                remaining = 0;
            }
            else if (inventory.TryRemoveItem(item))
            {
                removedItems.Add((item, item.ItemSlot));
                remaining -= pieces;
            }
        }

        if (remaining > 0)
        {
            RestoreInventory();
            if (cfg.DepositZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.DepositZenFee));
            }

            error = "notEnoughJewels";
            return false;
        }

        var ok = false;
        try
        {
            this.StateStore.Update<JewelBankState>(
                cfg.FileName,
                SectionKey,
                existing =>
                {
                    var state = existing ?? new JewelBankState();
                    if (!state.BalancesByAccount.TryGetValue(account.LoginName, out var balances))
                    {
                        balances = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        state.BalancesByAccount[account.LoginName] = balances;
                    }

                    var current = balances.GetValueOrDefault(balanceKey);
                    if ((long)current + quantity > def.MaxCapacity)
                    {
                        return state;
                    }

                    balances[balanceKey] = current + quantity;
                    ok = true;
                    return state;
                });
        }
        catch
        {
            RestoreInventory();
            if (cfg.DepositZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.DepositZenFee));
            }

            throw;
        }

        if (!ok)
        {
            RestoreInventory();
            if (cfg.DepositZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.DepositZenFee));
            }

            error = "capacityExceeded";
        }

        return ok;

        void RestoreInventory()
        {
            foreach (var (stackItem, oldDurability) in decrementedStacks)
            {
                stackItem.Durability = oldDurability;
            }

            foreach (var (removedItem, slot) in removedItems)
            {
                inventory.TryAddItem(slot, removedItem);
            }
        }
    }

    /// <summary>Gets current balance for <paramref name="key"/> (or <c>bound:&lt;key&gt;</c>).</summary>
    public int GetBalance(string login, string key)
    {
        var cfg = this.Configuration ?? new JewelBankConfiguration();
        var state = this.StateStore.Read<JewelBankState>(cfg.FileName, SectionKey);
        return state is not null && state.BalancesByAccount.TryGetValue(login, out var dict)
            ? dict.GetValueOrDefault(key)
            : 0;
    }

    /// <summary>Sends <c>HnmoJewelBankState</c> camelCase JSON via <see cref="IHnmoJewelBankViewPlugIn"/>.</summary>
    public async ValueTask SendStateAsync(Player player, bool enabled = true, object? eventNotice = null)
    {
        if (!enabled)
        {
            await player.ShowAsync<IHnmoJewelBankViewPlugIn>(v => v.ShowJewelBankAsync("""{"v":1,"enabled":false,"jewels":[],"pending":[],"bagJewels":[]}""", true)).ConfigureAwait(false);
            return;
        }

        var cfg = this.Configuration ?? new JewelBankConfiguration();
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.StateStore.Read<JewelBankState>(cfg.FileName, SectionKey) ?? new JewelBankState();
        state.BalancesByAccount.TryGetValue(login, out var balances);

        var payload = new
        {
            v = 1,
            enabled = true,
            allowWebsite = cfg.AllowWebsite,
            rules = new
            {
                withdrawZenFee = cfg.WithdrawZenFee,
                depositZenFee = cfg.DepositZenFee,
                safeZoneOnly = cfg.SafeZoneOnly,
                allowClearMasterSkills = cfg.AllowClearMasterSkills,
                clearMasterZen = cfg.ClearMasterZen,
                clearMasterCoins = cfg.ClearMasterCoins,
                clearMasterCoinType = cfg.ClearMasterCoinType.ToString(),
            },
            jewels = cfg.Jewels.Select(j => new
            {
                key = j.Key,
                nameEn = j.NameEn,
                nameVi = j.NameVi,
                group = j.Group,
                number = j.Number,
                enabled = j.Enabled,
                maxCapacity = j.MaxCapacity,
                balance = balances?.GetValueOrDefault(j.Key) ?? 0,
                boundKey = $"bound:{j.Key}",
                boundBalance = balances?.GetValueOrDefault($"bound:{j.Key}") ?? 0,
            }),
            pending = Array.Empty<object>(),
            history = Array.Empty<object>(),
            bagJewels = Array.Empty<object>(),
            master = new { freePoints = player.SelectedCharacter?.MasterLevelUpPoints ?? 0, spentPoints = 0 },
            @event = eventNotice,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoJewelBankViewPlugIn>(v => v.ShowJewelBankAsync(json, true)).ConfigureAwait(false);
    }

    public sealed class JewelBankState
    {
        public Dictionary<string, Dictionary<string, int>> BalancesByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
