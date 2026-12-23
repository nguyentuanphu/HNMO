// <copyright file="PlayerPacketHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.Core.PlugIns;
using HNMO.GameLogic;

/// <summary>The base of the handlers: it gives them the packet together with its player.</summary>
public abstract class PlayerPacketHandler : IPacketHandlerPlugInBase
{
    /// <inheritdoc />
    public abstract byte Key { get; }

    /// <inheritdoc />
    public virtual bool IsEncryptionExpected => false;

    /// <summary>Gets the length which a packet needs. A shorter one is ignored, because it lacks something.</summary>
    protected virtual int MinimumLength => 0;

    /// <inheritdoc />
    public ValueTask HandlePacketAsync(object player, Memory<byte> packet) => packet.Length < this.MinimumLength ? default : this.HandleAsync((Player)player, packet);

    /// <summary>Handles a packet.</summary>
    /// <param name="player">The player whose client has sent it.</param>
    /// <param name="packet">The whole packet.</param>
    /// <returns>The task.</returns>
    protected abstract ValueTask HandleAsync(Player player, Memory<byte> packet);
}
