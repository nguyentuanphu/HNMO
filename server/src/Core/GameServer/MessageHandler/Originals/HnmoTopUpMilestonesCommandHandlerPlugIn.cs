// <copyright file="HnmoTopUpMilestonesCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:30 top-up milestone commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoTopUpMilestonesCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoTopUpMilestonesCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-00000000000C")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoTopUpMilestonesCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"result\":\"unavailable\",\"milestones\":[]}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x30;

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

        if (HnmoF5HandlerGuards.GetFeature<TopUpMilestonesPlugIn>(sender) is not { } plugIn)
        {
            await sender.InvokeViewPlugInAsync<IHnmoTopUpMilestonesViewPlugIn>(v => v.ShowTopUpMilestonesAsync(UnavailableJson, true)).ConfigureAwait(false);
            return;
        }

        if (packet.Length < 5)
        {
            await plugIn.SendStateAsync(sender).ConfigureAwait(false);
            return;
        }

        var request = (HnmoTopUpMilestonesCommandRef)packet.Span;
        var argument = request.Argument.Trim();
        if (!HnmoF5HandlerGuards.IsSafeText(argument, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        switch (request.Action)
        {
            case HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.Request:
                await plugIn.SendStateAsync(sender).ConfigureAwait(false);
                break;

            case HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.Claim:
                await this.HandleClaimAsync(sender, plugIn, argument).ConfigureAwait(false);
                break;

            case HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.TakeOwed:
                await this.HandleTakeOwedAsync(sender, plugIn).ConfigureAwait(false);
                break;

            default:
                await plugIn.SendStateAsync(sender, "invalid_action", "Unknown milestone action.", "Thao tác mốc nạp không hợp lệ.").ConfigureAwait(false);
                break;
        }
    }

    private async ValueTask HandleClaimAsync(Player sender, TopUpMilestonesPlugIn plugIn, string stepId)
    {
        if (HnmoF5HandlerGuards.HasOfferedItems(sender))
        {
            const string en = "Finish your trade or crafting window first.";
            const string vi = "Hãy đóng giao dịch hoặc máy Chaos trước.";
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(sender.GetText(en, vi), MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, "busy", en, vi).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrEmpty(stepId))
        {
            const string en = "Please select a milestone to claim.";
            const string vi = "Vui lòng chọn mốc nạp để nhận.";
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(sender.GetText(en, vi), MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, "invalid_request", en, vi).ConfigureAwait(false);
            return;
        }

        var ok = await sender.RunPersistenceExclusiveAsync(() => plugIn.TryClaimStepAsync(sender, stepId)).ConfigureAwait(false);
        var enMsg = ok ? "Milestone reward claimed." : "This milestone cannot be claimed yet.";
        var viMsg = ok ? "Đã nhận thưởng mốc nạp." : "Mốc nạp này chưa thể nhận.";
        await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(sender.GetText(enMsg, viMsg), MessageType.BlueNormal)).ConfigureAwait(false);
        await plugIn.SendStateAsync(sender, ok ? "claimed" : "refused", enMsg, viMsg).ConfigureAwait(false);
    }

    private async ValueTask HandleTakeOwedAsync(Player sender, TopUpMilestonesPlugIn plugIn)
    {
        if (HnmoF5HandlerGuards.HasOfferedItems(sender))
        {
            const string en = "Finish your trade or crafting window first.";
            const string vi = "Hãy đóng giao dịch hoặc máy Chaos trước.";
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(sender.GetText(en, vi), MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, "busy", en, vi).ConfigureAwait(false);
            return;
        }

        var claimed = await plugIn.TryTakeOwedAsync(sender).ConfigureAwait(false);
        var enMsg = claimed > 0 ? $"Claimed {claimed} owed milestone reward(s)." : "No owed milestone rewards available.";
        var viMsg = claimed > 0 ? $"Đã nhận {claimed} phần thưởng mốc nạp đang chờ." : "Không có phần thưởng mốc nạp đang chờ.";
        await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(sender.GetText(enMsg, viMsg), MessageType.BlueNormal)).ConfigureAwait(false);
        await plugIn.SendStateAsync(sender, claimed > 0 ? "claimed" : "empty", enMsg, viMsg).ConfigureAwait(false);
    }
}
