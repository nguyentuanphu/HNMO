// <copyright file="PetCommandRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Pet;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Tells the raven what it has to do.</summary>
/// <remarks>Unconfirmed: the numbers 2 and 3. The packets name them the other way round.</remarks>
[PlugIn]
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
            2 => PetBehaviour.AttackTarget,
            3 => PetBehaviour.AttackWithOwner,
            _ => null,
        };
        if (behaviour is { } known)
        {
            await this._action.RequestChangeAsync(player, message.TargetId, known).ConfigureAwait(false);
        }
    }
}
