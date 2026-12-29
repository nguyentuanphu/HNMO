// <copyright file="HnmoOnboardingActionHandlerPlugIn.cs" company="HNMO">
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
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:10 onboarding actions.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoOnboardingActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoOnboardingActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000004")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoOnboardingActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"steps\":[]}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x10;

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

        var argument = string.Empty;
        if (packet.Length >= 5)
        {
            var request = (HnmoOnboardingActionRef)packet.Span;
            if (!HnmoF5HandlerGuards.IsSafeText(request.Argument, HnmoF5HandlerGuards.MaxC1Length))
            {
                return;
            }

            argument = request.Argument;
        }

        if (HnmoF5HandlerGuards.GetFeature<OnboardingPlugIn>(sender) is { } plugIn)
        {
            if (!string.IsNullOrWhiteSpace(argument))
            {
                await plugIn.RecordClientEventAsync(sender, argument).ConfigureAwait(false);
            }

            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoOnboardingViewPlugIn>(v => v.ShowOnboardingAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}