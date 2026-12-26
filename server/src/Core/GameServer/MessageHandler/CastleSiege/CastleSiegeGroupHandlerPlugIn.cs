// <copyright file="CastleSiegeGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using Microsoft.Extensions.Logging;

/// <summary>The packets about the castle siege.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the log.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2438FBA6-4962-4BC7-8784-69F89AB53D8F")]
public class CastleSiegeGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory) : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The key of the group.</summary>
    internal const byte GroupKey = 0xB2;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
