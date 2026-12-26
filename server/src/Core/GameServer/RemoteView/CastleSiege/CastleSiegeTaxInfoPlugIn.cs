// <copyright file="CastleSiegeTaxInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the taxes and the collected money.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeTaxInfoPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeTaxInfoPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5B79A56E-1D22-4AC6-96CC-BAB269315490")]
public class CastleSiegeTaxInfoPlugIn(RemotePlayer player) : ICastleSiegeTaxInfoPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTaxInfoAsync(CastleSiegeRequestResult result, byte chaosTax, byte storeTax, long tributeMoney)
        => player.Connection.SendCastleSiegeTaxInfoResponseAsync((byte)result, chaosTax, storeTax, (ulong)Math.Max(0, tributeMoney));
}
