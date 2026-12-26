// <copyright file="SkillEnergyAndShieldDecreaseUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;
using HNMO.PlugIns;

/// <summary>
/// Corrects two groups of values: eight skills asked for less energy than the clients and the skill data say (six of them had the
/// base number before the formula 20 + base * level * 4 % (Summoner: 3 %)), and the harmony option which lowers the shield's share
/// had whole numbers, so 3 % counted as 300 % and every level of it ignored the shield. Values which a host changed stay.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(HNMO.Persistence.Initialization.Properties.PlugInResources.SkillEnergyAndShieldDecreaseUpdatePlugIn_Name),
    Description = nameof(HNMO.Persistence.Initialization.Properties.PlugInResources.SkillEnergyAndShieldDecreaseUpdatePlugIn_Description),
    ResourceType = typeof(HNMO.Persistence.Initialization.Properties.PlugInResources))]
[Guid("6B0E5B0C-2D4F-4E0B-9C37-8A51D3F27E64")]
public class SkillEnergyAndShieldDecreaseUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>Gets the energy of the skills: number, value before, value now.</summary>
    internal static IReadOnlyList<(SkillNumber Skill, int Before, int Now)> Energy { get; } =
    [
        (SkillNumber.Cometfall, 436, 500),
        (SkillNumber.Inferno, 578, 724),
        (SkillNumber.ExpansionofWizardry, 118, 1058),
        (SkillNumber.GiganticStorm, 118, 1058),
        (SkillNumber.ChaoticDiseier, 16, 84),
        (SkillNumber.Explosion223, 100, 170),
        (SkillNumber.Requiem, 99, 242),
        (SkillNumber.Pollution, 115, 411),
    ];

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => "Energy of eight skills and the harmony option for the shield";

    /// <inheritdoc />
    public override string Description => "Eight skills ask for the energy which the clients show, and the harmony option which lowers the shield's share counts as percent. Values which the host changed stay.";

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 19, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (number, before, now) in Energy)
        {
            var requirement = gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)number)?.Requirements
                .FirstOrDefault(r => r.Attribute == Stats.TotalEnergy);
            if (requirement?.MinimumValue == before)
            {
                requirement.MinimumValue = now;
            }
        }

        // A share of the shield can't be more than 1; the smallest wrong value was 3.
        var values = gameConfiguration.ItemOptions
            .SelectMany(d => d.PossibleOptions)
            .Distinct()
            .SelectMany(o => o.LevelDependentOptions)
            .Where(l => l.PowerUpDefinition?.TargetAttribute == Stats.ShieldDecreaseRateIncrease)
            .Select(l => l.PowerUpDefinition!.Boost?.ConstantValue)
            .Where(v => v?.Value > 1);
        foreach (var value in values)
        {
            value!.Value /= 100;
        }

        return ValueTask.CompletedTask;
    }
}
