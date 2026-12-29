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
using HNMO.GameLogic.Views.Inventory;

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

    /// <summary>Gets or sets an optional hook used to persist player state before writing the bank file.</summary>
    public Func<Player, bool>? SavePlayer { get; set; }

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

        if (player.HasOfferedItems)
        {
            error = "tradeOrChaosOpen";
            return false;
        }

        if (player.SavesDisabled)
        {
            error = "savesDisabled";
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

        // Persist player state BEFORE writing the bank file so a mid-crash cannot duplicate jewels.
        try
        {
            if (!this.SavePlayerBeforeStateWrite(player))
            {
                RollbackPlayer();
                error = "saveFailed";
                return false;
            }
        }
        catch
        {
            RollbackPlayer();
            throw;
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
            RollbackPlayer();
            this.TrySaveBestEffort(player);
            throw;
        }

        if (!ok)
        {
            RollbackPlayer();
            this.TrySaveBestEffort(player);
            error = "capacityExceeded";
            return false;
        }

        foreach (var (_, slot) in removedItems)
        {
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        }

        foreach (var (stackItem, _) in decrementedStacks)
        {
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(stackItem, false));
        }

        if (cfg.DepositZenFee > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        return true;

        void RollbackPlayer()
        {
            RestoreInventory();
            if (cfg.DepositZenFee > 0)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, cfg.DepositZenFee));
            }
        }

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

    /// <summary>Withdraws <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) from the account's bank into inventory.</summary>
    public bool TryWithdraw(Player player, string key, int quantity, bool bound, out string error)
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

        if (player.HasOfferedItems)
        {
            error = "tradeOrChaosOpen";
            return false;
        }

        if (player.SavesDisabled)
        {
            error = "savesDisabled";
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

        var itemDef = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == def.Group && i.Number == def.Number);
        if (itemDef is null)
        {
            error = "unknownJewel";
            return false;
        }

        var balanceKey = bound ? $"bound:{def.Key}" : def.Key;
        var currentBalance = this.GetBalance(account.LoginName, balanceKey);
        if (currentBalance < quantity)
        {
            error = "notEnoughBalance";
            return false;
        }

        var zenFee = (int)Math.Min(int.MaxValue, Math.Max(0, cfg.WithdrawZenFee));
        if (zenFee > 0 && player.Money < zenFee)
        {
            error = "notEnoughZen";
            return false;
        }

        // Check how many slots are needed before mutating bank balance.
        var maxStack = new TemporaryItem { Definition = itemDef }.IsStackable() ? Math.Max(1, (int)itemDef.Durability) : 1;
        var stacks = new List<Item>();
        var remaining = quantity;
        while (remaining > 0)
        {
            var chunk = Math.Min(remaining, maxStack);
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = itemDef;
            item.Durability = chunk;
            if (bound)
            {
                item.EnsureSerial();
                player.GameContext.Restrictions.Bind(item);
            }

            if (inventory.CheckInvSpace(item) is not { } slot)
            {
                foreach (var created in stacks)
                {
                    inventory.TryRemoveItem(created);
                    this.DeleteItemBestEffort(player, created);
                }

                this.DeleteItemBestEffort(player, item);
                error = "noSpace";
                return false;
            }

            item.ItemSlot = slot;
            if (!inventory.TryAddItem(slot, item))
            {
                foreach (var created in stacks)
                {
                    inventory.TryRemoveItem(created);
                    this.DeleteItemBestEffort(player, created);
                }

                this.DeleteItemBestEffort(player, item);
                error = "noSpace";
                return false;
            }

            stacks.Add(item);
            remaining -= chunk;
        }

        // Deduct bank balance FIRST so a failed balance check never creates free jewels.
        var deducted = false;
        this.StateStore.Update<JewelBankState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new JewelBankState();
                if (!state.BalancesByAccount.TryGetValue(account.LoginName, out var balances))
                {
                    return state;
                }

                var current = balances.GetValueOrDefault(balanceKey);
                if (current < quantity)
                {
                    return state;
                }

                balances[balanceKey] = current - quantity;
                deducted = true;
                return state;
            });

        if (!deducted)
        {
            RollbackInventory();
            error = "notEnoughBalance";
            return false;
        }

        if (zenFee > 0 && !player.TryRemoveMoney(zenFee))
        {
            RollbackInventory();
            RefundBank();
            error = "notEnoughZen";
            return false;
        }

        try
        {
            if (!this.SavePlayerBeforeStateWrite(player))
            {
                RollbackInventory();
                if (zenFee > 0)
                {
                    player.TryAddMoney(zenFee);
                }

                RefundBank();
                error = "saveFailed";
                return false;
            }
        }
        catch
        {
            RollbackInventory();
            if (zenFee > 0)
            {
                player.TryAddMoney(zenFee);
            }

            RefundBank();
            throw;
        }

        foreach (var created in stacks)
        {
            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(created));
            ItemExpirySender.QueueItemExpiry(player, created);
        }

        if (zenFee > 0)
        {
            player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        }

        return true;

        void RollbackInventory()
        {
            foreach (var created in stacks)
            {
                inventory.TryRemoveItem(created);
                this.DeleteItemBestEffort(player, created);
            }
        }

        void RefundBank()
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

                    balances[balanceKey] = balances.GetValueOrDefault(balanceKey) + quantity;
                    return state;
                });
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

    private bool SavePlayerBeforeStateWrite(Player player)
    {
        if (player.SavesDisabled)
        {
            return false;
        }

        if (this.SavePlayer is { } customSave)
        {
            return customSave(player);
        }

        var saveTask = player.SaveProgressAsync();
#pragma warning disable VSTHRD002 // Synchronous JewelBank operations must persist player (including SharedCoins/2PC) before writing state store.
        if (saveTask.IsCompletedSuccessfully)
        {
            return saveTask.Result;
        }

        return Task.Run(async () => await saveTask.ConfigureAwait(false)).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
    }

    private void DeleteItemBestEffort(Player player, Item item)
    {
        try
        {
            var deleteTask = player.PersistenceContext.DeleteAsync(item);
#pragma warning disable VSTHRD002 // Best-effort cleanup inside synchronous withdraw rollback.
            if (!deleteTask.IsCompletedSuccessfully)
            {
                Task.Run(async () => await deleteTask.ConfigureAwait(false)).GetAwaiter().GetResult();
            }
#pragma warning restore VSTHRD002
        }
#pragma warning disable CA1031 // Rollback error must not mask the original withdraw result.
        catch
#pragma warning restore CA1031
        {
        }
    }

    private void TrySaveBestEffort(Player player)
    {
        try
        {
            _ = this.SavePlayerBeforeStateWrite(player);
        }
#pragma warning disable CA1031 // Original state store failure or refusal takes precedence.
        catch
#pragma warning restore CA1031
        {
        }
    }

    public sealed class JewelBankState
    {
        public Dictionary<string, Dictionary<string, int>> BalancesByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
