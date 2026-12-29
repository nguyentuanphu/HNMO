// <copyright file="MultiVaultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MultiVault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Vault;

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
                var (switched, switchMessage) = await this.SwitchPageAsync(player, cfg, pageOneBased - 1).ConfigureAwait(false);
                success = switched;
                message = switchMessage;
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

    private static StoredVaultItem SnapshotItem(Player player, Item item)
    {
        var snapshot = new StoredVaultItem
        {
            ItemSlot = item.ItemSlot,
            Group = item.Definition?.Group ?? 0,
            Number = item.Definition?.Number ?? 0,
            Level = item.Level,
            Durability = item.Durability,
            HasSkill = item.HasSkill,
            SocketCount = item.SocketCount,
            StorePrice = item.StorePrice,
            ExpiresAtUtc = item.ExpiresAtUtc,
            IsBound = player.GameContext.Restrictions.IsBound(item),
        };

        foreach (var link in item.ItemOptions)
        {
            if (link.ItemOption is { } opt)
            {
                snapshot.Options.Add(new StoredVaultOption
                {
                    OptionTypeId = opt.OptionType?.Id ?? Guid.Empty,
                    Number = opt.Number,
                    Level = link.Level,
                    Index = link.Index,
                });
            }
        }

        return snapshot;
    }

    private static Item? RestoreItem(Player player, StoredVaultItem snapshot)
    {
        var def = player.GameContext.Configuration.Items
            .FirstOrDefault(x => x.Group == snapshot.Group && x.Number == snapshot.Number);
        if (def is null)
        {
            return null;
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.ItemSlot = snapshot.ItemSlot;
        item.Level = snapshot.Level;
        item.Durability = snapshot.Durability;
        item.HasSkill = snapshot.HasSkill;
        item.SocketCount = snapshot.SocketCount;
        item.StorePrice = snapshot.StorePrice;
        item.ExpiresAtUtc = snapshot.ExpiresAtUtc;

        var possibleOptions = def.PossibleItemOptions.SelectMany(x => x.PossibleOptions).ToList();
        foreach (var optSnap in snapshot.Options)
        {
            var option = possibleOptions.FirstOrDefault(x => x.Number == optSnap.Number && (optSnap.OptionTypeId == Guid.Empty || x.OptionType?.Id == optSnap.OptionTypeId));
            if (option is not null)
            {
                var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
                link.ItemOption = option;
                link.Level = optSnap.Level;
                link.Index = optSnap.Index;
                item.ItemOptions.Add(link);
            }
        }

        if (snapshot.IsBound)
        {
            GiftItemRegistry.Instance.Bind(item);
        }

        return item;
    }

    private async ValueTask<(bool Success, string Message)> SwitchPageAsync(Player player, MultiVaultConfiguration cfg, int targetPage)
    {
        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.Account is not { } account)
            {
                return (false, "Account not loaded.");
            }

            if (player.IsVaultLocked)
            {
                return (false, PlayerMessage.TheVaultIsLocked);
            }

            if (player.HasOfferedItems)
            {
                return (false, "Close trade or crafting before switching vault pages.");
            }

            account.Vault ??= player.PersistenceContext.CreateNew<ItemStorage>();
            var existingMeta = this.StateStore.Read<MultiVaultState>(cfg.FileName, SectionKey)?.Accounts.GetValueOrDefault(account.LoginName);
            var currentPage = Math.Clamp(existingMeta?.ActivePage ?? 0, 0, Math.Max(0, this.GetUnlockedCount(player) - 1));
            if (currentPage == targetPage)
            {
                return (true, $"Switched to vault page {targetPage + 1}.");
            }

            var outgoing = account.Vault.Items.Select(item => SnapshotItem(player, item)).ToList();
            List<StoredVaultItem> incoming = [];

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

                    rec.Pages[currentPage] = outgoing;
                    incoming = rec.Pages.TryGetValue(targetPage, out var stored) ? [.. stored] : [];
                    rec.Pages.Remove(targetPage);
                    rec.ActivePage = targetPage;
                    return state;
                });

            var oldItems = account.Vault.Items.ToList();
            account.Vault.Items.Clear();
            foreach (var oldItem in oldItems)
            {
                await player.PersistenceContext.DeleteAsync(oldItem).ConfigureAwait(false);
            }

            foreach (var snap in incoming)
            {
                if (RestoreItem(player, snap) is { } restored)
                {
                    account.Vault.Items.Add(restored);
                }
            }

            if (player.Vault is not null)
            {
                player.OpenVault();
                await player.ShowAsync<IShowVaultPlugIn>(x => x.ShowVaultAsync()).ConfigureAwait(false);
            }

            await player.SaveProgressAsync().ConfigureAwait(false);
            return (true, $"Switched to vault page {targetPage + 1}.");
        }).ConfigureAwait(false);
    }

    public sealed class MultiVaultState
    {
        public Dictionary<string, AccountVaultMeta> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets unknown or future top-level fields preserved across JSON round-trips.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }

    public sealed class AccountVaultMeta
    {
        public int ActivePage { get; set; }

        public int PurchasedExtraVaults { get; set; }

        public Dictionary<int, List<StoredVaultItem>> Pages { get; set; } = [];

        /// <summary>Gets or sets unknown or future account-level fields preserved across JSON round-trips.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }

    public sealed class StoredVaultItem
    {
        public byte ItemSlot { get; set; }

        public byte Group { get; set; }

        public short Number { get; set; }

        public byte Level { get; set; }

        public double Durability { get; set; }

        public bool HasSkill { get; set; }

        public int SocketCount { get; set; }

        public int? StorePrice { get; set; }

        public DateTime? ExpiresAtUtc { get; set; }

        public bool IsBound { get; set; }

        public List<StoredVaultOption> Options { get; set; } = [];

        /// <summary>Gets or sets unknown or future item-level fields preserved across JSON round-trips.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }

    public sealed class StoredVaultOption
    {
        public Guid OptionTypeId { get; set; }

        public int Number { get; set; }

        public int Level { get; set; }

        public int Index { get; set; }

        /// <summary>Gets or sets unknown or future option-level fields preserved across JSON round-trips.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }
}
