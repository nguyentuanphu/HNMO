// <copyright file="HnmoWorldBossesActionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:0D world boss actions.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoWorldBossesActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoWorldBossesActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000002")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoWorldBossesActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"bosses\":[]}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x0D;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 4)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        if (sender.GameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<WorldBossesPlugIn>().FirstOrDefault() is not { } plugIn)
        {
            await sender.InvokeViewPlugInAsync<IHnmoWorldBossesViewPlugIn>(v => v.ShowWorldBossesAsync(UnavailableJson, true)).ConfigureAwait(false);
            return;
        }

        if (packet.Length < 5)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        var request = (HnmoWorldBossesActionRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Argument, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (request.Action == HnmoWorldBossesAction.HnmoWorldBossesActionType.ClaimRewards)
        {
            if (HnmoF5HandlerGuards.HasOfferedItems(sender))
            {
                var busy = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(busy, MessageType.BlueNormal)).ConfigureAwait(false);
            }
            else
            {
                var claimed = await plugIn.ClaimOwedAsync(sender).ConfigureAwait(false);
                var msg = claimed > 0
                    ? sender.GetText($"Claimed {claimed} world boss reward(s).", $"Đã nhận {claimed} phần thưởng boss thế giới.")
                    : sender.GetText("No world boss rewards available to claim.", "Hiện không có phần thưởng boss thế giới để nhận.");
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
            }
        }

        await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
    }
}
