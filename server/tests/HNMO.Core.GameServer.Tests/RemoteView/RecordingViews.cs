// <copyright file="RecordingViews.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.RemoteView;
using HNMO.Network;

/// <summary>Writes the calls of other views between the packets, so that a test sees the order.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Guid("B0C8C2B0-0F2E-4B65-93B5-5A6A4B7E0C11")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class RecordingViews(RemotePlayer player) : IShowShopsOfPlayersPlugIn, IAssignPlayersToGuildPlugIn, IShowSkillAnimationPlugIn
{
    private const byte Mark = 0xFF;

    /// <summary>Gets the connections of the players.</summary>
    public static ConditionalWeakTable<RemotePlayer, IConnection> Connections { get; } = [];

    /// <summary>Gets the text of a call.</summary>
    /// <param name="packet">The packet.</param>
    /// <returns>The text, or the code of a real packet.</returns>
    public static string Read(byte[] packet) => packet[0] == 0xC1 && packet[2] == Mark ? Encoding.UTF8.GetString(packet[3..]) : $"{packet[packet[0] == 0xC2 ? 3 : 2]:X2}";

    /// <inheritdoc />
    public ValueTask ShowShopsOfPlayersAsync(ICollection<Player> playersWithShop) => this.WriteAsync($"shops {Names(playersWithShop)}");

    /// <inheritdoc />
    public ValueTask AssignPlayerToGuildAsync(Player guildPlayer, bool appearsNew) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask AssignPlayersToGuildAsync(ICollection<Player> guildPlayers, bool appearsNew) => this.WriteAsync($"guild {Names(guildPlayers)} {appearsNew}");

    /// <inheritdoc />
    public ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, Skill skill, bool effectApplied) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, short skillNumber, bool effectApplied)
        => this.WriteAsync($"skill {skillNumber} {ReferenceEquals(attacker, target)} {effectApplied}");

    /// <inheritdoc />
    public ValueTask ShowComboAnimationAsync(IAttacker attacker, IAttackable? target) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask ShowNovaStartAsync(IAttacker attacker) => throw new NotSupportedException();

    private static string Names(IEnumerable<Player> players) => string.Join(',', players.Select(x => x.Name));

    private ValueTask WriteAsync(string text)
    {
        var connection = Connections.TryGetValue(player, out var known) ? known : throw new InvalidOperationException("The player is unknown.");
        return connection.SendAsync(() =>
        {
            byte[] packet = [0xC1, 0, Mark, .. Encoding.UTF8.GetBytes(text)];
            packet[1] = (byte)packet.Length;
            packet.CopyTo(connection.Output.GetSpan(packet.Length));
            return packet.Length;
        });
    }
}
