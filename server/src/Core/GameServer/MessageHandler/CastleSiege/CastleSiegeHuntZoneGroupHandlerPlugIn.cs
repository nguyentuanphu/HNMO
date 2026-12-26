// <copyright file="CastleSiegeHuntZoneGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using Microsoft.Extensions.Logging;

/// <summary>The packets about the owner of the castle and its hunting zone.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the log.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeHuntZoneGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeHuntZoneGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("87916020-23B1-494A-AC41-58AF2BB19DE1")]
public class CastleSiegeHuntZoneGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory) : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The key of the group.</summary>
    internal const byte GroupKey = 0xB9;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
