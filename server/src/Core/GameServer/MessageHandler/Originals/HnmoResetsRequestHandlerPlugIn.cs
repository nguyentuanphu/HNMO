// <copyright file="HnmoResetsRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles F5:1D reset state requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoResetsRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoResetsRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000007")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoResetsRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x1D;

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

        if (HnmoF5HandlerGuards.GetFeature<ResetOptionsPlugIn>(sender) is { } plugIn)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoResetsViewPlugIn>(v => v.ShowResetsAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}