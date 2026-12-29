// <copyright file="ItemStacksPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Allows larger item stacks (up to 255) for free kinds and per-account unlocked kinds, plus stack splitting.</summary>
[Guid("c7e43a18-5b92-4d06-8f1a-3e7d9b2c6a54")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemStacksPlugIn_Name), Description = nameof(PlugInResources.ItemStacksPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ItemStacksPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ItemStacksConfiguration>, ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "itemStacks";

    /// <inheritdoc />
    public ItemStacksConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the state store adapter.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ItemStacksConfiguration();

    /// <summary>Gets the effective stack limit for <paramref name="account"/> and <paramref name="item"/>, or <c>null</c> when inactive, disabled, or locked.</summary>
    /// <param name="account">The owning account, if any.</param>
    /// <param name="item">The item.</param>
    /// <returns>The effective stack limit, or <c>null</c>.</returns>
    public int? GetEffectiveLimit(Account? account, Item item)
    {
        if (this.Configuration is not { Enabled: true } settings
            || item.Definition is not { } definition
            || IsNonStackableItem(definition.Group, definition.Number)
            || IsTransformingTicketPart(definition.Group, definition.Number)
            || FindMatchingKind(settings, definition.Group, definition.Number) is not { } kind)
        {
            return null;
        }

        // A stack that already holds more than one piece keeps the limit of its kind,
        // also when the account has not unlocked it or no player/account is known.
        var keepsExistingStackLimit = item.Durability > 1;
        if (!kind.Free && !keepsExistingStackLimit && (account is null || !this.IsUnlocked(settings, account, kind.Key)))
        {
            return null;
        }

        var ownLimit = Math.Clamp((int)definition.Durability, 1, byte.MaxValue);
        return Math.Max(ownLimit, Math.Clamp(kind.Limit, 1, byte.MaxValue));
    }

    /// <summary>Splits <paramref name="count"/> pieces out of a stack in <paramref name="storageKind"/> (0 = bag, 1 = open vault) into a new slot.</summary>
    /// <param name="player">The player.</param>
    /// <param name="storageKind">The storage selector (0 = bag, 1 = vault).</param>
    /// <param name="slot">The source slot.</param>
    /// <param name="count">The number of pieces to split off.</param>
    /// <returns><c>true</c> and status message if succeeded; otherwise <c>false</c> and failure message.</returns>
    public async ValueTask<(bool Success, string Message)> SplitAsync(Player player, byte storageKind, byte slot, byte count)
    {
        if (this.Configuration is not { Enabled: true })
        {
            return (false, player.GetText("Item stacks feature is disabled.", "Tính năng gộp vật phẩm đang tắt."));
        }

        if (count == 0)
        {
            return (false, player.GetText("Split count must be positive.", "Số lượng tách phải lớn hơn 0."));
        }

        if (player.HasOfferedItems)
        {
            return (false, player.GetText("Close trade or Chaos Machine before splitting stacks.", "Hãy đóng giao dịch hoặc máy Chaos trước khi tách chồng."));
        }

        Storage? targetStorage = storageKind switch
        {
            0 => player.Inventory as Storage,
            1 => player.Vault as Storage,
            _ => null,
        };
        if (targetStorage is null)
        {
            return (false, player.GetText("Storage is not available.", "Kho chứa không khả dụng."));
        }

        var source = targetStorage.GetItem(slot);
        if (source?.Definition is null)
        {
            return (false, player.GetText("Item not found in slot.", "Không tìm thấy vật phẩm ở ô này."));
        }

        var maxLimit = this.GetEffectiveLimit(player.Account, source) ?? (int)source.Definition.Durability;
        if (maxLimit <= 1 || source.Durability <= count)
        {
            return (false, player.GetText("Not enough items in stack to split.", "Không đủ số lượng trong chồng để tách."));
        }

        var splitItem = player.PersistenceContext.CreateNew<Item>();
        splitItem.AssignValues(source);
        splitItem.Durability = count;

        var freeSlot = targetStorage.CheckInvSpace(splitItem);
        if (freeSlot is null)
        {
            await player.PersistenceContext.DeleteAsync(splitItem).ConfigureAwait(false);
            return (false, player.GetText("Not enough space in storage.", "Không đủ chỗ trống trong kho."));
        }

        splitItem.ItemSlot = freeSlot.Value;
        if (!await targetStorage.AddItemAsync(splitItem).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(splitItem).ConfigureAwait(false);
            return (false, player.GetText("Could not place split stack.", "Không thể đặt chồng vừa tách."));
        }

        lock (targetStorage.ItemStorage)
        {
            source.Durability -= count;
        }

        player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(source, false));
        player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(splitItem));
        ItemExpirySender.QueueItemExpiry(player, splitItem);
        return (true, player.GetText("Split stack successfully.", "Đã tách chồng vật phẩm."));
    }

    /// <summary>Unlocks a paid stack kind for <paramref name="player"/>'s account using configured coins.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kindKey">The kind key to unlock.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> UnlockAsync(Player player, string kindKey)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled)
        {
            return (false, player.GetText("Item stacks feature is disabled.", "Tính năng gộp vật phẩm đang tắt."));
        }

        if (player.Account is not { } account)
        {
            return (false, player.GetText("Account is not loaded.", "Không tìm thấy tài khoản."));
        }

        if (player.HasOfferedItems)
        {
            return (false, player.GetText("Close trade or Chaos Machine before unlocking stacks.", "Hãy đóng giao dịch hoặc máy Chaos trước khi mở khóa."));
        }

        var kind = settings.Kinds.FirstOrDefault(x => string.Equals(x.Key, kindKey, StringComparison.OrdinalIgnoreCase));
        if (kind is null)
        {
            return (false, player.GetText("Unknown item stack kind.", "Loại gộp vật phẩm không hợp lệ."));
        }

        if (kind.Free || this.IsUnlocked(settings, account, kind.Key))
        {
            return (true, player.GetText("This item stack kind is already unlocked.", "Loại vật phẩm này đã được mở khoá sẵn."));
        }

        var price = Math.Max(0, kind.UnlockPrice);
        if (price > 0)
        {
            if (account.GetCoins(settings.UnlockCoinType) < price
                || !await player.ChangeCoinsAsync(settings.UnlockCoinType, -price, CashShopBalanceReason.StackUnlock, kind.Key).ConfigureAwait(false))
            {
                return (false, player.GetText("Not enough coins to unlock.", "Không đủ xu để mở khoá."));
            }
        }

        this.StateStore.Update<AccountStackState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            var login = account.LoginName;
            if (!next.UnlockedByAccount.TryGetValue(login, out var list))
            {
                list = [];
                next.UnlockedByAccount[login] = list;
            }

            if (!list.Contains(kind.Key, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(kind.Key);
            }

            return next;
        });

        return (true, player.GetText("Unlocked item stack kind.", "Đã mở khoá gộp vật phẩm."));
    }

    /// <summary>Builds the JSON state payload sent via <c>HnmoItemStackState</c>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="success">The command result flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>Serialized JSON string.</returns>
    public string BuildStateJson(Player player, bool success = true, string? message = null)
    {
        var settings = this.Configuration;
        if (settings is not { Enabled: true })
        {
            return JsonSerializer.Serialize(new { enabled = false });
        }

        var account = player.Account;
        var balance = account?.GetCoins(settings.UnlockCoinType) ?? 0;
        var kinds = settings.Kinds.Select(kind => new
        {
            key = kind.Key,
            name = player.GetText(kind.NameEn, kind.NameVi),
            free = kind.Free,
            unlocked = kind.Free || (account is not null && this.IsUnlocked(settings, account, kind.Key)),
            limit = Math.Clamp(kind.Limit, 1, byte.MaxValue),
            price = kind.UnlockPrice,
            items = kind.Items,
        });

        return JsonSerializer.Serialize(new
        {
            enabled = true,
            coinType = (int)settings.UnlockCoinType,
            balance,
            kinds,
            success,
            message = message ?? string.Empty,
        });
    }

    /// <summary>Gets the effective stack limit override for <paramref name="item"/> belonging to <paramref name="player"/>, or <c>null</c> to use base game limits.</summary>
    /// <param name="player">The player, if known.</param>
    /// <param name="item">The item.</param>
    /// <returns>The effective stack limit, or <c>null</c>.</returns>
    internal static int? GetLimit(Player? player, Item item)
        => player?.GameContext is { } context
            && new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<ItemStacksPlugIn>() is { } plugin
                ? plugin.GetEffectiveLimit(player.Account, item)
                : null;

    private static bool IsNonStackableItem(byte group, short number)
        => group == 13 && number == 70;

    private static bool IsTransformingTicketPart(byte group, short number)
        => group == 14 && number is 29 or 101 or 110;

    private static ItemStackKind? FindMatchingKind(ItemStacksConfiguration settings, int group, int number)
    {
        foreach (var kind in settings.Kinds)
        {
            foreach (var spec in kind.Items)
            {
                if (MatchesPattern(spec, group, number))
                {
                    return kind;
                }
            }
        }

        return null;
    }

    private static bool MatchesPattern(string pattern, int group, int number)
    {
        var colon = pattern.IndexOf(':');
        if (colon <= 0 || !int.TryParse(pattern.AsSpan(0, colon), CultureInfo.InvariantCulture, out var patternGroup) || patternGroup != group)
        {
            return false;
        }

        var rest = pattern.AsSpan(colon + 1);
        var dash = rest.IndexOf('-');
        if (dash < 0)
        {
            return int.TryParse(rest, CultureInfo.InvariantCulture, out var single) && single == number;
        }

        return int.TryParse(rest[..dash], CultureInfo.InvariantCulture, out var min)
            && int.TryParse(rest[(dash + 1)..], CultureInfo.InvariantCulture, out var max)
            && number >= min
            && number <= max;
    }

    private bool IsUnlocked(ItemStacksConfiguration settings, Account account, string kindKey)
    {
        var state = this.StateStore.Read<AccountStackState>(settings.FileName, SectionKey);
        return state is not null
            && state.UnlockedByAccount.TryGetValue(account.LoginName, out var list)
            && list.Contains(kindKey, StringComparer.OrdinalIgnoreCase);
    }

    private sealed class AccountStackState
    {
        public Dictionary<string, List<string>> UnlockedByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
