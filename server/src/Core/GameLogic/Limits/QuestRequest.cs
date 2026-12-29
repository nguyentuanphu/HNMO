// <copyright file="QuestRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The general conditions for selecting or starting a quest. The caller also has to check the rules of the realm.</summary>
public sealed record QuestRequest
{
    /// <summary>Gets a value indicating whether the quest exists.</summary>
    public bool Exists { get; init; }

    /// <summary>Gets a value indicating whether a quest of the same group is active.</summary>
    public bool HasActiveQuestInGroup { get; init; }

    /// <summary>Gets a value indicating whether the character has finished the quest before.</summary>
    public bool IsFinished { get; init; }

    /// <summary>Gets a value indicating whether the quest can be repeated.</summary>
    public bool IsRepeatable { get; init; }

    /// <summary>Gets the level of the character.</summary>
    public int Level { get; init; }

    /// <summary>Gets the lowest level.</summary>
    public int MinimumLevel { get; init; }

    /// <summary>Gets the highest level.</summary>
    public int MaximumLevel { get; init; }

    /// <summary>Gets the money of the player.</summary>
    public int Money { get; init; }

    /// <summary>Gets the money which the start costs.</summary>
    public int RequiredMoney { get; init; }

    private bool IsLevelInRange => this.Level >= this.MinimumLevel && (this.MaximumLevel <= 0 || this.Level <= this.MaximumLevel);

    private bool IsDoneForever => this.IsFinished && !this.IsRepeatable;

    /// <summary>Checks whether the quest can be selected.</summary>
    /// <returns>The answer.</returns>
    public QuestRequestResult CheckSelection() => this switch
    {
        { Exists: false } => QuestRequestResult.Refused,
        { HasActiveQuestInGroup: true } => QuestRequestResult.ShowActiveQuest,
        { IsDoneForever: true } or { IsLevelInRange: false } => QuestRequestResult.Refused,
        _ => QuestRequestResult.Allowed,
    };

    /// <summary>Checks whether the quest can be started.</summary>
    /// <returns>The answer.</returns>
    public QuestRequestResult CheckStart() => this switch
    {
        { Exists: false } or { IsLevelInRange: false } => QuestRequestResult.Refused,
        { HasActiveQuestInGroup: true } => QuestRequestResult.ShowActiveQuest,
        { IsDoneForever: true } => QuestRequestResult.Refused,
        _ when this.Money < this.RequiredMoney => QuestRequestResult.NotEnoughMoney,
        _ => QuestRequestResult.Allowed,
    };
}
