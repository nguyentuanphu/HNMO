// <copyright file="GensBattleZonePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Properties;

/// <summary>Lets only members into the battle zone of the gens, without a party, and counts their kills there.</summary>
[Guid("A7C2E915-3B48-4F6D-8E21-6D9B0F4C5A83")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GensBattleZonePlugIn_Name), Description = nameof(PlugInResources.GensBattleZonePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GensBattleZonePlugIn : IWarpGateEnteringPlugIn, IObjectAddedToMapPlugIn, IAttackableGotKilledPlugIn
{
    /// <inheritdoc />
    /// <remarks>Gates and the list of warps ask it before the price is paid. Missing: the teleport NPC and the teleport of a marriage, which don't exist yet, have to ask it too.</remarks>
    public ValueTask WarpGateEnteringAsync(WarpGateEnteringArgs args)
    {
        if (args is { Cancel: false, Player: { } player, Gate.Map: { } map }
            && GensRegister.IsBattleZone(player.GameContext, map.Number)
            && GensRegister.GetGens(player) == GensType.None)
        {
            args.Cancel = true;
            player.ShowMessage(() => PlayerMessage.GensBattleZoneMembersOnly);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is Player { Party: { } party } player
            && GensRegister.GetSettings(player.GameContext) is { AllowPartyInBattleZone: false } settings
            && settings.IsBattleZone(map.Definition.Number)
            && party.Remove(player))
        {
            player.ShowMessage(() => PlayerMessage.GensPartyLeftInBattleZone);
        }

        return default;
    }

    /// <inheritdoc />
    /// <remarks>The kill of a pet or a summoned monster counts for its owner.</remarks>
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
        => killed is Player victim && (killer as Player ?? killer.Owner as Player) is { } winner
            ? GensRegister.CountKillAsync(winner, victim)
            : default;
}
