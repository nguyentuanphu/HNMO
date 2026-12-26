// <copyright file="PetAttackViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Pet;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Pet;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the attack of a pet.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.PetAttackViewPlugIn_Name), Description = nameof(PlugInResources.PetAttackViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1796C164-ABB8-4AD5-89E2-EA905D20036D")]
public class PetAttackViewPlugIn(RemotePlayer player) : IPetAttackViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowPetAttackAnimationAsync(IIdentifiable owner, Item pet, IAttackable target, PetAttackType attackType)
    {
        var type = attackType == PetAttackType.SingleTarget ? PetAttack.PetSkillType.SingleTarget : PetAttack.PetSkillType.Range;
        return player.Connection.SendPetAttackAsync(type, owner.GetId(player), target.GetId(player), pet.GetPetType());
    }
}
