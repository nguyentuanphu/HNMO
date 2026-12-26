// <copyright file="CastleSiegeTributeWithdrawResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether collected money was paid out.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeTributeWithdrawResultPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeTributeWithdrawResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6B84EE67-9FE7-4C69-BC54-FA72BE7E3D6A")]
public class CastleSiegeTributeWithdrawResultPlugIn(RemotePlayer player) : ICastleSiegeTributeWithdrawResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTributeWithdrawResultAsync(CastleSiegeRequestResult result, long amount)
        => player.Connection.SendCastleSiegeTributeWithdrawResponseAsync((byte)result, (ulong)Math.Max(0, amount));
}
