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

        if (HnmoF5HandlerGuards.GetFeature<TopUpMilestonesPlugIn>(sender) is { } plugIn)
        {
            await plugIn.SendStateAsync(sender).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoTopUpMilestonesViewPlugIn>(v => v.ShowTopUpMilestonesAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}