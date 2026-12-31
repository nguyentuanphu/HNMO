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

    /// <summary>Deposits <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) into the account's bank asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> DepositAsync(Player player, string key, int quantity, bool bound)
    {
        var result = new BankOpResult();
        await this.DepositCoreAsync(player, key, quantity, bound, result, requireSync: false).ConfigureAwait(false);
        var ok = result.Success;
        return (ok, result.Error);
    }

    /// <summary>Deposits <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) into the account's bank.</summary>
    public bool TryDeposit(Player player, string key, int quantity, bool bound, out string error)
    {
        var result = new BankOpResult();
        var task = this.DepositCoreAsync(player, key, quantity, bound, result, requireSync: true);
        if (!task.IsCompletedSuccessfully)
        {
            ThrowIfFaulted(task);
            error = "asyncOperationRequired";
            return false;
        }

        error = result.Error;
        return result.Success;
    }

    /// <summary>Withdraws <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) from the account's bank into inventory asynchronously.</summary>
    public async ValueTask<(bool Success, string Error)> WithdrawAsync(Player player, string key, int quantity, bool bound)
    {
        var result = new BankOpResult();
        await this.WithdrawCoreAsync(player, key, quantity, bound, result, requireSync: false).ConfigureAwait(false);
        var ok = result.Success;
        return (ok, result.Error);
    }

    /// <summary>Withdraws <paramref name="quantity"/> of <paramref name="key"/> (optionally bound) from the account's bank into inventory.</summary>
    public bool TryWithdraw(Player player, string key, int quantity, bool bound, out string error)
    {
        var result = new BankOpResult();
        var task = this.WithdrawCoreAsync(player, key, quantity, bound, result, requireSync: true);
        if (!task.IsCompletedSuccessfully)
        {
            ThrowIfFaulted(task);
            error = "asyncOperationRequired";
            return false;
        }

        error = result.Error;
        return result.Success;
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

    private static void ThrowIfFaulted(ValueTask task)
    {
        if (task.IsFaulted && task.AsTask().Exception is { } ex)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException ?? ex);
        }
    }

    private async ValueTask DepositCoreAsync(Player player, string key, int quantity, bool bound, BankOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new JewelBankConfiguration();
        if (player.Account is not { } account || quantity <= 0)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (player.HasOfferedItems)
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        if (player.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        var def = cfg.Jewels.FirstOrDefault(j => j.Enabled && string.Equals(j.Key, key, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            result.Error = "unknownJewel";
            result.Success = false;
            return;
        }

        if (player.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return;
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
            result.Error = "notEnoughJewels";
            result.Success = false;
            return;
        }

        var balanceKey = bound ? $"bound:{def.Key}" : def.Key;
        var currentState = this.StateStore.Read<JewelBankState>(cfg.FileName, SectionKey);
        var currentBalance = currentState is not null
            && currentState.BalancesByAccount.TryGetValue(account.LoginName, out var existingBalances)
            ? existingBalances.GetValueOrDefault(balanceKey)
            : 0;
        if ((long)currentBalance + quantity > def.MaxCapacity)
        {
            result.Error = "capacityExceeded";
            result.Success = false;
            return;
        }

        if (cfg.DepositZenFee > 0 && !player.TryRemoveMoney((int)Math.Min(int.MaxValue, cfg.DepositZenFee)))
        {
            result.Error = "notEnoughZen";
            result.Success = false;
            return;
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

            result.Error = "notEnoughJewels";
            result.Success = false;
            return;
        }

        // Persist player state BEFORE writing the bank file so a mid-crash cannot duplicate jewels.
        try
        {
            if (!await this.SavePlayerBeforeStateWriteAsync(player, requireSync).ConfigureAwait(false))
            {
                RollbackPlayer();
                result.Error = "saveFailed";
                result.Success = false;
                return;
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
            await this.TrySaveBestEffortAsync(player, requireSync).ConfigureAwait(false);
            throw;
        }

        if (!ok)
        {
            RollbackPlayer();
            await this.TrySaveBestEffortAsync(player, requireSync).ConfigureAwait(false);
            result.Error = "capacityExceeded";
            result.Success = false;
            return;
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

        result.Success = true;
        return;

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

    private async ValueTask WithdrawCoreAsync(Player player, string key, int quantity, bool bound, BankOpResult result, bool requireSync)
    {
        result.Error = string.Empty;
        var cfg = this.Configuration ?? new JewelBankConfiguration();
        if (player.Account is not { } account || quantity <= 0)
        {
            result.Error = "invalid";
            result.Success = false;
            return;
        }

        if (cfg.SafeZoneOnly && !player.IsInSafezone)
        {
            result.Error = "safeZoneOnly";
            result.Success = false;
            return;
        }

        if (player.HasOfferedItems)
        {
            result.Error = "tradeOrChaosOpen";
            result.Success = false;
            return;
        }

        if (player.SavesDisabled)
        {
            result.Error = "savesDisabled";
            result.Success = false;
            return;
        }

        var def = cfg.Jewels.FirstOrDefault(j => j.Enabled && string.Equals(j.Key, key, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            result.Error = "unknownJewel";
            result.Success = false;
            return;
        }

        if (player.Inventory is not Storage inventory)
        {
            result.Error = "noInventory";
            result.Success = false;
            return;
        }

        var itemDef = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == def.Group && i.Number == def.Number);
        if (itemDef is null)
        {
            result.Error = "unknownJewel";
            result.Success = false;
            return;
        }

        var balanceKey = bound ? $"bound:{def.Key}" : def.Key;
        var currentBalance = this.GetBalance(account.LoginName, balanceKey);
        if (currentBalance < quantity)
        {
            result.Error = "notEnoughBalance";
            result.Success = false;
            return;
        }

        var zenFee = (int)Math.Min(int.MaxValue, Math.Max(0, cfg.WithdrawZenFee));
        if (zenFee > 0 && player.Money < zenFee)
        {
            result.Error = "notEnoughZen";
            result.Success = false;
            return;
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
                    await this.DeleteItemBestEffortAsync(player, created, requireSync).ConfigureAwait(false);
                }

                await this.DeleteItemBestEffortAsync(player, item, requireSync).ConfigureAwait(false);
                result.Error = "noSpace";
                result.Success = false;
                return;
            }

            item.ItemSlot = slot;
            if (!inventory.TryAddItem(slot, item))
            {
                foreach (var created in stacks)
                {
                    inventory.TryRemoveItem(created);
                    await this.DeleteItemBestEffortAsync(player, created, requireSync).ConfigureAwait(false);
                }

                await this.DeleteItemBestEffortAsync(player, item, requireSync).ConfigureAwait(false);
                result.Error = "noSpace";
                result.Success = false;
                return;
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
            await RollbackInventoryAsync().ConfigureAwait(false);
            result.Error = "notEnoughBalance";
            result.Success = false;
            return;
        }

        if (zenFee > 0 && !player.TryRemoveMoney(zenFee))
        {
            await RollbackInventoryAsync().ConfigureAwait(false);
            RefundBank();
            result.Error = "notEnoughZen";
            result.Success = false;
            return;
        }

        try
        {
            if (!await this.SavePlayerBeforeStateWriteAsync(player, requireSync).ConfigureAwait(false))
            {
                await RollbackInventoryAsync().ConfigureAwait(false);
                if (zenFee > 0)
                {
                    player.TryAddMoney(zenFee);
                }

                RefundBank();
                result.Error = "saveFailed";
                result.Success = false;
                return;
            }
        }
        catch
        {
            await RollbackInventoryAsync().ConfigureAwait(false);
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

        result.Success = true;
        return;

        async ValueTask RollbackInventoryAsync()
        {
            foreach (var created in stacks)
            {
                inventory.TryRemoveItem(created);
                await this.DeleteItemBestEffortAsync(player, created, requireSync).ConfigureAwait(false);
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

    private async ValueTask<bool> SavePlayerBeforeStateWriteAsync(Player player, bool requireSync = false)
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
        if (requireSync && !saveTask.IsCompletedSuccessfully)
        {
            throw new InvalidOperationException("Asynchronous persistence requires using the *Async method overload.");
        }

        return await saveTask.ConfigureAwait(false);
    }

    private async ValueTask DeleteItemBestEffortAsync(Player player, Item item, bool requireSync = false)
    {
        try
        {
            var deleteTask = player.PersistenceContext.DeleteAsync(item);
            if (!deleteTask.IsCompletedSuccessfully && !requireSync)
            {
                await deleteTask.ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031 // Rollback error must not mask the original withdraw result.
        catch
#pragma warning restore CA1031
        {
        }
    }

    private async ValueTask TrySaveBestEffortAsync(Player player, bool requireSync = false)
    {
        try
        {
            _ = await this.SavePlayerBeforeStateWriteAsync(player, requireSync).ConfigureAwait(false);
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

    private sealed class BankOpResult
    {
        public bool Success { get; set; }

        public string Error { get; set; } = string.Empty;
    }
}
