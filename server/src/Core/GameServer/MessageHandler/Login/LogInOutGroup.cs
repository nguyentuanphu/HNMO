// <copyright file="LogInOutGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Login;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>The packets with which a player logs in and out.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the loggers.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.LogInOutGroup_Name), Description = nameof(PlugInResources.LogInOutGroup_Description), ResourceType = typeof(PlugInResources))]
[Guid("8590FE8B-2F75-4189-8972-ED8F63B8BF22")]
public class LogInOutGroup(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
    : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The code of the group.</summary>
    internal const byte GroupKey = 0xF1;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
