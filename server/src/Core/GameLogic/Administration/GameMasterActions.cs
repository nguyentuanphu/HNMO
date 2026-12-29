// <copyright file="GameMasterActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <summary>What an administrator can do with a player who is in the game.</summary>
public static class GameMasterActions
{
    /// <summary>The shortest time of an effect, in seconds.</summary>
    public const int MinimumBuffSeconds = 10;

    /// <summary>The longest time of an effect, in seconds: one day.</summary>
    public const int MaximumBuffSeconds = 24 * 60 * 60;

    internal static readonly GameServerAdminResult NotInGame = Fail("The character isn't in the game.");

    /// <summary>Gives a character another level.</summary>
    /// <param name="player">The player.</param>
    /// <param name="level">The level.</param>
    /// <param name="master">If set to <c>true</c>, it's the master level.</param>
    /// <returns>The result.</returns>
    public static async ValueTask<GameServerAdminResult> SetLevelAsync(Player player, int level, bool master)
    {
        ArgumentNullException.ThrowIfNull(player);
        var rules = player.GameContext.Leveling.Rules;
        var maximum = master
            ? SeasonNineSystemsPlugIn.GetEffectiveMasterLevelCap(player, rules.MaximumMasterLevel)
            : rules.MaximumLevel;
        if (level < 1 || level > maximum)
        {
            return Fail($"The level has to be between 1 and {maximum}.");
        }

        if (player.IsLeaving)
        {
            return NotInGame;
        }

        await player.SetLevelAsync(level, master).ConfigureAwait(false);
        return GameServerAdminResult.Success;
    }

    /// <summary>Moves a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="x">The x-coordinate.</param>
    /// <param name="y">The y-coordinate.</param>
    /// <returns>The result.</returns>
    public static async ValueTask<GameServerAdminResult> TeleportAsync(Player player, ushort mapNumber, byte x, byte y)
    {
        ArgumentNullException.ThrowIfNull(player);
        var context = player.GameContext;
        if (context.Configuration.Maps.FirstOrDefault(map => map.Number == mapNumber) is not { } definition || !context.CharacterRules.IsMapAllowed(context.Realm, definition))
        {
            return Fail("The map isn't available.");
        }

        if (player.IsLeaving)
        {
            return NotInGame;
        }

        return await player.WarpToAsync(new() { Map = definition, X1 = x, X2 = x, Y1 = y, Y2 = y }).ConfigureAwait(false)
            ? GameServerAdminResult.Success
            : Fail("The player can't go there now.");
    }

    /// <summary>Puts a new item into the bag of a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">What the item is like.</param>
    /// <returns>The result.</returns>
    /// <remarks>It's noted who gives it and why before the item is in the bag. If something goes wrong then, the note has no item.</remarks>
    public static async ValueTask<GameServerAdminResult> GiveItemAsync(Player player, ItemSpecification item)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);
        var context = player.GameContext;
        if (GameMasterItemFactory.FindDefinition(context, item) is not { } definition)
        {
            return Fail("The item doesn't exist.");
        }

        if (!GameMasterItemFactory.IsValid(definition, item))
        {
            return Fail("The item can't have these values.");
        }

        var values = GameMasterItemFactory.CreateNewItem(context, definition, item);
        var note = item with { GrantedBy = string.IsNullOrWhiteSpace(item.GrantedBy) ? "unknown" : item.GrantedBy, GrantReason = item.GrantReason ?? string.Empty };
        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.IsLeaving)
            {
                return NotInGame;
            }

            if (await TryKeepAsync(player, values, x => context.ChatRules.NoteGrantedItemAsync(player, x, note)).ConfigureAwait(false) is not { } stored)
            {
                return Fail("The bag has no room for this item.");
            }

            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(stored));
            ItemExpirySender.QueueItemExpiry(player, stored);
            return GameServerAdminResult.Success;
        }).ConfigureAwait(false);
    }

    /// <summary>Begins an effect.</summary>
    /// <param name="player">The player.</param>
    /// <param name="effectNumber">The number of the effect.</param>
    /// <param name="durationSeconds">How long it lasts, in seconds.</param>
    /// <returns>The result.</returns>
    /// <remarks>The chance of the effect doesn't count. A time out of the limits is refused, not changed.</remarks>
    public static async ValueTask<GameServerAdminResult> ApplyBuffAsync(Player player, short effectNumber, int durationSeconds)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (durationSeconds is < MinimumBuffSeconds or > MaximumBuffSeconds)
        {
            return Fail($"The duration has to be between {MinimumBuffSeconds} and {MaximumBuffSeconds} seconds.");
        }

        if (effectNumber is < 0 or > MagicEffectsList.MaximumNumber || player.GameContext.Configuration.MagicEffects.FirstOrDefault(x => x.Number == effectNumber) is not { } definition)
        {
            return Fail("The effect doesn't exist.");
        }

        if (player.IsLeaving)
        {
            return NotInGame;
        }

        if (!player.IsAlive)
        {
            return Fail("The character is dead.");
        }

        if (player.CreateOwnEffect(definition, TimeSpan.FromSeconds(durationSeconds)) is not { PowerUps.Count: > 0 } effect)
        {
            return Fail("The effect changes nothing. Choose another one.");
        }

        await player.MagicEffectList.RemoveEffectAsync(effect.Id).ConfigureAwait(false);
        await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        return GameServerAdminResult.Success;
    }

    /// <summary>Ends all effects which would end by themselves some time, also the harmful ones.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The result.</returns>
    public static async ValueTask<GameServerAdminResult> ClearBuffsAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.IsLeaving)
        {
            return NotInGame;
        }

        await player.MagicEffectList.ClearTimedEffectsAsync().ConfigureAwait(false);
        return GameServerAdminResult.Success;
    }

    /// <summary>Makes the result of something which didn't work.</summary>
    /// <param name="error">Why.</param>
    /// <returns>The result.</returns>
    internal static GameServerAdminResult Fail(string error) => new(false, error);

    /// <summary>Stores an item in the bag. Nothing stays behind if its place was taken meanwhile.</summary>
    /// <param name="player">The player, who has its turn to change stored data.</param>
    /// <param name="values">What the item is like.</param>
    /// <param name="prepare">Gets the item, with its serial number, before it's in the bag. Not called without room.</param>
    /// <returns>The stored item; <c>null</c> if there is no room.</returns>
    internal static async ValueTask<Item?> TryKeepAsync(Player player, TemporaryItem values, Func<Item, ValueTask>? prepare = null)
    {
        if (player.Inventory is not { } inventory || inventory.CheckInvSpace(values) is null)
        {
            return null;
        }

        var item = player.CreateStoredItem(values);
        var isKept = false;
        try
        {
            if (prepare is not null)
            {
                item.EnsureSerial();
                await prepare(item).ConfigureAwait(false);
            }

            isKept = await inventory.AddItemAsync(item).ConfigureAwait(false);
        }
        finally
        {
            if (!isKept)
            {
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            }
        }

        return isKept ? item : null;
    }
}
