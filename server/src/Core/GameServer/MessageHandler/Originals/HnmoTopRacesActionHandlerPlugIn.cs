// <copyright file="HnmoTopRacesActionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:19 top race actions.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoTopRacesActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoTopRacesActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000006")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoTopRacesActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"races\":[]}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x19;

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

        if (packet.Length >= 5)
        {
            var request = (HnmoTopRacesActionRef)packet.Span;
            if (!HnmoF5HandlerGuards.IsSafeText(request.Argument, HnmoF5HandlerGuards.MaxC1Length))
            {
                return;
            }
        }

        if (sender.GameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<TopRacesPlugIn>().FirstOrDefault() is { } plugIn)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoTopRacesViewPlugIn>(v => v.ShowTopRacesAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}