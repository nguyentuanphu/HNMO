// <copyright file="HnmoBugReportCommandHandlerPlugIn.cs" company="HNMO">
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
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles bug report commands (F5:54) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoBugReportCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoBugReportCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("33CD0EEA-D442-834B-9D4C-D5FE34D3561B")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoBugReportCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false,\"reports\":[]}";

    /// <inheritdoc />
    public byte Key => 0x54;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 6, 4096, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoBugReportCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Json, HnmoF5HandlerGuards.MaxC2JsonLength))
        {
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoBugReportViewPlugIn>(v => v.ShowBugReportsAsync(UnavailableJson)).ConfigureAwait(false);
    }
}
