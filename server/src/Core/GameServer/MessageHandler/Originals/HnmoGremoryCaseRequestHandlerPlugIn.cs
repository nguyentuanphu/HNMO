// <copyright file="HnmoGremoryCaseRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;

/// <summary>Handles F5:61 Gremory Case list requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGremoryCaseRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGremoryCaseRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000017")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoGremoryCaseRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string EmptyListJson = "{\"ok\":true,\"items\":[]}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x61;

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

        GremoryCaseSessionPlugIn.MarkLoaded(sender);
        var json = HnmoF5HandlerGuards.GetStateListener<GremoryCaseSessionPlugIn>(sender) is { } plugIn
            ? plugIn.BuildListJson(sender, sender.GameContext.Clock.UtcNow)
            : EmptyListJson;
        await sender.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowGremoryCaseListAsync(json)).ConfigureAwait(false);
    }
}
