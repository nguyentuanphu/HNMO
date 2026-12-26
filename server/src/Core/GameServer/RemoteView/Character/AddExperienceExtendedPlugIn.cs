// <copyright file="AddExperienceExtendedPlugIn.cs" company="HNMO">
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

/// <summary>Shows gained experience to extended clients, all of it at once.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.AddExperienceExtendedPlugIn_Name), Description = nameof(PlugInResources.AddExperienceExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2C5AAEF1-47C9-498F-B3C1-D0F1B9AF0496")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class AddExperienceExtendedPlugIn(RemotePlayer player) : IAddExperiencePlugIn
{
    /// <inheritdoc />
    public ValueTask AddExperienceAsync(int gainedExperience, IAttackable? killedObject, ExperienceType experienceType) => player.Connection.SendExperienceGainedExtendedAsync(
        GetResult(experienceType),
        (uint)Math.Max(0, gainedExperience),
        AddExperiencePlugIn.GetLastDamage(killedObject),
        killedObject is null ? (ushort)0 : (ushort)(killedObject.GetId(player) | AddExperiencePlugIn.KilledMark),
        (killedObject?.LastDeath?.Killer as IIdentifiable).GetId(player));

    private static ExperienceGainedExtended.AddResult GetResult(ExperienceType type) => type switch
    {
        ExperienceType.Normal => ExperienceGainedExtended.AddResult.Normal,
        ExperienceType.Master => ExperienceGainedExtended.AddResult.Master,
        ExperienceType.MaxLevelReached => ExperienceGainedExtended.AddResult.MaxLevelReached,
        ExperienceType.MaxMasterLevelReached => ExperienceGainedExtended.AddResult.MaxMasterLevelReached,
        ExperienceType.MonsterLevelTooLowForMasterExperience => ExperienceGainedExtended.AddResult.MonsterLevelTooLowForMasterExperience,
        _ => ExperienceGainedExtended.AddResult.Undefined,
    };
}
