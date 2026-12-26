// <copyright file="GensGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Gens;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>The packets about the gens.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the loggers.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.GensGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.GensGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4D8B2E61-A3F7-4C09-B5D1-7E2A9C6F3B80")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class GensGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
    : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The code of the group.</summary>
    internal const byte GroupKey = 0xF8;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
