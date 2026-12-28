// <copyright file="ChaosCastleExperienceRewardUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.VersionSeasonSix.Events;
using HNMO.PlugIns;

/// <summary>
/// Adds the winner bonus experience reward to existing Chaos Castle definitions that do not yet
/// configure an experience reward. Host-configured experience rewards are left untouched.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("85139925-901F-48AE-A0EC-50B2CA30BE98")]
public class ChaosCastleExperienceRewardUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Chaos Castle: winner experience reward";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Adds a bonus experience reward for the surviving winner of each Chaos Castle level, unless an experience reward is already configured.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 28, 7, 40, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var definition in gameConfiguration.MiniGameDefinitions.Where(d => d.Type == MiniGameType.ChaosCastle))
        {
            if (definition.Rewards.Any(r => r.RewardType is MiniGameRewardType.Experience or MiniGameRewardType.ExperiencePerRemainingSeconds))
            {
                continue;
            }

            var winnerExpReward = context.CreateNew<MiniGameReward>();
            winnerExpReward.RewardType = MiniGameRewardType.Experience;
            winnerExpReward.RewardAmount = ChaosCastleInitializer.GetWinnerExperienceReward(definition.GameLevel);
            winnerExpReward.RequiredSuccess = MiniGameSuccessFlags.Winner | MiniGameSuccessFlags.Alive;
            definition.Rewards.Add(winnerExpReward);
        }

        return ValueTask.CompletedTask;
    }
}
