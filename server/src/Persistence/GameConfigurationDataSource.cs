// <copyright file="GameConfigurationDataSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using Microsoft.Extensions.Logging;

/// <summary>
/// Provider which provides the latest <see cref="GameConfiguration"/> and
/// it's child data.
/// </summary>
public sealed class GameConfigurationDataSource : DataSourceBase<GameConfiguration>
{
    private readonly ILogger<GameConfigurationDataSource> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="GameConfigurationDataSource"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    public GameConfigurationDataSource(ILogger<GameConfigurationDataSource> logger, IPersistenceContextProvider persistenceContextProvider)
        : base(logger, persistenceContextProvider)
    {
        this._logger = logger;
    }

    /// <inheritdoc />
    protected override IReadOnlyDictionary<Type, Func<GameConfiguration, IEnumerable>> TypeToEnumerables => GameConfigurationHelper.Enumerables;

    /// <inheritdoc />
    protected override void ValidateOwner(GameConfiguration owner)
    {
        // Log warnings on load instead of failing startup so upgraded hosts with legacy oversized quests
        // remain online; packet writers cap wire conditions/rewards to 5 entries.
        foreach (var violation in QuestDefinitionValidation.GetLimitViolations(owner))
        {
            this._logger.LogWarning(
                "Quest {QuestLabel} defines {ConditionCount} condition(s) (maximum is {MaxConditions}) and {WireRewardCount} wire reward(s) (maximum is {MaxWireRewards}); extra entries beyond the packet limit will be truncated.",
                violation.QuestLabel,
                violation.ConditionCount,
                QuestDefinitionValidation.MaximumWireConditions,
                violation.WireRewardCount,
                QuestDefinitionValidation.MaximumWireRewards);
        }
    }
}