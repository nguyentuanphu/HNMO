// <copyright file="ImperialGuardianGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>The packets about the event of the Imperial Guardian.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the loggers.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ImperialGuardianGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.ImperialGuardianGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5A91D3E7-4C28-4B6F-8E03-B7D2F19C6A54")]
public class ImperialGuardianGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
    : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The code of the group.</summary>
    internal const byte GroupKey = 0xF7;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
