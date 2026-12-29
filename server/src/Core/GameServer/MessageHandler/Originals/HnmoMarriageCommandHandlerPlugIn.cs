// <copyright file="HnmoMarriageCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles marriage commands (F5:36) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMarriageCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMarriageCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("76940EAC-8186-1540-B707-86C69455A64B")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoMarriageCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x36;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 53, 53, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoMarriageCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Argument, 48))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<MarriagePlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        switch (request.Action)
        {
            case 0 or HnmoMarriageCommand.HnmoMarriageActionType.Request:
                await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
                break;
            case HnmoMarriageCommand.HnmoMarriageActionType.Propose:
                await plugIn.ProposeAsync(sender, request.Argument).ConfigureAwait(false);
                break;
            case HnmoMarriageCommand.HnmoMarriageActionType.Accept:
                await plugIn.AcceptAsync(sender).ConfigureAwait(false);
                break;
            case HnmoMarriageCommand.HnmoMarriageActionType.Decline:
                await plugIn.DeclineAsync(sender).ConfigureAwait(false);
                break;
            case HnmoMarriageCommand.HnmoMarriageActionType.Divorce:
                await plugIn.DivorceAsync(sender).ConfigureAwait(false);
                break;
            case HnmoMarriageCommand.HnmoMarriageActionType.SetTitle:
                await plugIn.SetTitleAsync(sender, request.Argument).ConfigureAwait(false);
                break;
            case HnmoMarriageCommand.HnmoMarriageActionType.TeleportToSpouse:
                await plugIn.TeleportToSpouseAsync(sender).ConfigureAwait(false);
                break;
            default:
                await plugIn.SendStateAsync(sender, true, false, sender.GetText("Unsupported marriage action.", "Thao tác kết hôn không được hỗ trợ.")).ConfigureAwait(false);
                break;
        }
    }
}
