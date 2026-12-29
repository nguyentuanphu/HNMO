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
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Vault;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Manages multiple DB-backed vault <see cref="ItemStorage"/> pages per account and <c>/vault</c> switching/purchasing.</summary>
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
        var active = Math.Max(0, meta?.ActivePage ?? 0);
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

    private static Item? RestoreItem(Player player, StoredVaultItem snapshot)
    {
        var full = new MarketItemSnapshot
        {
            Group = snapshot.Group,
            Number = snapshot.Number,
            DefinitionId = snapshot.DefinitionId,
            Level = snapshot.Level,
            Durability = snapshot.Durability,
            HasSkill = snapshot.HasSkill,
            SocketCount = snapshot.SocketCount,
            PetExperience = snapshot.PetExperience,
            Serial = snapshot.Serial,
            ExpiresAtUtc = snapshot.ExpiresAtUtc,
            PentagramElement = snapshot.PentagramElement,
            PentagramErrtels = snapshot.PentagramErrtels,
            Options = snapshot.Options.Select(opt => new MarketItemSnapshot.MarketItemOptionSnapshot
            {
                OptionId = opt.OptionId,
                OptionTypeId = opt.OptionTypeId == Guid.Empty ? null : opt.OptionTypeId,
                Number = opt.Number,
                Level = opt.Level,
                Index = opt.Index,
            }).ToList(),
            ItemSets = snapshot.ItemSets.Select(set => new MarketItemSnapshot.MarketItemSetSnapshot
            {
                ItemSetGroupId = set.ItemSetGroupId,
                AncientSetDiscriminator = set.AncientSetDiscriminator,
            }).ToList(),
        };

        var def = full.FindDefinition(player.GameContext);
        if (def is null)
        {
            return null;
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        full.Restore(item, def, player.PersistenceContext);
        item.ItemSlot = snapshot.ItemSlot;
        item.StorePrice = snapshot.StorePrice;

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

            if (player.SavesDisabled)
            {
                return (false, "Saves are currently disabled.");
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
            var oldStorage = account.Vault;
            var oldStorageId = oldStorage.GetId();

            var existingState = this.StateStore.Read<MultiVaultState>(cfg.FileName, SectionKey);
            var existingMeta = existingState?.Accounts.GetValueOrDefault(account.LoginName);

            // Never clamp the outgoing page to the current unlocked count (prevents overwriting another page on VIP expiry / lowered defaults).
            var currentPage = Math.Max(0, existingMeta?.ActivePage ?? 0);
            var clampedTargetPage = Math.Clamp(targetPage, 0, Math.Max(0, this.GetUnlockedCount(player) - 1));
            if (currentPage == clampedTargetPage)
            {
                return (true, $"Switched to vault page {clampedTargetPage + 1}.");
            }

            var hasTargetMapping = existingMeta is not null
                && existingMeta.StorageIds.TryGetValue(clampedTargetPage, out var existingTargetId)
                && existingTargetId != Guid.Empty;
            var targetStorageId = hasTargetMapping ? existingMeta!.StorageIds[clampedTargetPage] : Guid.Empty;

            ItemStorage? targetStorage = null;
            var createdTargetStorage = false;
            if (targetStorageId != Guid.Empty)
            {
                targetStorage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(targetStorageId).ConfigureAwait(false);
            }

            if (targetStorage is null || ReferenceEquals(targetStorage, oldStorage) || targetStorage.GetId() == oldStorageId)
            {
                targetStorage = player.PersistenceContext.CreateNew<ItemStorage>();
                targetStorageId = targetStorage.GetId();
                createdTargetStorage = true;

                // One-time read-only migration from legacy sidecar Pages when this page has never been assigned a DB ItemStorage yet.
                if (!hasTargetMapping
                    && existingMeta is not null
                    && existingMeta.Pages.TryGetValue(clampedTargetPage, out var legacyItems)
                    && legacyItems.Count > 0)
                {
                    foreach (var snap in legacyItems)
                    {
                        if (RestoreItem(player, snap) is { } migrated)
                        {
                            targetStorage.Items.Add(migrated);
                        }
                    }
                }
            }

            // Record crash-recovery metadata (IDs + UnconfirmedPages) BEFORE swapping account.Vault.
            // Never serialize item data into sidecar files; every item stays in its own DB ItemStorage row.
            try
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

                        var savePage = Math.Max(0, rec.ActivePage);
                        rec.StorageIds[savePage] = oldStorageId;
                        rec.StorageIds[clampedTargetPage] = targetStorageId;
                        rec.UnconfirmedPages.Add(savePage);
                        rec.UnconfirmedPages.Add(clampedTargetPage);
                        return state;
                    });
            }
            catch (Exception ex)
            {
                player.Logger.LogWarning(ex, "Vault page metadata write failed before switch for account {Account}; aborting without mutating DB vault.", account.LoginName);
                if (createdTargetStorage)
                {
                    await player.PersistenceContext.DeleteAsync(targetStorage).ConfigureAwait(false);
                }

                return (false, "Failed to save vault metadata.");
            }

            // Swap the active DB ItemStorage reference and commit in a single DB transaction.
            account.Vault = targetStorage;
            bool saved;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogWarning(ex, "Vault page switch DB save threw for account {Account}; rolling back active vault reference.", account.LoginName);
                saved = false;
            }

            if (!saved)
            {
                account.Vault = oldStorage;
                if (createdTargetStorage)
                {
                    await player.PersistenceContext.DeleteAsync(targetStorage).ConfigureAwait(false);
                }

                try
                {
                    this.StateStore.Update<MultiVaultState>(
                        cfg.FileName,
                        SectionKey,
                        existing =>
                        {
                            var state = existing ?? new MultiVaultState();
                            if (state.Accounts.TryGetValue(account.LoginName, out var rec))
                            {
                                rec.UnconfirmedPages.Remove(currentPage);
                                rec.UnconfirmedPages.Remove(clampedTargetPage);
                                if (createdTargetStorage && !hasTargetMapping)
                                {
                                    rec.StorageIds.Remove(clampedTargetPage);
                                }
                            }

                            return state;
                        });
                }
                catch (Exception ex)
                {
                    player.Logger.LogWarning(ex, "Failed to clear UnconfirmedPages after rolled-back vault switch for account {Account}.", account.LoginName);
                }

                if (player.Vault is not null)
                {
                    player.OpenVault();
                    await player.ShowAsync<IShowVaultPlugIn>(x => x.ShowVaultAsync()).ConfigureAwait(false);
                }

                return (false, "Failed to save vault changes.");
            }

            // Best-effort post-commit metadata finalization. The DB transaction has already committed both ItemStorage rows,
            // so a failure here can never lose or duplicate any item.
            try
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

                        var savePage = Math.Max(0, rec.ActivePage);
                        rec.StorageIds[savePage] = oldStorageId;
                        rec.StorageIds[clampedTargetPage] = targetStorageId;
                        rec.UnconfirmedPages.Remove(savePage);
                        rec.UnconfirmedPages.Remove(clampedTargetPage);
                        rec.ActivePage = clampedTargetPage;
                        return state;
                    });
            }
            catch (Exception ex)
            {
                player.Logger.LogWarning(ex, "Post-commit vault metadata update failed for account {Account}; DB storage rows remain intact.", account.LoginName);
            }

            if (player.Vault is not null)
            {
                player.OpenVault();
                await player.ShowAsync<IShowVaultPlugIn>(x => x.ShowVaultAsync()).ConfigureAwait(false);
            }

            return (true, $"Switched to vault page {clampedTargetPage + 1}.");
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

        /// <summary>Gets or sets the DB <see cref="ItemStorage"/> identifier for each 0-based vault page.</summary>
        public Dictionary<int, Guid> StorageIds { get; set; } = [];

        /// <summary>Gets or sets 0-based pages whose switch metadata was written before DB commit confirmation.</summary>
        public HashSet<int> UnconfirmedPages { get; set; } = [];

        /// <summary>Gets or sets legacy sidecar snapshots retained read-only for one-time migration and backward compatibility.</summary>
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

        public Guid? DefinitionId { get; set; }

        public byte Level { get; set; }

        public double Durability { get; set; }

        public bool HasSkill { get; set; }

        public int SocketCount { get; set; }

        public int PetExperience { get; set; }

        public Guid? Serial { get; set; }

        public int? StorePrice { get; set; }

        public DateTime? ExpiresAtUtc { get; set; }

        public byte PentagramElement { get; set; }

        public string? PentagramErrtels { get; set; }

        public bool IsBound { get; set; }

        public List<StoredVaultOption> Options { get; set; } = [];

        public List<StoredVaultItemSet> ItemSets { get; set; } = [];

        /// <summary>Gets or sets unknown or future item-level fields preserved across JSON round-trips.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }

    public sealed class StoredVaultOption
    {
        public Guid? OptionId { get; set; }

        public Guid OptionTypeId { get; set; }

        public int Number { get; set; }

        public int Level { get; set; }

        public int Index { get; set; }

        /// <summary>Gets or sets unknown or future option-level fields preserved across JSON round-trips.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }

    public sealed class StoredVaultItemSet
    {
        public Guid? ItemSetGroupId { get; set; }

        public int AncientSetDiscriminator { get; set; }

        /// <summary>Gets or sets unknown or future item-set-level fields preserved across JSON round-trips.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }
}
