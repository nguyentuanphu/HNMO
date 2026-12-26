// <copyright file="AddExperiencePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows gained experience to clients which know only 65535 points at once.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: each part tells the damage of the last hit.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.AddExperiencePlugIn_Name), Description = nameof(PlugInResources.AddExperiencePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CC400EDD-3540-4727-9B23-8C0DED4F0B00")]
public class AddExperiencePlugIn(RemotePlayer player) : IAddExperiencePlugIn
{
    /// <summary>Marks the number of the killed object. The client gets it even if nothing was killed.</summary>
    internal const ushort KilledMark = 0x8000;

    /// <inheritdoc />
    public async ValueTask AddExperienceAsync(int gainedExperience, IAttackable? killedObject, ExperienceType experienceType)
    {
        var id = (ushort)(killedObject.GetId(player) | KilledMark);
        var damage = GetLastDamage(killedObject);
        for (var rest = gainedExperience; rest > 0;)
        {
            var part = Math.Min(rest, ushort.MaxValue);
            await player.Connection.SendExperienceGainedAsync(id, (ushort)part, (ushort)Math.Min(damage, ushort.MaxValue)).ConfigureAwait(false);
            rest -= part;
        }
    }

    /// <summary>Gets the damage of the last hit.</summary>
    /// <param name="killed">What was killed.</param>
    /// <returns>The damage. Unconfirmed: health and shield together.</returns>
    internal static uint GetLastDamage(IAttackable? killed) => killed?.LastDeath is { Hit: var hit } ? hit.HealthDamage + hit.ShieldDamage : 0;
}
