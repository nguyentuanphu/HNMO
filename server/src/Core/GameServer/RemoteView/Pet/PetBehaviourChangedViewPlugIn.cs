// <copyright file="PetBehaviourChangedViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Pet;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Pet;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows what a pet does from now on.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.PetBehaviourChangedViewPlugIn_Name), Description = nameof(PlugInResources.PetBehaviourChangedViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7402B7AA-1DCA-437A-A5D1-1B54C54EC0FC")]
public class PetBehaviourChangedViewPlugIn(RemotePlayer player) : IPetBehaviourChangedViewPlugIn
{
    private const ushort NoTarget = 0xFFFF;

    /// <inheritdoc />
    public ValueTask PetBehaviourChangedAsync(Item pet, PetBehaviour behaviour, IAttackable? target)
    {
        var mode = behaviour switch
        {
            PetBehaviour.AttackRandom => PetCommandMode.AttackRandom,
            PetBehaviour.AttackWithOwner => PetCommandMode.AttackWithOwner,
            PetBehaviour.AttackTarget => PetCommandMode.AttackTarget,
            _ => PetCommandMode.Normal,
        };
        return player.Connection.SendPetModeAsync(mode, target?.GetId(player) ?? NoTarget, pet.GetPetType());
    }
}
