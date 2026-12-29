// <copyright file="HnmoCommunityRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;

/// <summary>Handles community state requests (F5:14) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCommunityRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoCommunityRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C8AE6310-9629-144E-B7D1-297C948B2D9B")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoCommunityRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"items\":[]}";

    /// <inheritdoc />
    public byte Key => 0x14;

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

        await sender.InvokeViewPlugInAsync<IHnmoCommunityViewPlugIn>(v => v.ShowCommunityAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}
