// <copyright file="SyncSkillCooldownsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views.Character;
using HNMO.Network;
using HNMO.PlugIns;

/// <summary>
/// Sends active Realm skill cooldowns (<c>C2 F5 62</c>) to Web and Desktop clients when entering the world.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SyncSkillCooldownsPlugIn_Name), Description = nameof(PlugInResources.SyncSkillCooldownsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4C73E1C8-52B4-4F0F-9D9E-3D8E6E470062")]
public class SyncSkillCooldownsPlugIn : ISyncSkillCooldownsPlugIn
{
    internal const byte GroupCode = 0xF5;
    internal const byte SubCode = 0x62;

    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="SyncSkillCooldownsPlugIn"/> class.
    /// </summary>
    /// <param name="player">The remote player.</param>
    public SyncSkillCooldownsPlugIn(RemotePlayer player) => this._player = player;

    /// <summary>
    /// Serializes an active cooldown list into the <c>C2 F5 62</c> JSON packet payload.
    /// </summary>
    internal static string SerializePayload(IReadOnlyList<RealmSkillCooldowns.ActiveCooldownEntry> cooldowns)
    {
        var tuples = cooldowns.Select(c => new[] { (int)c.SkillNumber, c.RemainingMs, c.TotalMs }).ToArray();
        return JsonSerializer.Serialize(new { c = tuples });
    }

    /// <inheritdoc />
    public async ValueTask SyncSkillCooldownsAsync(IReadOnlyList<RealmSkillCooldowns.ActiveCooldownEntry> cooldowns)
    {
        var connection = this._player.Connection;
        if (connection is null)
        {
            return;
        }

        var json = SerializePayload(cooldowns);
        var jsonByteCount = Encoding.UTF8.GetByteCount(json);
        var totalLength = 5 + jsonByteCount + 1;
        if (totalLength > ushort.MaxValue)
        {
            return;
        }

        int Write()
        {
            var span = connection.Output.GetSpan(totalLength)[..totalLength];
            span[0] = 0xC2;
            span[1] = (byte)(totalLength >> 8);
            span[2] = (byte)(totalLength & 0xFF);
            span[3] = GroupCode;
            span[4] = SubCode;
            Encoding.UTF8.GetBytes(json, span[5..^1]);
            span[^1] = 0;
            return totalLength;
        }

        await connection.SendAsync(Write).ConfigureAwait(false);
    }
}
