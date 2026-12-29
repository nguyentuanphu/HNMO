// <copyright file="CharacterQuestState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// The state of the quests of a character.
/// </summary>
public class CharacterQuestState
{
    /// <summary>Gets or sets the group.</summary>
    public short Group { get; set; }

    /// <summary>Gets or sets a value indicating whether the action of the client was performed.</summary>
    public bool ClientActionPerformed { get; set; }

    /// <summary>Gets or sets the serialized list of finished quest numbers in this group.</summary>
    public string? FinishedQuestNumbers { get; set; }

    /// <summary>Gets or sets the last finished quest.</summary>
    public virtual QuestDefinition? LastFinishedQuest { get; set; }

    /// <summary>Gets or sets the active quest.</summary>
    public virtual QuestDefinition? ActiveQuest { get; set; }

    /// <summary>Gets the states of the requirements.</summary>
    [MemberOfAggregate]
    public virtual ICollection<QuestMonsterKillRequirementState> RequirementStates { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => $"#{this.Group}, Last finished: '{this.LastFinishedQuest?.Name}', Active: '{this.ActiveQuest?.Name}'";
}
