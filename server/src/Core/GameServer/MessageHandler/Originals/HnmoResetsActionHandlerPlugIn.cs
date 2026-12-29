// <copyright file="HnmoResetsActionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:1F reset, relife, delegated auto-reset, and info actions.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoResetsActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoResetsActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000008")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoResetsActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x1F;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 5)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<ResetOptionsPlugIn>(sender) is not { } plugIn)
        {
            await sender.InvokeViewPlugInAsync<IHnmoResetsViewPlugIn>(v => v.ShowResetsAsync(UnavailableJson, true)).ConfigureAwait(false);
            return;
        }

        var action = ((HnmoResetsActionRef)packet.Span).Action;
        switch (action)
        {
            case HnmoResetsAction.HnmoResetsActionType.Reset:
                await this.HandleResetAsync(sender, plugIn).ConfigureAwait(false);
                break;

            case HnmoResetsAction.HnmoResetsActionType.Relife:
                await this.HandleRelifeAsync(sender, plugIn).ConfigureAwait(false);
                break;

            case HnmoResetsAction.HnmoResetsActionType.DelegatedOn:
            {
                var (_, msg) = await plugIn.SetDelegatedAsync(sender, true).ConfigureAwait(false);
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
                break;
            }

            case HnmoResetsAction.HnmoResetsActionType.DelegatedOff:
            {
                var (_, msg) = await plugIn.SetDelegatedAsync(sender, false).ConfigureAwait(false);
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
                break;
            }

            case HnmoResetsAction.HnmoResetsActionType.Info:
            {
                var info = plugIn.BuildInfoText(sender);
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(info, MessageType.BlueNormal)).ConfigureAwait(false);
                await plugIn.SendStateAsync(sender, true, true, info).ConfigureAwait(false);
                break;
            }

            default:
                await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
                break;
        }
    }

    private async ValueTask HandleResetAsync(Player sender, ResetOptionsPlugIn plugIn)
    {
        if (HnmoF5HandlerGuards.HasOfferedItems(sender))
        {
            var busy = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(busy, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, true, false, busy).ConfigureAwait(false);
            return;
        }

        var ok = await plugIn.TryResetAsync(sender, npc: null, isDelegated: false).ConfigureAwait(false);
        if (!ok && !sender.SavesDisabled)
        {
            var failed = sender.GetText("Reset requirements are not met.", "Chưa đủ điều kiện để reset.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(failed, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, true, false, failed).ConfigureAwait(false);
        }
    }

    private async ValueTask HandleRelifeAsync(Player sender, ResetOptionsPlugIn plugIn)
    {
        if (HnmoF5HandlerGuards.HasOfferedItems(sender))
        {
            var busy = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(busy, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, true, false, busy).ConfigureAwait(false);
            return;
        }

        var (_, msg) = await plugIn.RelifeAsync(sender).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(msg))
        {
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
        }
    }
}
