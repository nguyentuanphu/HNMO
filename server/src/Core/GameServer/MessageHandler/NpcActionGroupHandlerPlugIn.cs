// <copyright file="NpcActionGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>The packets with which a player asks an NPC to do something.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the loggers.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.NpcActionGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.NpcActionGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("519874CB-734D-4061-9FCF-96B833250436")]
public class NpcActionGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
    : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The code of the group.</summary>
    internal const byte GroupKey = 0xD0;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
