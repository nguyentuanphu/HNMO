// <copyright file="SkillListViewPlugInClassicBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the skills of a character to clients which know only 256 skills.</summary>
/// <param name="player">The player.</param>
public abstract class SkillListViewPlugInClassicBase(RemotePlayer player) : SkillListViewPlugInBase(player)
{
    /// <summary>Gets a skill as the client knows it.</summary>
    /// <param name="number">The number of the skill.</param>
    /// <returns>Unconfirmed: the number in the first byte, and the level 0 in the second one.</returns>
    protected static ushort GetNumberAndLevel(ushort number) => (ushort)(number << 8);

    /// <inheritdoc />
    protected override ValueTask SendListAsync(ushort[] numbers) => this.Player.Connection.SendPacketAsync(SkillListUpdate075Ref.GetRequiredSize(numbers.Length), data =>
    {
        var packet = new SkillListUpdate075Ref(data) { Count = (byte)numbers.Length };
        for (var i = 0; i < numbers.Length; i++)
        {
            var entry = packet[i];
            (entry.SkillIndex, entry.SkillNumberAndLevel) = ((byte)i, GetNumberAndLevel(numbers[i]));
        }
    });
}
