// <copyright file="HnmoWorldBossesRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;

/// <summary>Handles F5:0B world boss state requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoWorldBossesRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoWorldBossesRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000001")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoWorldBossesRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"bosses\":[]}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x0B;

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

        if (sender.GameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<WorldBossesPlugIn>().FirstOrDefault() is { } plugIn)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        await sender.InvokeViewPlugInAsync<IHnmoWorldBossesViewPlugIn>(v => v.ShowWorldBossesAsync(UnavailableJson, true)).ConfigureAwait(false);
    }
}