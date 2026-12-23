// <copyright file="MainPacketHandlerPlugInContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.Core.PlugIns;
using HNMO.GameServer.RemoteView;
using Microsoft.Extensions.Logging;

/// <summary>The handlers which fit the client of one player.</summary>
public class MainPacketHandlerPlugInContainer : PacketHandlerPlugInContainer<IPacketHandlerPlugIn>
{
    /// <summary>Initializes a new instance of the <see cref="MainPacketHandlerPlugInContainer"/> class.</summary>
    /// <param name="clientVersionProvider">Knows the version of the client.</param>
    /// <param name="manager">The plug-ins.</param>
    /// <param name="loggerFactory">Makes the loggers.</param>
    public MainPacketHandlerPlugInContainer(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
        : base(clientVersionProvider, manager, loggerFactory)
    {
    }

    /// <summary>Handles a packet of the client. If nothing handles it, nothing happens.</summary>
    /// <param name="player">The player.</param>
    /// <param name="packet">The whole packet.</param>
    /// <returns>The task.</returns>
    public ValueTask HandlePacketAsync(RemotePlayer player, Memory<byte> packet) => base.HandlePacketAsync(player, packet);
}
