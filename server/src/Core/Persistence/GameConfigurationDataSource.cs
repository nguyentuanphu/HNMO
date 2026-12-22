// <copyright file="GameConfigurationDataSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using Microsoft.Extensions.Logging;

/// <summary>Holds the configuration of a game with its objects.</summary>
/// <param name="logger">The logger.</param>
/// <param name="contextProvider">The provider of the contexts.</param>
public class GameConfigurationDataSource(ILogger<GameConfigurationDataSource> logger, IPersistenceContextProvider contextProvider)
    : DataSourceBase<GameConfiguration>(logger, contextProvider)
{
    /// <inheritdoc />
    protected override IReadOnlyDictionary<Type, Func<GameConfiguration, IEnumerable>> TypeToEnumerables => GameConfigurationHelper.Enumerables;

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the kind of the context.</remarks>
    protected override IContext CreateNewContext() => this.ContextProvider.CreateNewConfigurationContext();

    /// <inheritdoc />
    /// <remarks>A quest which is too long for the messages to the game client is only a warning, so that old servers can still start.</remarks>
    protected override void ValidateOwner(GameConfiguration owner)
    {
        foreach (var violation in QuestDefinitionValidation.GetLimitViolations(owner))
        {
            this.Logger.LogWarning(
                "The quest {Quest} has {ConditionCount} conditions and {RewardCount} rewards. The game client shows at most {MaximumConditions} and {MaximumRewards}.",
                violation.QuestLabel,
                violation.ConditionCount,
                violation.WireRewardCount,
                QuestDefinitionValidation.MaximumWireConditions,
                QuestDefinitionValidation.MaximumWireRewards);
        }
    }
}
