// <copyright file="HnmoAccountSafetyRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;

/// <summary>Handles account safety state requests (F5:20) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoAccountSafetyRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoAccountSafetyRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D2307E81-4E04-3C42-B917-2C6E35B638C0")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoAccountSafetyRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x20;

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

        if (HnmoF5HandlerGuards.GetFeature<AccountSafetyPlugIn>(sender) is { } plugIn)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
        }
    }
}
