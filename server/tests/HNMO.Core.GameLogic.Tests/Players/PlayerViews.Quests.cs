// <copyright file="PlayerViews.Quests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.Views.Quest;

/// <summary>What the client is told about quests.</summary>
internal sealed partial class PlayerViews : IQuestProgressPlugIn, IQuestStepInfoPlugIn, IQuestStartedPlugIn, IQuestCancelledPlugIn, IQuestCompletionResponsePlugIn,
    ILegacyQuestRewardPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowQuestProgressAsync(QuestDefinition quest, bool wasProgressionRequested) => this.Write($"progress {quest.Group}/{quest.Number} {wasProgressionRequested}");

    /// <inheritdoc />
    public ValueTask ShowQuestStepInfoAsync(short questGroup, short stepNumber) => this.Write($"step {questGroup}/{stepNumber}");

    /// <inheritdoc />
    public ValueTask QuestStartedAsync(QuestDefinition quest) => this.Write($"started {quest.Group}/{quest.Number}");

    /// <inheritdoc />
    public ValueTask QuestCancelledAsync(QuestDefinition quest) => this.Write($"cancelled {quest.Group}/{quest.Number}");

    /// <inheritdoc />
    public ValueTask QuestCompletedAsync(QuestDefinition quest) => this.Write($"completed {quest.Group}/{quest.Number}");

    /// <inheritdoc />
    public ValueTask ShowAsync(Player player, QuestRewardType rewardType, int value, AttributeDefinition? attributeReward)
        => this.Write($"reward {player.Name} {rewardType} {value} {attributeReward?.Designation}".TrimEnd());
}
