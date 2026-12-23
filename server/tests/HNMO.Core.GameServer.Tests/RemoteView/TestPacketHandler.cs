// <copyright file="TestPacketHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.MessageHandler;

/// <summary>Gives the packets with the code 0x90 to the test. The same handler serves all players.</summary>
[PlugIn]
[Guid("0B8B7C1B-6F0D-4E41-9D50-5C6E5B4C7F11")]
public class TestPacketHandler : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => 0x90;

    /// <summary>Gets what the tests do with a packet of a player.</summary>
    internal static ConditionalWeakTable<Player, Func<byte[], ValueTask>> Actions { get; } = [];

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
        => Actions.TryGetValue(player, out var action) ? action(packet.ToArray()) : default;
}
