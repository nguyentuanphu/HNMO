// <copyright file="HnmoLuckyNumberCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles lucky number commands (F5:34) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoLuckyNumberCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoLuckyNumberCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("75A7D8D4-675C-7C44-8648-3E79622C185E")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoLuckyNumberCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x34;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 9, 9, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoLuckyNumberCommandRef)packet.Span;
        if (HnmoF5HandlerGuards.GetStateListener<LuckyNumberPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        if ((byte)request.Action == 0 || request.Action == HnmoLuckyNumberCommand.HnmoLuckyNumberActionType.Request)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        switch (request.Action)
        {
            case HnmoLuckyNumberCommand.HnmoLuckyNumberActionType.Pick:
                if (request.Number > int.MaxValue)
                {
                    await plugIn.SendStateAsync(sender, true, new { result = "invalidNumber", textEn = "Number out of range.", textVi = "Số nằm ngoài phạm vi." }).ConfigureAwait(false);
                    return;
                }

                await plugIn.SubmitPickAsync(sender, (int)request.Number).ConfigureAwait(false);
                break;
            case HnmoLuckyNumberCommand.HnmoLuckyNumberActionType.ClaimOwed:
                var delivered = await plugIn.DeliverOwedJewelsAsync(sender).ConfigureAwait(false);
                await plugIn.SendStateAsync(
                    sender,
                    true,
                    new
                    {
                        result = delivered > 0 ? "claimedOwed" : "noneOwed",
                        delivered,
                        textEn = delivered > 0 ? $"Delivered {delivered} owed jewel reward(s)." : "No owed jewel rewards available.",
                        textVi = delivered > 0 ? $"Đã nhận {delivered} phần thưởng ngọc đang chờ." : "Không có phần thưởng ngọc đang chờ.",
                    }).ConfigureAwait(false);
                break;
            default:
                await plugIn.SendStateAsync(sender, true, new { result = "unsupportedAction", textEn = "Unsupported Lucky Number action.", textVi = "Thao tác Số May Mắn không được hỗ trợ." }).ConfigureAwait(false);
                break;
        }
    }
}
