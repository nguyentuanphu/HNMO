// <copyright file="CastleSiegeNpcGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using Microsoft.Extensions.Logging;

/// <summary>The packets about the structures of the castle.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the log.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeNpcGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeNpcGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F40FD671-43DE-46B4-9527-F17B9A8A5A0D")]
public class CastleSiegeNpcGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory) : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The key of the group.</summary>
    internal const byte GroupKey = 0xB3;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
