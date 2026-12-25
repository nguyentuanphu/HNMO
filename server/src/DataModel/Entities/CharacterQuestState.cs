// <copyright file="CharacterQuestState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Keeps the progress state of a started quest.
/// It's only possible to have one quest of the same group active.
/// </summary>
public class CharacterQuestState
{
    /// <summary>
    /// Gets or sets the group.
    /// </summary>
    public short Group { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the game client action was performed.
    /// </summary>
    public bool ClientActionPerformed { get; set; }

    /// <summary>
    /// Gets or sets the last finished quest of the <see cref="Group"/>.
    /// </summary>
    public virtual QuestDefinition? LastFinishedQuest { get; set; }

    /// <summary>
    /// Gets or sets the numbers of all finished quests of the <see cref="Group"/> which can be done only once,
    /// separated by commas. Characters which finished quests before this list existed only have those which were
    /// finished since then, and the <see cref="LastFinishedQuest"/>.
    /// </summary>
    public string? FinishedQuestNumbers { get; set; }

    /// <summary>
    /// Gets or sets the active quest.
    /// </summary>
    public virtual QuestDefinition? ActiveQuest { get; set; }

    /// <summary>
    /// Gets or sets the requirement states for the current <see cref="ActiveQuest"/>.
    /// </summary>
    [MemberOfAggregate]
    public virtual ICollection<QuestMonsterKillRequirementState> RequirementStates { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString()
    {
        return $"#{this.Group}, Last finished: '{this.LastFinishedQuest?.Name}', Active: '{this.ActiveQuest?.Name}'";
    }
}