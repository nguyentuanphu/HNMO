// <copyright file="NpcBuyBackService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;

/// <summary>
/// Records recent NPC merchant item sales per character and performs atomic buy-back
/// when a player sells an item to an NPC merchant by mistake.
/// </summary>
public sealed class NpcBuyBackService
{
    private static readonly NpcBuyBackConfig DisabledConfig = new() { Enabled = false, ClassicOptIn = false };

    /// <summary>Gets the shared server-wide <see cref="NpcBuyBackService"/> instance.</summary>
    public static NpcBuyBackService Shared { get; } = new(isShared: true);

    private readonly ConcurrentDictionary<Guid, List<BuyBackRecord>> _entriesByCharacter = new();
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly bool _isShared;

    /// <summary>Initializes a new instance of the <see cref="NpcBuyBackService"/> class.</summary>
    /// <param name="config">Optional configuration override for testing.</param>
    /// <param name="utcNow">Optional clock delegate for testing.</param>
    public NpcBuyBackService(NpcBuyBackConfig? config = null, Func<DateTimeOffset>? utcNow = null)
        : this(config, utcNow, isShared: false)
    {
    }

    private NpcBuyBackService(NpcBuyBackConfig? config = null, Func<DateTimeOffset>? utcNow = null, bool isShared = false)
    {
        this.Config = config ?? new NpcBuyBackConfig();
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._isShared = isShared;
    }

    /// <summary>Gets or sets the active fallback <see cref="NpcBuyBackConfig"/> used only by isolated test instances.</summary>
    public NpcBuyBackConfig Config { get; set; }

    /// <summary>Gets the live effective configuration. On <see cref="Shared"/>, an inactive or missing <see cref="NpcBuyBackFeaturePlugIn"/> fails closed (off).</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active <see cref="NpcBuyBackConfig"/>.</returns>
    public NpcBuyBackConfig GetEffectiveConfig(IGameContext? gameContext)
    {
        if (gameContext?.FeaturePlugIns.GetPlugIn<NpcBuyBackFeaturePlugIn>() is { } plugIn)
        {
            return plugIn.Configuration?.ToConfig() ?? DisabledConfig;
        }

        return this._isShared ? DisabledConfig : this.Config;
    }

    /// <summary>Optional hook invoked when a character's buy-back list changes.</summary>
    public event Func<Player, ValueTask>? BuyBackListChanged;

    /// <summary>Records an NPC sale snapshot for potential buy-back.</summary>
    public void RecordSale(Player player, Item item, int sellingPrice)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);

        var cfg = this.GetEffectiveConfig(player.GameContext);
        if (!cfg.IsActiveForRealm(ClassicRules.Active)
            || player.SelectedCharacter is not { } character
            || item.Definition is not { IsActive: true } def
            || player.OpenedNpc?.Definition is not { } npcDef)
        {
            return;
        }

        var serial = item.EnsureSerial();
        if (GiftItemRegistry.IsBound(item.Serial) && serial == Guid.Empty)
        {
            return;
        }

        var now = this._utcNow();
        var zenCost = (uint)Math.Clamp(
            Math.Ceiling(Math.Max(0, sellingPrice) * cfg.PriceMultiplier),
            1,
            int.MaxValue);

        var options = item.ItemOptions?
            .Where(o => o.ItemOption is not null)
            .Select(o => new ClonedOption(o.ItemOption!, o.Level, o.Index))
            .ToList() ?? [];
        var setGroups = item.ItemSetGroups?
            .Where(s => s.ItemSetGroup is not null)
            .Select(s => s.ItemSetGroup!)
            .ToList() ?? [];

        var record = new BuyBackRecord(
            EntryId: Guid.NewGuid(),
            CharacterId: character.Id,
            NpcNumber: npcDef.Number,
            Definition: def,
            Level: item.Level,
            Durability: item.Durability,
            HasSkill: item.HasSkill,
            SocketCount: item.SocketCount,
            PetExperience: item.PetExperience,
            Serial: serial,
            PentagramElement: item.PentagramElement,
            PentagramErrtels: item.PentagramErrtels,
            ExpiresAtUtc: item.ExpiresAtUtc,
            Options: options,
            SetGroups: setGroups,
            BuyBackZenCost: zenCost,
            SoldUtc: now,
            ExpiresUtc: now.AddSeconds(cfg.RetentionSeconds));

        var list = this._entriesByCharacter.GetOrAdd(character.Id, static _ => []);
        lock (list)
        {
            PruneExpiredLocked(list, now);
            list.Insert(0, record);
            while (list.Count > cfg.MaxRetainedEntries)
            {
                list.RemoveAt(list.Count - 1);
            }
        }
    }

    /// <summary>Notifies listeners that the player's buy-back list changed.</summary>
    public ValueTask NotifyChangedAsync(Player player)
        => this.BuyBackListChanged is { } handler ? handler(player) : ValueTask.CompletedTask;

    /// <summary>Lists active non-expired buy-back entries for <paramref name="player"/>.</summary>
    public IReadOnlyList<NpcBuyBackEntryView> ListActive(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);

        var cfg = this.GetEffectiveConfig(player.GameContext);
        if (!cfg.IsActiveForRealm(ClassicRules.Active)
            || player.SelectedCharacter is not { } character
            || !this._entriesByCharacter.TryGetValue(character.Id, out var list))
        {
            return [];
        }

        var now = this._utcNow();
        lock (list)
        {
            PruneExpiredLocked(list, now);
            return list.Select(r => r.ToView(now)).ToList();
        }
    }

    /// <summary>Atomically repurchases an eligible entry back into <paramref name="player"/>'s inventory.</summary>
    public async ValueTask<NpcBuyBackResult> BuyBackAsync(Player player, Guid entryId)
    {
        ArgumentNullException.ThrowIfNull(player);

        var cfg = this.GetEffectiveConfig(player.GameContext);
        if (!cfg.IsActiveForRealm(ClassicRules.Active))
        {
            return new NpcBuyBackResult(NpcBuyBackStatus.Disabled, null);
        }

        if (player.OpenedNpc?.Definition.MerchantStore is null
            || await OutlawNpcShopRule.RefuseAsync(player).ConfigureAwait(false))
        {
            return new NpcBuyBackResult(NpcBuyBackStatus.NoOpenMerchant, null);
        }

        if (player.SelectedCharacter is not { } character
            || player.Inventory is not { } inventory
            || !this._entriesByCharacter.TryGetValue(character.Id, out var list))
        {
            return new NpcBuyBackResult(NpcBuyBackStatus.NotFoundOrExpired, null);
        }

        var now = this._utcNow();
        BuyBackRecord? record;
        lock (list)
        {
            PruneExpiredLocked(list, now);
            var idx = list.FindIndex(r => r.EntryId == entryId);
            if (idx < 0)
            {
                return new NpcBuyBackResult(NpcBuyBackStatus.NotFoundOrExpired, null);
            }

            record = list[idx];
            list.RemoveAt(idx);
        }

        if (!record.Definition.IsActive)
        {
            return new NpcBuyBackResult(NpcBuyBackStatus.ItemDefinitionInactive, null);
        }

        var probe = new Item { Definition = record.Definition };
        if (inventory.CheckInvSpace(probe) is not { } freeSlot)
        {
            ReinsertLocked(list, record, now);
            return new NpcBuyBackResult(NpcBuyBackStatus.InventoryFull, null);
        }

        if (player.Money < record.BuyBackZenCost || !player.TryRemoveMoney((int)record.BuyBackZenCost))
        {
            ReinsertLocked(list, record, now);
            return new NpcBuyBackResult(NpcBuyBackStatus.InsufficientZen, null);
        }

        var restored = player.PersistenceContext.CreateNew<Item>();
        restored.Definition = record.Definition;
        restored.Level = record.Level;
        restored.Durability = record.Durability;
        restored.HasSkill = record.HasSkill;
        restored.SocketCount = record.SocketCount;
        restored.PetExperience = record.PetExperience;
        restored.Serial = record.Serial;
        restored.PentagramElement = record.PentagramElement;
        restored.PentagramErrtels = record.PentagramErrtels;
        restored.ExpiresAtUtc = record.ExpiresAtUtc;

        foreach (var opt in record.Options)
        {
            var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = opt.ItemOption;
            link.Level = opt.Level;
            link.Index = opt.Index;
            restored.ItemOptions.Add(link);
        }

        foreach (var setGroup in record.SetGroups)
        {
            var setLink = player.PersistenceContext.CreateNew<ItemOfItemSet>();
            setLink.ItemSetGroup = setGroup;
            restored.ItemSetGroups.Add(setLink);
        }

        if (!await inventory.AddItemAsync(freeSlot, restored).ConfigureAwait(false))
        {
            player.TryAddMoney((int)record.BuyBackZenCost);
            await player.PersistenceContext.DeleteAsync(restored).ConfigureAwait(false);
            ReinsertLocked(list, record, now);
            return new NpcBuyBackResult(NpcBuyBackStatus.InventoryFull, null);
        }

        await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<INpcItemBoughtPlugIn>(p => p.NpcItemBoughtAsync(restored)).ConfigureAwait(false);
        ItemTraceHelper.RecordMove(restored, "BuyBack", player, details: $"NpcBuyBack:{record.NpcNumber};Cost={record.BuyBackZenCost}");
        return new NpcBuyBackResult(NpcBuyBackStatus.Restored, record.EntryId);
    }

    /// <summary>Clears all retained buy-back entries for a character (for example on sign-out).</summary>
    /// <param name="characterId">The character identifier.</param>
    public void ClearCharacter(Guid characterId)
    {
        if (characterId != Guid.Empty)
        {
            this._entriesByCharacter.TryRemove(characterId, out _);
        }
    }

    private static void PruneExpiredLocked(List<BuyBackRecord> list, DateTimeOffset now)
        => list.RemoveAll(r => r.ExpiresUtc <= now);

    private static void ReinsertLocked(List<BuyBackRecord> list, BuyBackRecord record, DateTimeOffset now)
    {
        if (record.ExpiresUtc <= now)
        {
            return;
        }

        lock (list)
        {
            list.Insert(0, record);
        }
    }

    private sealed record ClonedOption(IncreasableItemOption ItemOption, int Level, int Index);

    private sealed record BuyBackRecord(
        Guid EntryId,
        Guid CharacterId,
        short NpcNumber,
        ItemDefinition Definition,
        byte Level,
        double Durability,
        bool HasSkill,
        int SocketCount,
        int PetExperience,
        Guid Serial,
        byte PentagramElement,
        string? PentagramErrtels,
        DateTime? ExpiresAtUtc,
        IReadOnlyList<ClonedOption> Options,
        IReadOnlyList<ItemSetGroup> SetGroups,
        uint BuyBackZenCost,
        DateTimeOffset SoldUtc,
        DateTimeOffset ExpiresUtc)
    {
        public NpcBuyBackEntryView ToView(DateTimeOffset now) => new(
            this.EntryId,
            this.NpcNumber,
            this.Definition.Group,
            this.Definition.Number,
            this.Definition.Name.ToString() ?? $"Item {this.Definition.Group}/{this.Definition.Number}",
            this.Level,
            this.HasSkill,
            this.Options.Any(o => o.ItemOption.OptionType == ItemOptionTypes.Excellent),
            this.SetGroups.Count > 0 || this.Options.Any(o => o.ItemOption.OptionType == ItemOptionTypes.AncientOption),
            this.BuyBackZenCost,
            Math.Max(0, (int)(this.ExpiresUtc - now).TotalSeconds));
    }
}
