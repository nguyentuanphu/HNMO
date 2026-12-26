// <copyright file="DoppelgangerEnterRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameServer.MessageHandler.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for entering the Doppelganger event, while the player talks to its NPC.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DoppelgangerEnterRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.DoppelgangerEnterRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B21E6F93-4C7A-4D18-8E5B-9A30C2D7F615")]
[BelongsToGroup(MuHelperGroupHandler.GroupKey)]
public class DoppelgangerEnterRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly EnterDoppelgangerAction _action = new();

    /// <inheritdoc />
    public override byte Key => DoppelgangerEnterRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => DoppelgangerEnterRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter?.CharacterClass is null || player.OpenedNpc?.Definition.NpcWindow != NpcWindow.LugardDoppelgangerEntry)
        {
            return;
        }

        DoppelgangerEnterRequest message = packet;
        await this._action.TryEnterAsync(player, message.TicketItemSlot).ConfigureAwait(false);
    }
}
