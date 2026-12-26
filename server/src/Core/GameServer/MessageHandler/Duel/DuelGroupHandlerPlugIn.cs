// <copyright file="DuelGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>The packets about duels.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the loggers.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.DuelGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("88A8E1DB-C3EC-45A0-98F9-E9DA6F17373C")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
    : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The code of the group.</summary>
    internal const byte GroupKey = 0xAA;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
