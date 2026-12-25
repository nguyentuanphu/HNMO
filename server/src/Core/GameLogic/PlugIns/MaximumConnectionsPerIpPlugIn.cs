// <copyright file="MaximumConnectionsPerIpPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Disconnects a client if there are too many from the same address.</summary>
/// <remarks>
/// Unconfirmed: it's checked when the client may log in, for each game server on its own; the clients on the same computer as the server don't count,
/// because those of the web come through it.
/// </remarks>
[Guid("2C779F5E-379E-4CE0-BFCC-CA6455D757B3")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MaximumConnectionsPerIpPlugIn_Name), Description = nameof(PlugInResources.MaximumConnectionsPerIpPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MaximumConnectionsPerIpPlugIn : IPlayerStateChangedPlugIn, ISupportCustomConfiguration<MaximumConnectionsPerIpPlugInConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public MaximumConnectionsPerIpPlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MaximumConnectionsPerIpPlugInConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState != PlayerState.Initial
            || currentState != PlayerState.LoginScreen
            || player is not IHasIpAddress { IpAddress: { } address }
            || (IPAddress.TryParse(address, out var parsed) && IPAddress.IsLoopback(parsed)))
        {
            return;
        }

        var maximum = (this.Configuration ??= new MaximumConnectionsPerIpPlugInConfiguration()).MaximumConnectionsPerIp;
        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        if (players.Count(x => x != player && x is IHasIpAddress other && other.IpAddress == address) >= maximum)
        {
            player.Logger.LogWarning("A client is disconnected, because there are {Maximum} others from its address.", maximum);
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }
}
