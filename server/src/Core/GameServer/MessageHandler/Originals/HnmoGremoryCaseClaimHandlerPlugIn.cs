// <copyright file="HnmoGremoryCaseClaimHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles F5:63 Gremory Case claim requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGremoryCaseClaimHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGremoryCaseClaimHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000018")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoGremoryCaseClaimHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string NotLoadedJson = "{\"ok\":false,\"error\":\"not_loaded\"}";
    private const string UnavailableJson = "{\"ok\":false,\"error\":\"unavailable\"}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x63;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 24)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var json = GremoryCaseSessionPlugIn.IsLoaded(sender) ? UnavailableJson : NotLoadedJson;
        await sender.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowGremoryCaseClaimResultAsync(json)).ConfigureAwait(false);
    }
}