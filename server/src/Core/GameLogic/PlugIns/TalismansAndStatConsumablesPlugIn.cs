// <copyright file="TalismansAndStatConsumablesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;

/// <summary>Grants passive bonuses/effects while talismans are carried in the bag and handles stat-point consumables up to a cap.</summary>
[Guid("d62e4f18-3a9c-4e75-b842-9a1d7e3f5c02")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TalismansAndStatConsumablesPlugIn_Name), Description = nameof(PlugInResources.TalismansAndStatConsumablesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TalismansAndStatConsumablesPlugIn
    : IFeaturePlugIn,
      IPlayerStateChangedPlugIn,
      IItemMovedPlugIn,
      IItemConsumedPlugIn,
      ISupportCustomConfiguration<TalismansAndStatConsumablesConfiguration>,
      ISupportDefaultCustomConfiguration,
      IDisabledByDefault
{
    private const string SectionKey = "statConsumables";

    private readonly ConditionalWeakTable<Player, AppliedTalismanState> _appliedStates = [];

    /// <inheritdoc />
    public TalismansAndStatConsumablesConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the state store adapter.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new TalismansAndStatConsumablesConfiguration();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld && previousState == PlayerState.CharacterSelection)
        {
            this.Refresh(player);
        }
        else if (currentState == PlayerState.CharacterSelection || currentState == PlayerState.Disconnected || currentState == PlayerState.Finished)
        {
            this.Clear(player);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask ItemMovedAsync(Player player, Item item)
    {
        this.Refresh(player);
        return default;
    }

    /// <inheritdoc />
    public void ItemConsumed(Player player, Item item, Item? targetItem) => this.Refresh(player);

    /// <summary>Refreshes bag talismans for <paramref name="player"/> when the plug-in is active.</summary>
    /// <param name="player">The player whose bag changed.</param>
    internal static void RefreshPlayerTalismans(Player player)
    {
        if (new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<TalismansAndStatConsumablesPlugIn>() is { } plugin)
        {
            plugin.Refresh(player);
        }
    }

    /// <summary>Gets whether <paramref name="item"/> matches a configured stat consumable on an active <see cref="TalismansAndStatConsumablesPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item to consume.</param>
    /// <returns><c>true</c> when handled by this plug-in; otherwise <c>false</c>.</returns>
    internal static bool HasConfiguredStatConsumable(Player player, Item item)
        => FindStatConsumableConfig(player, item) is not null;

    /// <summary>Consumes a configured stat consumable when matched and allowed.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item to consume.</param>
    /// <returns><c>true</c> if the stat consumable was applied; otherwise <c>false</c>.</returns>
    internal static ValueTask<bool> ConsumeConfiguredStatAsync(Player player, Item item)
    {
        if (FindStatConsumableConfig(player, item) is not { } match)
        {
            return new(false);
        }

        return match.Plugin.InventoryContains(player, item)
            ? match.Plugin.TryConsumeStatAsync(player, match.Settings, match.Config)
            : new(false);
    }

    /// <summary>Recomputes and applies bag talisman attributes and passive magic effects for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    internal void Refresh(Player player)
    {
        if (player.Attributes is not { } attributes || player.Inventory is not { } inventory)
        {
            return;
        }

        var settings = this.Configuration ??= new();
        var state = this._appliedStates.GetValue(player, static _ => new());
        List<short> effectsToRemove;
        List<short> effectsToAdd = [];

        lock (state.Sync)
        {
            RemoveElementsLocked(attributes, state);

            var bagItems = inventory.Items.Where(IsBagSlot).ToList();
            var desiredEffects = new HashSet<short>();

            foreach (var talisman in settings.Talismans)
            {
                var matchingCount = bagItems.Count(item =>
                    item.Definition is { Group: var g, Number: var n }
                    && g == talisman.ItemGroup
                    && n == talisman.ItemNumber
                    && (talisman.MinItemLevel is null || item.Level >= talisman.MinItemLevel));
                if (matchingCount == 0)
                {
                    continue;
                }

                var stacks = talisman.StackCopies ? Math.Min(matchingCount, Math.Max(1, talisman.MaxStacks)) : 1;
                AddStatBonusLocked(attributes, state, talisman.BonusExpPercent * stacks / 100.0, Stats.BonusExperienceRate);
                AddStatBonusLocked(attributes, state, talisman.BonusZenPercent * stacks / 100.0, Stats.MoneyAmountRate);
                AddStatBonusLocked(attributes, state, talisman.BonusDamage * stacks, Stats.BaseDamageBonus);
                AddStatBonusLocked(attributes, state, talisman.BonusDefense * stacks, Stats.DefenseBase);
                AddStatBonusLocked(attributes, state, talisman.BonusMaxHp * stacks, Stats.MaximumHealth);
                AddStatBonusLocked(attributes, state, talisman.BonusAttackSpeed * stacks, Stats.AttackSpeedAny);
                AddStatBonusLocked(attributes, state, talisman.CriticalChancePercent * stacks / 100.0, Stats.CriticalDamageChance);

                if (talisman.GrantedMagicEffectNumber is { } effectNumber)
                {
                    desiredEffects.Add(effectNumber);
                }
            }

            effectsToRemove = state.Effects.Where(x => !desiredEffects.Contains(x)).ToList();
            foreach (var rem in effectsToRemove)
            {
                state.Effects.Remove(rem);
            }

            foreach (var add in desiredEffects)
            {
                if (state.Effects.Add(add))
                {
                    effectsToAdd.Add(add);
                }
            }
        }

        if (player.MagicEffectList is { } magicEffects)
        {
            foreach (var number in effectsToRemove)
            {
                _ = magicEffects.RemoveEffectAsync(number);
            }

            foreach (var number in effectsToAdd)
            {
                if (player.GameContext.Configuration.MagicEffects.FirstOrDefault(x => x.Number == number) is { } definition)
                {
                    _ = magicEffects.AddEffectAsync(new MagicEffect(definition, Timeout.InfiniteTimeSpan, []));
                }
            }
        }
    }

    /// <summary>Consumes one stat-point scroll up to the configured cap.</summary>
    internal async ValueTask<bool> TryConsumeStatAsync(
        Player player,
        TalismansAndStatConsumablesConfiguration settings,
        StatConsumableDefinitionConfig config)
    {
        if (player.SelectedCharacter is not { } character
            || player.Attributes is not { } attributes
            || player.PlayerState.CurrentState != PlayerState.EnteredWorld
            || !player.IsAlive)
        {
            return false;
        }

        var bucket = (config.TargetBucket ?? "levelUpPoints").Trim().ToUpperInvariant();
        AttributeDefinition? statAttribute = bucket switch
        {
            "STR" => Stats.BaseStrength,
            "AGI" => Stats.BaseAgility,
            "VIT" => Stats.BaseVitality,
            "ENE" => Stats.BaseEnergy,
            "CMD" => Stats.BaseLeadership,
            _ => null,
        };

        if (bucket == "CMD" && character.CharacterClass?.GetStatAttribute(Stats.BaseLeadership) is not { IncreasableByPlayer: true })
        {
            return false;
        }

        var cap = config.MaxCapOverride ?? settings.GlobalStatPointsCap;
        if (cap <= 0 || config.PointsPerUse <= 0)
        {
            return false;
        }

        var charKey = character.Id != Guid.Empty ? character.Id.ToString("N") : character.Name;
        var granted = 0;
        this.StateStore.Update<StatClaimState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.ClaimedByCharacter.TryGetValue(charKey, out var claimed);
            if (claimed >= cap)
            {
                granted = 0;
                return next;
            }

            granted = Math.Min(config.PointsPerUse, cap - claimed);
            next.ClaimedByCharacter[charKey] = claimed + granted;
            return next;
        });

        if (granted <= 0)
        {
            return false;
        }

        if (statAttribute is not null)
        {
            attributes[statAttribute] += granted;
            await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        }
        else
        {
            character.LevelUpPoints = (int)Math.Min((long)character.LevelUpPoints + granted, int.MaxValue);
            await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        }

        return true;
    }

    private static (TalismansAndStatConsumablesPlugIn Plugin, TalismansAndStatConsumablesConfiguration Settings, StatConsumableDefinitionConfig Config)? FindStatConsumableConfig(Player player, Item item)
    {
        if (item.Definition is not { } def
            || new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<TalismansAndStatConsumablesPlugIn>() is not { } plugin)
        {
            return null;
        }

        var settings = plugin.Configuration ??= new();
        return settings.StatConsumables.FirstOrDefault(x => x.ItemGroup == def.Group && x.ItemNumber == def.Number) is { } config
            ? (plugin, settings, config)
            : null;
    }

    private static bool IsBagSlot(Item item)
        => item.ItemSlot >= StorageLayout.Inventory.FirstGridSlot
            && item.ItemSlot != EquipmentSlots.PentagramSlot
            && !StorageLayout.PersonalShop.Contains(item.ItemSlot);

    private static void RemoveElementsLocked(ItemAwareAttributeSystem attributes, AppliedTalismanState state)
    {
        foreach (var (element, target) in state.Elements)
        {
            attributes.RemoveElement(element, target);
        }

        state.Elements.Clear();
    }

    private static void AddStatBonusLocked(
        ItemAwareAttributeSystem attributes,
        AppliedTalismanState state,
        double value,
        AttributeDefinition target)
    {
        if (value == 0)
        {
            return;
        }

        var element = new SimpleElement((float)value, AggregateType.AddRaw);
        attributes.AddElement(element, target);
        state.Elements.Add((element, target));
    }

    private void Clear(Player player)
    {
        if (!this._appliedStates.TryGetValue(player, out var state))
        {
            return;
        }

        List<short> effectsToRemove;
        lock (state.Sync)
        {
            if (player.Attributes is { } attributes)
            {
                RemoveElementsLocked(attributes, state);
            }
            else
            {
                state.Elements.Clear();
            }

            effectsToRemove = [.. state.Effects];
            state.Effects.Clear();
        }

        if (player.MagicEffectList is { } magicEffects)
        {
            foreach (var number in effectsToRemove)
            {
                _ = magicEffects.RemoveEffectAsync(number);
            }
        }
    }

    private bool InventoryContains(Player player, Item item)
        => player.Inventory?.GetItem(item.ItemSlot) == item;

    private sealed class AppliedTalismanState
    {
        public Lock Sync { get; } = new();

        public List<(IElement Element, AttributeDefinition Target)> Elements { get; } = [];

        public HashSet<short> Effects { get; } = [];
    }

    private sealed class StatClaimState
    {
        public Dictionary<string, int> ClaimedByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
