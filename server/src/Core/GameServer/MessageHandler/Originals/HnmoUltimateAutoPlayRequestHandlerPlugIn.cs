// <copyright file="HnmoUltimateAutoPlayRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;

/// <summary>Handles F5:56 ultimate auto-play policy requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoUltimateAutoPlayRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoUltimateAutoPlayRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000013")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoUltimateAutoPlayRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"allowed\":false}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x56;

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

        await sender.InvokeViewPlugInAsync<IHnmoUltimateAutoPlayViewPlugIn>(v => v.ShowUltimateAutoPlayPolicyAsync(UnavailableJson)).ConfigureAwait(false);
    }
}