// <copyright file="HnmoMissionsRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;

/// <summary>Handles missions state requests (F5:08) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMissionsRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMissionsRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("601637DF-64EB-CE4F-A49B-8CDDCB384A5B")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoMissionsRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x08;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 4, 4, this.RateLimiter, out var sender))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<MissionsPlugIn>(sender) is { } plugIn)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
        }

        if (HnmoF5HandlerGuards.GetFeature<EngagementPlugIn>(sender) is { Configuration.DailyQuestsEnabled: true } engagement)
        {
            await engagement.SendMissionWindowAsync(sender, true).ConfigureAwait(false);
        }
    }
}
