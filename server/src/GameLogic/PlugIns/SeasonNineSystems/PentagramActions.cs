// <copyright file="PentagramActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Wearing and taking off the Season 9 pentagram (slot <see cref="InventoryConstants.PentagramSlot"/> of the
/// inventory's item storage, after the personal store), putting errtels into its slots and taking them out, and the
/// errtel mixes. Each action is saved at once and undone in memory when the save fails, so the running game and the
/// database agree; a full bag changes nothing.
/// </summary>
public static partial class PentagramActions
{
    /// <summary>Gets or sets the random number source: a value in [0, max) (tests replace it).</summary>
    internal static Func<int, int> NextRandom { get; set; } = static max => Rand.NextInt(0, max);

    /// <summary>Wears the pentagram in a bag slot.</summary>
    /// <param name="player">The player.</param>
    /// <param name="bagSlot">The bag slot of the pentagram.</param>
    /// <returns>The outcome.</returns>
    public static ValueTask<PentagramActionResult> EquipAsync(Player player, byte bagSlot)
        => RunAsync(player, async () =>
        {
            if (Configuration(player) is null)
            {
                return PentagramActionResult.Disabled;
            }

            if (player.Inventory?.GetItem(bagSlot) is not { } item || bagSlot < InventoryConstants.EquippableSlotsCount || !Pentagram.IsPentagram(item.Definition))
            {
                return PentagramActionResult.InvalidItem;
            }

            if (Pentagram.Worn(player) is not null)
            {
                return PentagramActionResult.Occupied;
            }

            if (!player.CompliesRequirements(item))
            {
                return PentagramActionResult.InvalidItem;
            }

            await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
            item.ItemSlot = InventoryConstants.PentagramSlot;
            player.SelectedCharacter!.Inventory!.Items.Add(item);
            if (!await SaveAsync(player).ConfigureAwait(false))
            {
                player.SelectedCharacter.Inventory.Items.Remove(item);
                await player.Inventory.AddItemAsync(bagSlot, item).ConfigureAwait(false);
                return PentagramActionResult.SaveFailed;
            }

            await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(bagSlot)).ConfigureAwait(false);
            return PentagramActionResult.Ok;
        });

    /// <summary>Takes off the worn pentagram into the first free bag slot.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The outcome.</returns>
    public static ValueTask<PentagramActionResult> UnequipAsync(Player player)
        => RunAsync(player, async () =>
        {
            if (Pentagram.Worn(player) is not { } pentagram)
            {
                return PentagramActionResult.Empty;
            }

            if (player.Inventory?.CheckInvSpace(pentagram) is not { } freeSlot)
            {
                return PentagramActionResult.BagFull;
            }

            player.SelectedCharacter!.Inventory!.Items.Remove(pentagram);
            if (!await player.Inventory.AddItemAsync(freeSlot, pentagram).ConfigureAwait(false))
            {
                pentagram.ItemSlot = InventoryConstants.PentagramSlot;
                player.SelectedCharacter.Inventory.Items.Add(pentagram);
                return PentagramActionResult.BagFull;
            }

            if (!await SaveAsync(player).ConfigureAwait(false))
            {
                await player.Inventory.RemoveItemAsync(pentagram).ConfigureAwait(false);
                pentagram.ItemSlot = InventoryConstants.PentagramSlot;
                player.SelectedCharacter.Inventory.Items.Add(pentagram);
                return PentagramActionResult.SaveFailed;
            }

            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(pentagram)).ConfigureAwait(false);
            return PentagramActionResult.Ok;
        });

    /// <summary>Puts the errtel of a bag slot into an errtel slot of the worn pentagram.</summary>
    /// <param name="player">The player.</param>
    /// <param name="errtelBagSlot">The errtel's bag slot.</param>
    /// <param name="slotIndex">The pentagram's errtel slot (0..4).</param>
    /// <returns>The outcome.</returns>
    public static ValueTask<PentagramActionResult> AttachErrtelAsync(Player player, byte errtelBagSlot, int slotIndex)
        => RunAsync(player, async () =>
        {
            if (Configuration(player) is not { } configuration)
            {
                return PentagramActionResult.Disabled;
            }

            if (Pentagram.Worn(player) is not { } pentagram)
            {
                return PentagramActionResult.Empty;
            }

            if (player.Inventory?.GetItem(errtelBagSlot) is not { } errtel || errtelBagSlot < InventoryConstants.EquippableSlotsCount
                || !Pentagram.IsErrtel(errtel.Definition) || slotIndex < 0 || slotIndex >= Pentagram.UsableSlots(configuration, pentagram.Definition!))
            {
                return PentagramActionResult.InvalidItem;
            }

            var slots = Pentagram.ReadSlots(pentagram);
            if (slots[slotIndex] is not null)
            {
                return PentagramActionResult.Occupied;
            }

            var info = Pentagram.ReadErrtel(errtel);
            if (info.Element != (PentagramElement)pentagram.PentagramElement)
            {
                return PentagramActionResult.ElementMismatch;
            }

            var before = pentagram.PentagramErrtels;
            slots[slotIndex] = info;
            Pentagram.WriteSlots(pentagram, slots);

            // K3: a bound errtel makes the pentagram that holds it bound. Bound before the save, so a crash can't leave
            // a saved pentagram without its tag (a failed save leaves it bound, which only errs on the safe side).
            // The slot keeps the errtel's own status in a saved marker (pentagram serial + slot), so the errtel comes out
            // as it went in: the pentagram's binding doesn't spread to a free errtel (owner decision 12 Dec 2026).
            var boundErrtel = BoundItemInheritance.FindBound([errtel]);
            BoundItemInheritance.BindResults(boundErrtel, [pentagram], "ErrtelAttach");
            var socketKey = SocketKey(pentagram, slotIndex);
            if (boundErrtel is null)
            {
                BoundItemInheritance.TakePending(socketKey);
            }
            else
            {
                BoundItemInheritance.AddPending(socketKey, boundErrtel, "ErrtelSocket");
            }

            await player.Inventory.RemoveItemAsync(errtel).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(errtel).ConfigureAwait(false);
            if (!await SaveAsync(player).ConfigureAwait(false))
            {
                // The deleted errtel stays deleted; a copy goes back where it was, so the next save writes the bag as
                // it was before.
                pentagram.PentagramErrtels = before;
                var copy = player.PersistenceContext.CreateNew<Item>();
                copy.AssignValues(errtel);
                await player.Inventory.AddItemAsync(errtelBagSlot, copy).ConfigureAwait(false);
                return PentagramActionResult.SaveFailed;
            }

            await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(errtelBagSlot)).ConfigureAwait(false);
            return PentagramActionResult.Ok;
        });

    /// <summary>
    /// Takes the errtel of an errtel slot of the worn pentagram out, for <see cref="SeasonNineSystemsConfiguration.ErrtelExtractZen"/>.
    /// It comes out intact with the extraction rate of its rank and level, else it breaks. All or nothing: the Zen, the
    /// slot and the errtel in the bag are saved together; a full bag or too little Zen changes nothing.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="slotIndex">The pentagram's errtel slot (0..4).</param>
    /// <param name="expectedTerms">The terms token the window showed (see <see cref="PentagramTerms.Token"/>), or <c>null</c> for no check.</param>
    /// <returns>The outcome.</returns>
    public static ValueTask<PentagramActionResult> RemoveErrtelAsync(Player player, int slotIndex, uint? expectedTerms = null)
        => RunAsync(player, async () =>
        {
            if (Configuration(player) is not { } configuration)
            {
                return PentagramActionResult.Disabled;
            }

            if (Pentagram.Worn(player) is not { } pentagram || slotIndex < 0 || slotIndex >= Pentagram.SlotCount)
            {
                return PentagramActionResult.Empty;
            }

            var slots = Pentagram.ReadSlots(pentagram);
            if (slots[slotIndex] is not { } info)
            {
                return PentagramActionResult.Empty;
            }

            if (!AtMixPlace(player, configuration))
            {
                return PentagramActionResult.WrongPlace;
            }

            var terms = PentagramData.ExtractTerms(configuration, slotIndex, info);
            if (expectedTerms is { } shown && shown != terms.Token)
            {
                return PentagramActionResult.TermsChanged;
            }

            var zen = terms.Zen;
            if (player.Money < zen)
            {
                return PentagramActionResult.NotEnoughZen;
            }

            var definition = player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == 12 && d.Number == info.Number);
            if (definition is null)
            {
                return PentagramActionResult.InvalidItem;
            }

            var errtel = player.PersistenceContext.CreateNew<Item>();
            errtel.Definition = definition;
            errtel.Durability = 1;
            Pentagram.WriteErrtel(errtel, info);

            // K3: the errtel comes out with its own status, kept by the slot's marker since it went in; the marker is
            // closed only after the save, so a failed save can't leave a bound errtel in the slot without it.
            var extractKey = SocketKey(pentagram, slotIndex);
            BoundItemInheritance.BindResults(BoundItemInheritance.FindBound(extractKey), [errtel], "ErrtelExtract");
            if (player.Inventory?.CheckInvSpace(errtel) is not { } freeSlot)
            {
                await player.PersistenceContext.DeleteAsync(errtel).ConfigureAwait(false);
                return PentagramActionResult.BagFull;
            }

            var intact = NextRandom(10000) < terms.SuccessRate;
            if (intact && !await player.Inventory.AddItemAsync(freeSlot, errtel).ConfigureAwait(false))
            {
                await player.PersistenceContext.DeleteAsync(errtel).ConfigureAwait(false);
                return PentagramActionResult.BagFull;
            }

            if (!intact)
            {
                await player.PersistenceContext.DeleteAsync(errtel).ConfigureAwait(false);
            }

            var before = pentagram.PentagramErrtels;
            slots[slotIndex] = null;
            Pentagram.WriteSlots(pentagram, slots);
            player.TryRemoveMoney(zen);
            if (!await SaveAsync(player).ConfigureAwait(false))
            {
                pentagram.PentagramErrtels = before;
                player.TryAddMoney(zen);
                if (intact)
                {
                    await player.Inventory.RemoveItemAsync(errtel).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(errtel).ConfigureAwait(false);
                }

                return PentagramActionResult.SaveFailed;
            }

            BoundItemInheritance.TakePending(extractKey);
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
            if (!intact)
            {
                return PentagramActionResult.Broken;
            }

            ItemTraceHelper.RecordOrigin(errtel, HNMO.Interfaces.ItemOriginKinds.Pentagram, $"Errtel taken out of pentagram {pentagram.Serial?.ToString("N") ?? "(no serial)"}", player);
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(errtel)).ConfigureAwait(false);
            return PentagramActionResult.Ok;
        });

    /// <summary>
    /// Raises the levels of the errtel of a bag slot by one (to at most 10), for
    /// <see cref="SeasonNineSystemsConfiguration.ErrtelLevelUpZenPerLevel"/> times the new level. It succeeds with the
    /// level-up rate; a failure keeps the errtel as it was and takes the Zen and the materials.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="bagSlot">The errtel's bag slot.</param>
    /// <param name="expectedTerms">The terms token the window showed, or <c>null</c> for no check.</param>
    /// <returns>The outcome.</returns>
    public static ValueTask<PentagramActionResult> LevelUpErrtelAsync(Player player, byte bagSlot, uint? expectedTerms = null)
        => RunAsync(player, async () =>
        {
            if (Configuration(player) is not { } configuration)
            {
                return PentagramActionResult.Disabled;
            }

            if (player.Inventory?.GetItem(bagSlot) is not { } errtel || bagSlot < InventoryConstants.EquippableSlotsCount || !Pentagram.IsErrtel(errtel.Definition))
            {
                return PentagramActionResult.InvalidItem;
            }

            if (!AtMixPlace(player, configuration))
            {
                return PentagramActionResult.WrongPlace;
            }

            var info = Pentagram.ReadErrtel(errtel);
            if (PentagramData.LevelUpTerms(configuration, bagSlot, info) is not { } terms)
            {
                return PentagramActionResult.MaximumReached;
            }

            if (expectedTerms is { } shown && shown != terms.Token)
            {
                return PentagramActionResult.TermsChanged;
            }

            var zen = terms.Zen;
            if (player.Money < zen)
            {
                return PentagramActionResult.NotEnoughZen;
            }

            if (await TakeMaterialsAsync(player, PentagramMixes.LevelUpMaterials(configuration)).ConfigureAwait(false) is not { } taken)
            {
                return PentagramActionResult.MissingMaterials;
            }

            var success = NextRandom(10000) < terms.SuccessRate;
            var before = errtel.PentagramErrtels;
            if (success)
            {
                Pentagram.WriteErrtel(errtel, info with { Options = info.Options.Select(o => (o.Index, (byte)Math.Min(10, o.Level + 1))).ToList() });
            }

            // K3: a bound material goes into the errtel, so it becomes bound.
            BoundItemInheritance.BindResults(taken.Bound, [errtel], "ErrtelLevelUp");
            player.TryRemoveMoney(zen);
            if (!await SaveAsync(player).ConfigureAwait(false))
            {
                errtel.PentagramErrtels = before;
                player.TryAddMoney(zen);
                await taken.GiveBackAsync().ConfigureAwait(false);
                return PentagramActionResult.SaveFailed;
            }

            await taken.ShowAsync().ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
            return success ? PentagramActionResult.Ok : PentagramActionResult.Failed;
        });

    /// <summary>
    /// Raises the rank of the errtel of a bag slot by one, for the Zen and the materials of its next rank (see
    /// <see cref="PentagramMixes.RankUpTo"/>). While the materials are off, a second errtel of the same kind, element and
    /// rank is used up instead. On success the errtel gets one option of the next place (chosen by the chances of the places
    /// and the options' weights) at level 0; what it needs is used up either way.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="bagSlot">The bag slot of the errtel to raise.</param>
    /// <param name="secondBagSlot">The bag slot of the second errtel; it counts only while the materials are off.</param>
    /// <param name="expectedTerms">The terms token the window showed, or <c>null</c> for no check.</param>
    /// <returns>The outcome.</returns>
    public static ValueTask<PentagramActionResult> RankUpErrtelAsync(Player player, byte bagSlot, byte secondBagSlot, uint? expectedTerms = null)
        => RunAsync(player, async () =>
        {
            if (Configuration(player) is not { } configuration)
            {
                return PentagramActionResult.Disabled;
            }

            if (player.Inventory?.GetItem(bagSlot) is not { } errtel || bagSlot < InventoryConstants.EquippableSlotsCount || !Pentagram.IsErrtel(errtel.Definition))
            {
                return PentagramActionResult.InvalidItem;
            }

            Item? second = null;
            if (!configuration.PentagramMaterialsEnabled)
            {
                second = player.Inventory.GetItem(secondBagSlot);
                if (bagSlot == secondBagSlot || secondBagSlot < InventoryConstants.EquippableSlotsCount || second is null || second.Definition != errtel.Definition)
                {
                    return PentagramActionResult.InvalidItem;
                }
            }

            if (!AtMixPlace(player, configuration))
            {
                return PentagramActionResult.WrongPlace;
            }

            var info = Pentagram.ReadErrtel(errtel);
            var secondInfo = second is null ? null : Pentagram.ReadErrtel(second);
            if (secondInfo is not null && (secondInfo.Element != info.Element || secondInfo.Options.Count != info.Options.Count))
            {
                return PentagramActionResult.ElementMismatch;
            }

            var terms = secondInfo is null
                ? PentagramData.RankUpTerms(configuration, bagSlot, info)
                : PentagramData.RankUpTerms(configuration, bagSlot, info, secondBagSlot, secondInfo);
            if (terms is not { } offered)
            {
                return PentagramActionResult.MaximumReached;
            }

            if (expectedTerms is { } shown && shown != offered.Token)
            {
                return PentagramActionResult.TermsChanged;
            }

            var zen = offered.Zen;
            if (player.Money < zen)
            {
                return PentagramActionResult.NotEnoughZen;
            }

            var taken = new TakenItems(player);
            if (second is not null)
            {
                await taken.TakeAsync([new ItemCostPieces(second, ItemCosts.PiecesOf(second))]).ConfigureAwait(false);
            }
            else if (await TakeMaterialsAsync(player, PentagramMixes.RankUpTo(configuration, info.Options.Count + 1)!.Materials).ConfigureAwait(false) is { } materials)
            {
                taken = materials;
            }
            else
            {
                return PentagramActionResult.MissingMaterials;
            }

            var success = NextRandom(10000) < offered.SuccessRate;
            var before = errtel.PentagramErrtels;
            if (success && PentagramData.PickRankUpOption(configuration, info, NextRandom) is { } chosen)
            {
                Pentagram.WriteErrtel(errtel, info with { Options = [.. info.Options, (chosen.Index, (byte)0)] });
            }

            // K3: what is used up goes into the errtel (a mix), so a bound one makes the errtel bound.
            BoundItemInheritance.BindResults(taken.Bound, [errtel], "ErrtelRankUp");
            player.TryRemoveMoney(zen);
            if (!await SaveAsync(player).ConfigureAwait(false))
            {
                errtel.PentagramErrtels = before;
                player.TryAddMoney(zen);
                await taken.GiveBackAsync().ConfigureAwait(false);
                return PentagramActionResult.SaveFailed;
            }

            await taken.ShowAsync().ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
            return success ? PentagramActionResult.Ok : PentagramActionResult.Failed;
        });

    /// <summary>Gets the pentagram settings when the system is on in this realm.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The configuration, or <c>null</c> when the system is off or this isn't a Season 9 realm.</returns>
    internal static SeasonNineSystemsConfiguration? Configuration(Player player)
        => SeasonNineSystemsPlugIn.Get(player.GameContext) is { } plugIn && plugIn.IsActive() && plugIn.Configuration is { PentagramEnabled: true } configuration
            ? configuration
            : null;

    // K3: the saved marker of an errtel slot of a pentagram: set while a bound errtel sits in it.
    internal static Guid SocketKey(Item pentagram, int slotIndex)
        => BoundItemInheritance.PendingKey($"PentagramSocket:{slotIndex}", pentagram.EnsureSerial());

    // An open trade or mix window puts the bag back as it was when it's canceled, so nothing may change meanwhile.
    private static ValueTask<PentagramActionResult> RunAsync(Player player, Func<ValueTask<PentagramActionResult>> action)
        => player.RunPersistenceExclusiveAsync(() => player.BackupInventory is null ? action() : ValueTask.FromResult(PentagramActionResult.Busy));

    // Errtels are mixed at the mix NPC when one is set, else in a safe zone.
    private static bool AtMixPlace(Player player, SeasonNineSystemsConfiguration configuration)
    {
        if (configuration.PentagramMixNpcNumber > 0)
        {
            return IsNearNpc(player, configuration.PentagramMixNpcNumber);
        }

        return player.CurrentMap is not { } map || map.Terrain.SafezoneMap[player.Position.X, player.Position.Y];
    }

    private static async ValueTask<bool> SaveAsync(Player player)
    {
        try
        {
            return await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Pentagram: the change of {Player} couldn't be saved.", player.Name);
            return false;
        }
    }
}
