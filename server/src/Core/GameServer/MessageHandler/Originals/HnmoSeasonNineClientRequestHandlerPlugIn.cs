// <copyright file="HnmoSeasonNineClientRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles F5:58 Season 9 client state requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoSeasonNineClientRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoSeasonNineClientRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000014")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoSeasonNineClientRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string EnabledJson = "{\"enabled\":true,\"season\":9}";
    private const string DisabledJson = "{\"enabled\":false}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x58;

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

        var active = HnmoF5HandlerGuards.GetFeature<SeasonNineSystemsPlugIn>(sender)?.IsActiveFor(sender) is true;
        var json = active ? EnabledJson : DisabledJson;
        await sender.InvokeViewPlugInAsync<IHnmoSeasonNineClientViewPlugIn>(v => v.ShowSeasonNineClientStateAsync(json)).ConfigureAwait(false);
    }
}