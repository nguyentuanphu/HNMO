// <copyright file="LetterSendHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Network.Packets.ClientToServer;
using PlugInResources = HNMO.GameServer.Properties.PlugInResources;

/// <summary>Sends a letter.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LetterSendHandlerPlugIn_Name), Description = nameof(PlugInResources.LetterSendHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6D10D34D-BD20-4DCF-99EB-569D38EF1C1B")]
public class LetterSendHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private const int LengthWithId = 8;
    private const int NeededLength = 83;

    private readonly LetterSendAction _action = new();

    /// <inheritdoc />
    public override byte Key => LetterSendRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        LetterSendRequest message = packet;
        if (packet.Length < NeededLength)
        {
            var letterId = packet.Length < LengthWithId ? 0 : message.LetterId;
            await player.ShowBlueMessageAsync(() => PlayerMessage.LetterInvalid).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(x => x.LetterSendResultAsync(LetterSendSuccess.TryAgain, letterId)).ConfigureAwait(false);
            return;
        }

        await this._action.SendLetterAsync(player, message.Receiver, message.Message, message.Title, message.Rotation, message.Animation, message.LetterId).ConfigureAwait(false);
    }
}
