// <copyright file="HnmoCatchupCapRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles catch-up cap state requests (F5:3C) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCatchupCapRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoCatchupCapRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("FA30759B-AC41-E34E-AFC9-5492CF19410F")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoCatchupCapRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false}";

    /// <inheritdoc />
    public byte Key => 0x3C;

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

        var json = HnmoF5HandlerGuards.GetFeature<CatchupLevelCapPlugIn>(sender)?.BuildStateJson(sender.GameContext) ?? UnavailableJson;
        await sender.InvokeViewPlugInAsync<IHnmoCatchupCapViewPlugIn>(v => v.ShowCatchupCapAsync(json, true)).ConfigureAwait(false);
    }
}
