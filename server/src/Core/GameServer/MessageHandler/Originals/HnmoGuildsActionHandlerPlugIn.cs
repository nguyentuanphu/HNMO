// <copyright file="HnmoGuildsActionHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles guild progression actions (F5:13) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGuildsActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGuildsActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B881B153-D959-B949-BCC1-E73094BE5BC5")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoGuildsActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x13;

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

        var request = (HnmoGuildsActionRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Argument, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<GuildsPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        if (request.Action == HnmoGuildsAction.HnmoGuildsActionType.ClaimRewards)
        {
            if (HnmoF5HandlerGuards.HasOfferedItems(sender))
            {
                var busy = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(busy, MessageType.BlueNormal)).ConfigureAwait(false);
            }
            else
            {
                var inGuild = sender.GuildStatus is { GuildId: > 0 };
                var hasOwed = sender.Account is { } acc && plugIn.HasOwedRewards(acc.LoginName);
                if (!inGuild && !hasOwed)
                {
                    var notInGuild = sender.GetText("You are not in a guild.", "Bạn chưa gia nhập bang hội.");
                    await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(notInGuild, MessageType.BlueNormal)).ConfigureAwait(false);
                }
                else
                {
                    var claimed = await plugIn.ClaimRewardsAsync(sender).ConfigureAwait(false);
                    if (inGuild)
                    {
                        await plugIn.RefreshPlayerBuffAsync(sender).ConfigureAwait(false);
                    }

                    var message = claimed > 0
                        ? sender.GetText($"Claimed {claimed} guild reward(s).", $"Đã nhận {claimed} phần thưởng bang hội.")
                        : sender.GetText("No pending guild rewards; blessings refreshed.", "Không có phần thưởng bang hội chờ nhận; đã làm mới phúc lợi.");
                    await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(message, MessageType.BlueNormal)).ConfigureAwait(false);
                }
            }
        }

        await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
    }
}
