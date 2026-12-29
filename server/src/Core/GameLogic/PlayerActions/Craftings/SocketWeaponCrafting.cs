// <copyright file="SocketWeaponCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Combines a mounted socket item, a seed sphere, and a combination note into a socket weapon (mix 57).</summary>
/// <param name="settings">The settings.</param>
/// <remarks>
/// Socket count is selected from <see cref="SimpleCraftingSettings.ResultItemSocketCountTable"/>, then
/// <see cref="ItemDefinition.SocketCountTable"/>, falling back to a uniform draw between 1 and <see cref="ItemDefinition.MaximumSockets"/> (default 5).
/// </remarks>
public class SocketWeaponCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <summary>The mix type number.</summary>
    public const byte MixNumber = 57;

    /// <summary>The reference number of the required socket item with at least one mounted seed sphere.</summary>
    public const byte SocketItemReference = 0x91;

    /// <summary>The reference number of the required unmounted seed sphere.</summary>
    public const byte SeedSphereReference = 0x92;

    /// <summary>The reference number of the required combination note.</summary>
    public const byte CreationNoteReference = 0x93;

    /// <summary>Gets the mapping from combination note item numbers (group 14) to resulting weapon definitions.</summary>
    public static readonly IReadOnlyDictionary<short, (byte Group, short Number)> NoteToWeaponMap = new Dictionary<short, (byte Group, short Number)>
    {
        [191] = (0, 29),
        [192] = (0, 36),
        [193] = (0, 37),
        [194] = (3, 12),
        [195] = (2, 20),
        [196] = (4, 25),
        [197] = (4, 26),
        [198] = (5, 35),
        [199] = (5, 37),
        [200] = (0, 30),
        [201] = (2, 19),
        [202] = (5, 32),
        [203] = (0, 38),
    };

    private const double SkillChance = 0.50;
    private const double LuckChance = 0.20;
    private const int DefaultMaxSockets = 5;

    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRate)
    {
        var error = base.TryGetRequiredItems(player, out items, out successRate);
        if (error is not null)
        {
            return error;
        }

        if (CraftingKinds.GetReferenced(items, SocketItemReference) is not { } socketItem || !HasMountedSeedSphere(socketItem))
        {
            return CraftingResult.IncorrectMixItems;
        }

        if (ResolveTargetWeapon(player, items) is null)
        {
            return CraftingResult.IncorrectMixItems;
        }

        return null;
    }

    /// <inheritdoc />
    protected override bool RequiredItemMatches(Item item, ItemCraftingRequiredItem requirement)
        => base.RequiredItemMatches(item, requirement)
            && (requirement.Reference != SocketItemReference || HasMountedSeedSphere(item))
            && (requirement.Reference != CreationNoteReference || (item.Definition is { } def && NoteToWeaponMap.ContainsKey(def.Number)));

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
    {
        if (ResolveTargetWeapon(player, requiredItems) is not { } definition)
        {
            return CraftingResult.IncorrectMixItems;
        }

        var staying = requiredItems
            .Where(x => x.ItemRequirement.SuccessResult is not (MixResult.Disappear or MixResult.DisappearAndProtectReferencedItems))
            .SelectMany(x => x.Items)
            .ToList();
        return CraftingKinds.CanFitInWindow(staying, [definition]) ? null : CraftingResult.TooManyItems;
    }

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var definition = ResolveTargetWeapon(player, requiredItems)!;
        var maxLevel = Math.Max((int)definition.MaximumItemLevel, 15);
        byte level = WeightedValueSelector.Select(this.Settings.ResultItemLevelTable, player.Random) is { } weightedLevel
            ? (byte)Math.Clamp(weightedLevel, 0, maxLevel)
            : (byte)0;

        var item = CreateItem(player, definition, level);
        item.HasSkill = definition.Skill is not null && player.Random.NextRandomBool(SkillChance);

        if (GetPossibleOptions(item, ItemOptionTypes.Luck).FirstOrDefault() is { } luck && player.Random.NextRandomBool(LuckChance))
        {
            AddOption(player, item, luck);
        }

        var maxSockets = Math.Max(1, definition.MaximumSockets > 0 ? definition.MaximumSockets : DefaultMaxSockets);
        var weightedSockets = WeightedValueSelector.Select(this.Settings.ResultItemSocketCountTable, player.Random)
            ?? WeightedValueSelector.Select(definition.SocketCountTable, player.Random);
        item.SocketCount = weightedSockets is { } count
            ? Math.Clamp(count, 1, maxSockets)
            : player.Random.NextInt(1, maxSockets + 1);

        item.Durability = player.GameContext.ItemPrices.GetMaximumDurability(item);
        return new([item]);
    }

    private static bool HasMountedSeedSphere(Item item)
        => item.SocketCount > 0 && Enumerable.Range(0, item.SocketCount).Any(slot => ItemSockets.Find(item, slot) is not null);

    private static ItemDefinition? ResolveTargetWeapon(Player player, IList<CraftingRequiredItemLink> requiredItems)
        => CraftingKinds.GetReferenced(requiredItems, CreationNoteReference)?.Definition is { } note
            && NoteToWeaponMap.TryGetValue(note.Number, out var target)
            ? CraftingKinds.FindDefinition(player, target)
            : null;
}
