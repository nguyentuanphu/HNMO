// <copyright file="CastleSiegeMachineGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using Microsoft.Extensions.Logging;

/// <summary>The packets about the machines of the castle siege.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the log.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeMachineGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeMachineGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C517DA3B-C4EB-4807-9D7C-AED3CB396A38")]
public class CastleSiegeMachineGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory) : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The key of the group.</summary>
    internal const byte GroupKey = 0xB7;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
