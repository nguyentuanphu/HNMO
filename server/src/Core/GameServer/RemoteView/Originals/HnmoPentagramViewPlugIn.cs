// <copyright file="HnmoPentagramViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends Pentagram state and elemental hit updates to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoPentagramViewPlugIn_Name), Description = nameof(PlugInResources.HnmoPentagramViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-000000000005")]
public class HnmoPentagramViewPlugIn(RemotePlayer player) : IHnmoPentagramViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowPentagramAsync(string json) => player.Connection.SendHnmoPentagramStateAsync(json);

    /// <inheritdoc />
    public ValueTask ShowElementalHitAsync(ushort targetId, int damage, byte element) => player.Connection.SendHnmoElementalHitAsync(targetId, (uint)Math.Max(0, damage), element);
}