// <copyright file="HnmoVaultPageCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:4E vault page commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoVaultPageCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoVaultPageCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000012")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoVaultPageCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"success\":false,\"message\":\"unavailable\"}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x4E;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 6)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var request = (HnmoVaultPageCommandRef)packet.Span;
        if (HnmoF5HandlerGuards.GetFeature<MultiVaultPlugIn>(sender) is { } plugIn)
        {
            var arg = request.Action switch
            {
                1 => (request.Page + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                2 => "buy",
                _ => string.Empty,
            };
            await plugIn.HandleCommandAsync(sender, arg).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoVaultPageViewPlugIn>(v => v.ShowVaultPagesAsync(UnavailableJson)).ConfigureAwait(false);
    }
}