// <copyright file="MuHelperStatusUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether the helper plays and what it costs.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.MuHelperStatusUpdatePlugIn_Name), Description = nameof(PlugInResources.MuHelperStatusUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6F2E1E5F-D130-496A-B2B0-5D01BD001366")]
public class MuHelperStatusUpdatePlugIn(RemotePlayer player) : IMuHelperStatusUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask StartAsync() => player.Connection.SendMuHelperStatusUpdateAsync(false, (uint)player.MuHelper.LastPayment, false);

    /// <inheritdoc />
    public ValueTask StopAsync() => player.Connection.SendMuHelperStatusUpdateAsync(false, 0, true);

    /// <inheritdoc />
    public ValueTask ConsumeMoneyAsync(uint money) => player.Connection.SendMuHelperStatusUpdateAsync(true, money, false);
}
