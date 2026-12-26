// <copyright file="UpdateRotationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;

/// <summary>Sends nothing: the client learns the rotation from the packets for walking and for actions.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateRotationPlugIn_Name), Description = nameof(PlugInResources.UpdateRotationPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2CE3BA17-FD67-4674-88C5-F29C83608310")]
public class UpdateRotationPlugIn : IUpdateRotationPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateRotationAsync() => ValueTask.CompletedTask;
}
