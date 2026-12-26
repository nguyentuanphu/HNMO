// <copyright file="PingResponseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;

/// <summary>Handles the answer to the question whether the client is still there. A stand-in for the file of HNMO, which stays as it is.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PingResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.PingResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("27A54C91-5F47-4B83-8C40-29B9D4715E01")]
public class PingResponseHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => 0x71;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        player.ReportAlive();
        return default;
    }
}
