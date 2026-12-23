// <copyright file="MasterSkillExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.DataModel.Configuration;

/// <summary>Knows the places of master skills.</summary>
public static class MasterSkillExtensions
{
    /// <summary>Gets the place of a skill in the tree which the client shows.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="characterClass">The class of the character.</param>
    /// <returns>The place from 1 to 106, or 0 if it has none.</returns>
    /// <remarks>Missing: the specification doesn't say which skill has which place, so for now none has one.</remarks>
    public static byte GetMasterSkillIndex(this Skill skill, CharacterClass characterClass) => 0;
}
