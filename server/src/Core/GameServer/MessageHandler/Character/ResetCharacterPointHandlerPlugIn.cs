// <copyright file="ResetCharacterPointHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles <c>C1 F2:00</c> NPC stat reset requests when the <see cref="NpcWindow.StatReInitializer"/> dialog is open.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetCharacterPointHandlerPlugIn_Name), Description = nameof(PlugInResources.ResetCharacterPointHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9F3A7B12-4C81-4E5D-9A20-6B1D8C4E5F02")]
public class ResetCharacterPointHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(8, 3.0);
    private readonly ResetStatsAction _action = new();

    /// <inheritdoc />
    public override byte Key => ResetCharacterPointRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => false;

    /// <inheritdoc />
    protected override int MinimumLength => ResetCharacterPointRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < ResetCharacterPointRequest.Length
            || packet.Span[3] != ResetCharacterPointRequest.SubCode
            || !this._limiter.TryTake(player))
        {
            return;
        }

        if (player.PlayerState.CurrentState != PlayerState.NpcDialogOpened
            || player.OpenedNpc?.Definition.NpcWindow != NpcWindow.StatReInitializer)
        {
            return;
        }

        if (player.Inventory?.EquippedItems.Any() is true)
        {
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(
                x => x.ShowMessageAsync(
                    player.GetText(
                        "Remove all equipped items before resetting stats.",
                        "Hãy tháo hết trang bị trước khi tẩy điểm."),
                    MessageType.BlueNormal)).ConfigureAwait(false);
            return;
        }

        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
        await this._action.ResetStatsAsync(player).ConfigureAwait(false);
    }
}
