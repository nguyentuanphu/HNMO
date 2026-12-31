// <copyright file="HnmoSkillRequirementsViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Character;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Sends what the skills ask (<c>C2 F5 7A</c>): per skill its number and level as 2 bytes, strength, agility, energy and
/// command as 4 bytes, all little endian.
/// </summary>
[PlugIn]
[Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.HnmoSkillRequirementsViewPlugIn_Name), Description = nameof(PlugInResources.HnmoSkillRequirementsViewPlugIn_Description))]
[Guid("2E9A6C54-81D7-4B3E-A60F-7C15D8E3B942")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public sealed class HnmoSkillRequirementsViewPlugIn : IHnmoSkillRequirementsViewPlugIn
{
    private const int HeaderSize = 5;
    private const int EntrySize = 20;

    private readonly RemotePlayer _player;

    /// <summary>Initializes a new instance of the <see cref="HnmoSkillRequirementsViewPlugIn"/> class.</summary>
    /// <param name="player">The remote player.</param>
    public HnmoSkillRequirementsViewPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public async ValueTask ShowSkillRequirementsAsync(IReadOnlyList<SkillRequirementValues> requirements)
    {
        if (this._player.Connection is not { } connection)
        {
            return;
        }

        var packet = Serialize(requirements);
        await connection.SendAsync(() =>
        {
            packet.CopyTo(connection.Output.GetSpan(packet.Length));
            return packet.Length;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the message.
    /// </summary>
    /// <param name="requirements">The requirements, one per skill.</param>
    /// <returns>The bytes of the message.</returns>
    internal static byte[] Serialize(IReadOnlyList<SkillRequirementValues> requirements)
    {
        var count = Math.Min(requirements.Count, (ushort.MaxValue - HeaderSize) / EntrySize);
        var packet = new byte[HeaderSize + (count * EntrySize)];
        packet[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1), (ushort)packet.Length);
        packet[3] = 0xF5;
        packet[4] = 0x7A;
        for (var i = 0; i < count; i++)
        {
            var entry = packet.AsSpan(HeaderSize + (i * EntrySize), EntrySize);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, (ushort)requirements[i].Number);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], (ushort)Math.Min(requirements[i].Level, ushort.MaxValue));
            BinaryPrimitives.WriteInt32LittleEndian(entry[4..], requirements[i].Strength);
            BinaryPrimitives.WriteInt32LittleEndian(entry[8..], requirements[i].Agility);
            BinaryPrimitives.WriteInt32LittleEndian(entry[12..], requirements[i].Energy);
            BinaryPrimitives.WriteInt32LittleEndian(entry[16..], requirements[i].Leadership);
        }

        return packet;
    }
}
