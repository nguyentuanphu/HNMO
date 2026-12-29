// <copyright file="HnmoCustomRanksCommandHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles custom ranks commands (F5:48) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCustomRanksCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoCustomRanksCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C7108381-A22C-5A49-8EA1-A90BE9DCB4BC")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoCustomRanksCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Action value requesting a state refresh.</summary>
    internal const byte ActionRequest = 1;

    /// <summary>Action value selecting an unlocked custom rank.</summary>
    internal const byte ActionSelect = 2;

    /// <inheritdoc />
    public byte Key => 0x48;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 5, 255, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoCustomRanksCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.RankId, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<CustomRanksPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        switch (request.Action)
        {
            case 0 or ActionRequest:
                await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
                break;
            case ActionSelect:
                await plugIn.SelectRankAsync(sender, request.RankId).ConfigureAwait(false);
                break;
            default:
                await plugIn.SendStateAsync(sender, true, false, sender.GetText("Unsupported custom rank action.", "Thao tác danh hiệu không được hỗ trợ.")).ConfigureAwait(false);
                break;
        }
    }
}
