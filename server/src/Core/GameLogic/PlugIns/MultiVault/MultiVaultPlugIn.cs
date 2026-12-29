// <copyright file="MultiVaultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MultiVault;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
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

    /// <summary>Parameterized SQL query loading a 1.0.9 <c>multiVault.account</c> payload from <c>hnmo.player_feature_state</c>.</summary>
    public const string SelectAccountMetaSql =
        "SELECT scope_id, payload_json::text FROM hnmo.player_feature_state WHERE feature = @feature AND LOWER(scope_id) = LOWER(@scopeId)";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly HashSet<string> RecognizedMetaKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "activePage",
        "activeVaultIndex",
        "purchasedExtraVaults",
        "extraVaults",
        "pendingPurchases",
        "completedPendingPurchases",
        "storageIds",
        "unconfirmedPages",
        "pages",
    };

    /// <inheritdoc />
    public MultiVaultConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Gets or sets an optional loader returning the raw JSON payload for <see cref="SectionKey"/> from <c>hnmo.player_feature_state</c>.</summary>
    public Func<string, string?>? FeatureStatePayloadLoader { get; set; }

    /// <summary>Gets or sets an optional tri-state receipt verifier for carried-over 1.0.9 <c>pendingPurchases</c> (<c>true</c> = paid, <c>false</c> = unpaid, <c>null</c> = indeterminate/unavailable).</summary>
    public Func<Player, string, ValueTask<bool?>>? ReceiptExistsChecker { get; set; }

    /// <summary>Builds the expected <c>CashShopCoinGrant.Reference</c> key (<c>hnmo-extra-vault:{login}:{operation}</c>) for a pending purchase entry.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="pendingEntry">The raw JSON entry from <c>pendingPurchases</c>.</param>
    /// <returns>The receipt reference string, or <c>null</c> if no operation identifier can be extracted.</returns>
    public static string? BuildExtraVaultReceiptReference(string loginName, JsonElement pendingEntry)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        string? operation = null;
        if (pendingEntry.ValueKind == JsonValueKind.String)
        {
            operation = pendingEntry.GetString()?.Trim();
        }
        else if (pendingEntry.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in new[] { "reference", "receiptRef", "grantRef", "operation", "operationId", "id" })
            {
                if (TryGetPropertyIgnoreCase(pendingEntry, field, out var prop)
                    && prop.ValueKind == JsonValueKind.String
                    && prop.GetString()?.Trim() is { Length: > 0 } val)
                {
                    operation = val;
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(operation))
        {
            return null;
        }

        return operation.StartsWith("hnmo-extra-vault:", StringComparison.OrdinalIgnoreCase)
            ? operation
            : $"hnmo-extra-vault:{loginName}:{operation}";
    }

    /// <summary>Finds the active <see cref="MultiVaultPlugIn"/> on <paramref name="context"/>.</summary>
    public static MultiVaultPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<MultiVaultPlugIn>();

    /// <summary>Resolves the active 0-based page by matching <paramref name="activeVault"/>'s ID in <see cref="AccountVaultMeta.StorageIds"/> before falling back to <see cref="AccountVaultMeta.ActivePage"/>.</summary>
    /// <param name="meta">The account metadata, if present.</param>
    /// <param name="activeVault">The currently attached <see cref="ItemStorage"/>, if any.</param>
    /// <returns>The resolved non-negative 0-based page index.</returns>
    public static int ResolveActivePage(AccountVaultMeta? meta, ItemStorage? activeVault)
    {
        if (meta is not null && activeVault is not null)
        {
            var activeId = activeVault.GetId();
            if (activeId != Guid.Empty)
            {
                foreach (var (page, storageId) in meta.StorageIds)
                {
                    if (storageId == activeId)
                    {
                        return Math.Max(0, page);
                    }
                }
            }
        }

        return Math.Max(0, meta?.ActivePage ?? 0);
    }

    /// <summary>Parses a 1.0.9 <c>multiVault.account</c> feature-state payload (supporting both <c>ActiveVaultIndex</c>/<c>ActivePage</c> and dict/array <c>StorageIds</c> while preserving unknown JSON fields).</summary>
    /// <param name="payloadJson">The raw JSON object text.</param>
    /// <returns>The normalized metadata, or <c>null</c> if invalid.</returns>
    public static AccountVaultMeta? ParseFeatureStateAccount(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var target = doc.RootElement;
            if (!HasAnyMetaField(target))
            {
                foreach (var wrapper in new[] { "payload", "data", "account" })
                {
                    if (TryGetPropertyIgnoreCase(target, wrapper, out var nested) && nested.ValueKind == JsonValueKind.Object && HasAnyMetaField(nested))
                    {
                        target = nested;
                        break;
                    }
                }
            }

            var meta = new AccountVaultMeta();
            if (TryGetPropertyIgnoreCase(target, "activeVaultIndex", out var avi) && avi.TryGetInt32(out var activeVaultIndex))
            {
                meta.ActivePage = Math.Max(0, activeVaultIndex);
            }
            else if (TryGetPropertyIgnoreCase(target, "activePage", out var ap) && ap.TryGetInt32(out var activePage))
            {
                meta.ActivePage = Math.Max(0, activePage);
            }

            if (TryGetPropertyIgnoreCase(target, "purchasedExtraVaults", out var pev) && pev.TryGetInt32(out var purchased))
            {
                meta.PurchasedExtraVaults = Math.Max(0, purchased);
            }
            else if (TryGetPropertyIgnoreCase(target, "extraVaults", out var ev) && ev.TryGetInt32(out var extra))
            {
                meta.PurchasedExtraVaults = Math.Max(0, extra);
            }

            if (TryGetPropertyIgnoreCase(target, "pendingPurchases", out var pendingElem))
            {
                if (pendingElem.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in pendingElem.EnumerateArray())
                    {
                        meta.PendingPurchases.Add(item.Clone());
                    }
                }
                else if (pendingElem.ValueKind == JsonValueKind.Number && pendingElem.TryGetInt32(out var pendingCount) && pendingCount > 0)
                {
                    for (var i = 0; i < pendingCount; i++)
                    {
                        meta.PendingPurchases.Add(JsonSerializer.SerializeToElement($"pending:{i}"));
                    }
                }
            }

            if (TryGetPropertyIgnoreCase(target, "completedPendingPurchases", out var completedElem) && completedElem.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in completedElem.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } key)
                    {
                        meta.CompletedPendingPurchases.Add(key);
                    }
                }
            }

            if (TryGetPropertyIgnoreCase(target, "storageIds", out var sids))
            {
                if (sids.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in sids.EnumerateObject())
                    {
                        if (int.TryParse(prop.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var page)
                            && page >= 0
                            && prop.Value.ValueKind == JsonValueKind.String
                            && Guid.TryParse(prop.Value.GetString(), out var id)
                            && id != Guid.Empty)
                        {
                            meta.StorageIds[page] = id;
                        }
                    }
                }
                else if (sids.ValueKind == JsonValueKind.Array)
                {
                    var index = 0;
                    foreach (var elem in sids.EnumerateArray())
                    {
                        if (elem.ValueKind == JsonValueKind.String
                            && Guid.TryParse(elem.GetString(), out var id)
                            && id != Guid.Empty)
                        {
                            meta.StorageIds[index] = id;
                        }

                        index++;
                    }
                }
            }

            if (TryGetPropertyIgnoreCase(target, "unconfirmedPages", out var unconf) && unconf.ValueKind == JsonValueKind.Array)
            {
                foreach (var elem in unconf.EnumerateArray())
                {
                    if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var page) && page >= 0)
                    {
                        meta.UnconfirmedPages.Add(page);
                    }
                    else if (elem.ValueKind == JsonValueKind.String
                        && int.TryParse(elem.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPage)
                        && parsedPage >= 0)
                    {
                        meta.UnconfirmedPages.Add(parsedPage);
                    }
                }
            }

            if (TryGetPropertyIgnoreCase(target, "pages", out var pages) && pages.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in pages.EnumerateObject())
                {
                    if (int.TryParse(prop.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var page)
                        && page >= 0
                        && prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        var items = JsonSerializer.Deserialize<List<StoredVaultItem>>(prop.Value.GetRawText(), JsonOptions);
                        if (items is not null)
                        {
                            meta.Pages[page] = items;
                        }
                    }
                }
            }

            foreach (var prop in target.EnumerateObject())
            {
                if (!RecognizedMetaKeys.Contains(prop.Name))
                {
                    meta.ExtensionData ??= [];
                    meta.ExtensionData[prop.Name] = prop.Value.Clone();
                }
            }

            return meta;
        }
        catch (JsonException)
        {
            return null;
        }
    }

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
            var rec = this.LoadEffectiveMeta(cfg, account.LoginName);
            if (rec is not null)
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
            var isVip = (player.Attributes?[Stats.IsVip] ?? 0) > 0;
            var maxExtra = Math.Max(0, cfg.MaxVaultsPerAccount - cfg.DefaultVaultCount - (isVip ? cfg.VipExtraVaults : 0));
            var existingMeta = this.LoadEffectiveMeta(cfg, account.LoginName);
            if (existingMeta is { PendingPurchases.Count: > 0 })
            {
                var checks = new List<(JsonElement Entry, string Key, bool? Verified)>(existingMeta.PendingPurchases.Count);
                foreach (var pending in existingMeta.PendingPurchases)
                {
                    var key = GetPendingPurchaseKey(pending);
                    var verified = await this.CheckPendingPurchaseReceiptAsync(player, account, pending).ConfigureAwait(false);
                    checks.Add((pending, key, verified));
                }

                var applied = 0;
                var dropped = 0;
                var keptIndeterminate = 0;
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

                        MergeFeatureMetaInto(rec, existingMeta);
                        var retained = new List<JsonElement>();
                        foreach (var (entry, key, verified) in checks)
                        {
                            if (verified is null)
                            {
                                retained.Add(entry.Clone());
                                keptIndeterminate++;
                            }
                            else if (verified.Value)
                            {
                                if (rec.CompletedPendingPurchases.Add(key) && rec.PurchasedExtraVaults < maxExtra)
                                {
                                    rec.PurchasedExtraVaults++;
                                    applied++;
                                }
                            }
                            else
                            {
                                rec.CompletedPendingPurchases.Add(key);
                                dropped++;
                            }
                        }

                        rec.PendingPurchases.Clear();
                        rec.PendingPurchases.AddRange(retained);
                        return state;
                    });
                if (applied > 0)
                {
                    success = true;
                    message = "Completed pending vault purchase.";
                }
                else if (keptIndeterminate > 0)
                {
                    success = false;
                    message = "Pending vault purchase could not be verified yet. Please try again later.";
                }
                else if (dropped > 0)
                {
                    success = false;
                    message = "Removed unpaid pending vault purchase.";
                }
                else
                {
                    success = false;
                    message = "Maximum vaults already unlocked.";
                }
            }
            else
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

                                if (existingMeta is not null)
                                {
                                    MergeFeatureMetaInto(rec, existingMeta);
                                }

                                rec.PurchasedExtraVaults++;
                                return state;
                            });
                        message = "Unlocked an extra vault page.";
                    }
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

        var meta = this.LoadEffectiveMeta(cfg, account.LoginName);
        var active = ResolveActivePage(meta, account.Vault);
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

    private static bool HasAnyMetaField(JsonElement obj)
        => RecognizedMetaKeys.Any(k => TryGetPropertyIgnoreCase(obj, k, out _));

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string GetPendingPurchaseKey(JsonElement element) => element.GetRawText();

    private static bool MergeFeatureMetaInto(AccountVaultMeta target, AccountVaultMeta imported)
    {
        var changed = false;
        if (target.ActivePage == 0 && imported.ActivePage > 0 && target.StorageIds.Count == 0)
        {
            target.ActivePage = imported.ActivePage;
            changed = true;
        }

        if (target.PurchasedExtraVaults == 0 && imported.PurchasedExtraVaults > 0)
        {
            target.PurchasedExtraVaults = imported.PurchasedExtraVaults;
            changed = true;
        }

        foreach (var done in imported.CompletedPendingPurchases)
        {
            if (target.CompletedPendingPurchases.Add(done))
            {
                changed = true;
            }
        }

        foreach (var pending in imported.PendingPurchases)
        {
            var key = GetPendingPurchaseKey(pending);
            if (!target.CompletedPendingPurchases.Contains(key)
                && !target.PendingPurchases.Any(existing => string.Equals(GetPendingPurchaseKey(existing), key, StringComparison.Ordinal)))
            {
                target.PendingPurchases.Add(pending.Clone());
                changed = true;
            }
        }

        foreach (var (page, storageId) in imported.StorageIds)
        {
            if (storageId != Guid.Empty && !target.StorageIds.ContainsKey(page))
            {
                target.StorageIds[page] = storageId;
                changed = true;
            }
        }

        foreach (var page in imported.UnconfirmedPages)
        {
            if (target.UnconfirmedPages.Add(page))
            {
                changed = true;
            }
        }

        foreach (var (page, items) in imported.Pages)
        {
            if (!target.Pages.ContainsKey(page) && !target.StorageIds.ContainsKey(page))
            {
                target.Pages[page] = [.. items];
                changed = true;
            }
        }

        if (imported.ExtensionData is { Count: > 0 })
        {
            foreach (var (key, value) in imported.ExtensionData)
            {
                target.ExtensionData ??= [];
                if (!target.ExtensionData.ContainsKey(key))
                {
                    target.ExtensionData[key] = value.Clone();
                    changed = true;
                }
            }
        }

        return changed;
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

    private async ValueTask<bool?> CheckPendingPurchaseReceiptAsync(Player player, Account account, JsonElement pending)
    {
        var receiptRef = BuildExtraVaultReceiptReference(account.LoginName, pending);
        if (string.IsNullOrWhiteSpace(receiptRef))
        {
            return false;
        }

        try
        {
            if (this.ReceiptExistsChecker is { } custom)
            {
                return await custom(player, receiptRef).ConfigureAwait(false);
            }

            var accountId = account.GetAccountId();
            if (accountId == Guid.Empty)
            {
                return null;
            }

            return await HnmoRewardHelper.HasCoinGrantReferenceAsync(player, accountId, receiptRef).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Indeterminate receipt lookup must retain the pending entry rather than dropping a paid purchase.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogWarning(ex, "Could not verify extra vault receipt {ReceiptRef} for account {Account}; keeping pending entry.", receiptRef, account.LoginName);
            return null;
        }
    }

    private AccountVaultMeta? LoadEffectiveMeta(MultiVaultConfiguration cfg, string loginName)
    {
        var local = this.StateStore.Read<MultiVaultState>(cfg.FileName, SectionKey)?.Accounts.GetValueOrDefault(loginName);
        if (this.FeatureStatePayloadLoader is not { } loader || string.IsNullOrWhiteSpace(loginName))
        {
            return local;
        }

        var raw = loader(loginName);
        if (ParseFeatureStateAccount(raw) is not { } imported)
        {
            return local;
        }

        if (local is null)
        {
            return imported;
        }

        var merged = JsonSerializer.Deserialize<AccountVaultMeta>(JsonSerializer.Serialize(local))!;
        MergeFeatureMetaInto(merged, imported);
        return merged;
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

            var existingMeta = this.LoadEffectiveMeta(cfg, account.LoginName);

            // Always determine the active page by matching account.Vault.Id inside StorageIds first
            // (prevents overwriting/orphaning pages when a post-commit metadata write failed).
            var currentPage = ResolveActivePage(existingMeta, oldStorage);
            var clampedTargetPage = Math.Clamp(targetPage, 0, Math.Max(0, this.GetUnlockedCount(player) - 1));
            if (currentPage == clampedTargetPage)
            {
                return (true, $"Switched to vault page {clampedTargetPage + 1}.");
            }

            var hasTargetMapping = existingMeta is not null
                && existingMeta.StorageIds.TryGetValue(clampedTargetPage, out var existingTargetId)
                && existingTargetId != Guid.Empty;
            var targetStorageId = hasTargetMapping ? existingMeta!.StorageIds[clampedTargetPage] : Guid.Empty;
            var targetIsUnconfirmed = existingMeta?.UnconfirmedPages.Contains(clampedTargetPage) ?? false;

            ItemStorage? targetStorage = null;
            var createdTargetStorage = false;
            if (targetStorageId != Guid.Empty)
            {
                try
                {
                    targetStorage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(targetStorageId).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    player.Logger.LogWarning(ex, "Failed to read vault page {Page} storage {StorageId} for account {Account}.", clampedTargetPage + 1, targetStorageId, account.LoginName);
                    return (false, $"Vault page {clampedTargetPage + 1} could not be loaded.");
                }

                // Refuse to silently replace an unreadable confirmed page with a new empty ItemStorage.
                if (targetStorage is null && !targetIsUnconfirmed)
                {
                    player.Logger.LogWarning("Vault page {Page} storage {StorageId} for account {Account} is missing and confirmed; refusing switch.", clampedTargetPage + 1, targetStorageId, account.LoginName);
                    return (false, $"Vault page {clampedTargetPage + 1} could not be loaded.");
                }

                if ((ReferenceEquals(targetStorage, oldStorage) || targetStorage?.GetId() == oldStorageId) && !targetIsUnconfirmed)
                {
                    player.Logger.LogWarning("Vault page {Page} storage {StorageId} for account {Account} collides with active storage; refusing switch.", clampedTargetPage + 1, targetStorageId, account.LoginName);
                    return (false, $"Vault page {clampedTargetPage + 1} could not be loaded.");
                }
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

                        if (existingMeta is not null)
                        {
                            MergeFeatureMetaInto(rec, existingMeta);
                        }

                        rec.StorageIds[currentPage] = oldStorageId;
                        rec.StorageIds[clampedTargetPage] = targetStorageId;
                        rec.UnconfirmedPages.Add(currentPage);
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

                        rec.StorageIds[currentPage] = oldStorageId;
                        rec.StorageIds[clampedTargetPage] = targetStorageId;
                        rec.UnconfirmedPages.Remove(currentPage);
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

        /// <summary>Gets or sets pending extra-vault purchases carried over from 1.0.9 feature state.</summary>
        public List<JsonElement> PendingPurchases { get; set; } = [];

        /// <summary>Gets or sets keys of carried-over 1.0.9 pending purchases already applied so read-only rows are not re-imported.</summary>
        public HashSet<string> CompletedPendingPurchases { get; set; } = new(StringComparer.Ordinal);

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
