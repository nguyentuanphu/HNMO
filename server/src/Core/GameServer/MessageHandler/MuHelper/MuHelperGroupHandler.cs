// <copyright file="MuHelperGroupHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>The packets about the helper, the market and some events.</summary>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the loggers.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.MuHelperGroupHandler_Name), Description = nameof(PlugInResources.MuHelperGroupHandler_Description), ResourceType = typeof(PlugInResources))]
[Guid("F92D5B35-02C9-4C95-9A29-B4E4323B63A2")]
public class MuHelperGroupHandler(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
    : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The code of the group.</summary>
    internal const byte GroupKey = 0xBF;

    /// <inheritdoc />
    public override byte Key => GroupKey;
}
