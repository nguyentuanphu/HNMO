// <copyright file="HnmoMissionsActionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles missions actions (F5:0A) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMissionsActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMissionsActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("36C5135E-1E2A-A540-A084-9382336FDB83")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoMissionsActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x0A;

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

        var request = (HnmoMissionsActionRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Argument, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        var argument = request.Argument.Trim();
        if (request.Action == HnmoMissionsAction.HnmoMissionsActionType.ClaimMission
            && argument.StartsWith("pass:", StringComparison.OrdinalIgnoreCase))
        {
            if (HnmoF5HandlerGuards.GetFeature<EngagementPlugIn>(sender) is { } engagement
                && int.TryParse(argument.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tier))
            {
                await engagement.ClaimMilestoneAsync(sender, tier).ConfigureAwait(false);
            }

            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<MissionsPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        switch (request.Action)
        {
            case HnmoMissionsAction.HnmoMissionsActionType.ClaimMission:
                await plugIn.ClaimMissionAsync(sender, argument).ConfigureAwait(false);
                break;
            case HnmoMissionsAction.HnmoMissionsActionType.EnterInvite:
                var login = sender.Account?.LoginName ?? string.Empty;
                var invitedOk = !string.IsNullOrWhiteSpace(argument) && plugIn.TryRegisterInvite(argument, login);
                var msg = invitedOk
                    ? sender.GetText("Invite code registered.", "Đã ghi nhận mã mời.")
                    : sender.GetText("Could not register invite code.", "Không thể ghi nhận mã mời.");
                await plugIn.SendStateAsync(sender, true, invitedOk, msg).ConfigureAwait(false);
                break;
            case HnmoMissionsAction.HnmoMissionsActionType.ClaimStreak:
                await plugIn.SendStateAsync(sender, true, false, sender.GetText("Streak bonuses are granted automatically when completing daily missions.", "Thưởng chuỗi ngày được tự động cộng khi hoàn thành nhiệm vụ ngày.")).ConfigureAwait(false);
                break;
            case HnmoMissionsAction.HnmoMissionsActionType.ClaimCalendar:
                await plugIn.SendStateAsync(sender, true, false, sender.GetText("Login calendar rewards are tracked automatically.", "Thưởng điểm danh được tự động ghi nhận.")).ConfigureAwait(false);
                break;
            default:
                await plugIn.SendStateAsync(sender, true, false, sender.GetText("Unsupported mission action.", "Thao tác nhiệm vụ không được hỗ trợ.")).ConfigureAwait(false);
                break;
        }
    }
}
