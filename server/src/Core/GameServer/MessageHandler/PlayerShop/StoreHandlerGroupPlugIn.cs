// <copyright file="StoreHandlerGroupPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>The packets about the stores of players.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the loggers.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.StoreHandlerGroupPlugIn_Name), Description = nameof(PlugInResources.StoreHandlerGroupPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8C6DBAB0-FED6-4F4C-9924-6243FEB4E1F2")]
public class StoreHandlerGroupPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
    : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The code of the group.</summary>
    internal const byte GroupKey = 0x3F;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
