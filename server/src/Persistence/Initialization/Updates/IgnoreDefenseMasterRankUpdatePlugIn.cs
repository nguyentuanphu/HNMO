// <copyright file="IgnoreDefenseMasterRankUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Skills;
using HNMO.PlugIns;

/// <summary>
/// Updates Master Skill "Increases chance of ignore Def" (371) from Rank 9 to Rank 8 in Season 6.3 and Season 9
/// without touching any points players already spent on the skill.
/// </summary>
[PlugIn]
[Guid("2D4F6E81-9A0C-4B73-8F14-6E2A9C0D7303")]
public class IgnoreDefenseMasterRankUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => "Master skill Ignore Def rank 8";

    /// <inheritdoc />
    public override string Description => "Updates Master Skill 371 (Increases chance of ignore Def) from rank 9 to rank 8 when it is still rank 9, preserving existing learned skill points.";

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 28, 1, 32, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var number in new[] { SkillNumber.IncchanceofignoreDef, SkillNumber.IncreaseIgnoreDefChance })
        {
            if (gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)number)?.MasterDefinition is { Rank: 9 } master)
            {
                master.Rank = 8;
            }
        }

        return ValueTask.CompletedTask;
    }
}
