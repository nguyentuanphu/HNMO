// <copyright file="QuestMonsterKillRequirementState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// The state of a requirement of a quest.
/// </summary>
public class QuestMonsterKillRequirementState
{
    /// <summary>Gets or sets the requirement.</summary>
    public virtual QuestMonsterKillRequirement? Requirement { get; set; }

    /// <summary>Gets or sets the number of kills.</summary>
    public int KillCount { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.KillCount}/{this.Requirement?.MinimumNumber} {this.Requirement?.Monster}";
}
