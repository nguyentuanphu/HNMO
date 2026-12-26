// <copyright file="LetterDeleteHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging;

/// <summary>Deletes a letter.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LetterDeleteHandlerPlugIn_Name), Description = nameof(PlugInResources.LetterDeleteHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3334483B-2DE2-47FF-8D74-7407D3DDF15F")]
public class LetterDeleteHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly LetterDeleteAction _action = new();

    /// <inheritdoc />
    public override byte Key => LetterDeleteRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => LetterDeleteRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (packet.Span[3] != 0)
        {
            player.Logger.LogWarning("{Player} deletes a letter in the unknown way {Kind}.", player.Name, packet.Span[3]);
            return;
        }

        if (player.SelectedCharacter?.Letters.ElementAtOrDefault(((LetterDeleteRequest)packet).LetterIndex) is { } letter)
        {
            await this._action.DeleteLetterAsync(player, letter).ConfigureAwait(false);
        }
    }
}
