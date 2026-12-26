// <copyright file="SkillListViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the skills of a character.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the level of each skill is 0, because only master skills have levels.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.SkillListViewPlugIn_Name), Description = nameof(PlugInResources.SkillListViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E67BB791-5BE7-4CC8-B2C9-38E86158A356")]
[MinimumClient(3, 0, ClientLanguage.Invariant)]
public class SkillListViewPlugIn(RemotePlayer player) : SkillListViewPlugInBase(player)
{
    /// <inheritdoc />
    protected override ValueTask SendAddedAsync(byte index, ushort number) => this.Player.Connection.SendSkillAddedAsync(index, number, 0);

    /// <inheritdoc />
    protected override ValueTask SendRemovedAsync(byte index, ushort number) => this.Player.Connection.SendSkillRemovedAsync(index, number);

    /// <inheritdoc />
    protected override ValueTask SendListAsync(ushort[] numbers) => this.Player.Connection.SendPacketAsync(SkillListUpdateRef.GetRequiredSize(numbers.Length), data =>
    {
        var packet = new SkillListUpdateRef(data) { Count = (byte)numbers.Length };
        for (var i = 0; i < numbers.Length; i++)
        {
            var entry = packet[i];
            (entry.SkillIndex, entry.SkillNumber) = ((byte)i, numbers[i]);
        }
    });
}
