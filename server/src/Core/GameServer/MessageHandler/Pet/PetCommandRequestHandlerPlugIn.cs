// <copyright file="PetCommandRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Pet;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Tells the raven what it has to do.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PetCommandRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.PetCommandRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9C084343-72D2-4517-9267-4A270CB53146")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
public class PetCommandRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private const int NumberOfCommands = 120;

    private readonly SetPetBehaviourRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => PetCommandRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => PetCommandRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        PetCommandRequest message = packet;
        PetBehaviour? behaviour = ((byte)message.CommandMode % NumberOfCommands) switch
        {
            0 => PetBehaviour.Idle,
            1 => PetBehaviour.AttackRandom,
            2 => PetBehaviour.AttackWithOwner,
            3 => PetBehaviour.AttackTarget,
            _ => null,
        };
        if (behaviour is { } known)
        {
            await this._action.RequestChangeAsync(player, message.TargetId, known).ConfigureAwait(false);
        }
    }
}
