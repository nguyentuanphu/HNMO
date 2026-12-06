// <copyright file="StrengthenerDamageFromSuitesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// Gives 17 skill strengtheners the damage curve step of the Season 6 and Season 9 server suites
/// (<c>IGC_SkillList.xml</c> STID 3 = <c>(0.85 + f) * 6</c>, STID 4 = <c>(0.9 + f) * 8</c>): HNMO used one step lower,
/// e.g. 44.08 instead of 53.2 or 53.2 instead of 71.33 at level 20. A formula the host changed is kept.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("68D8E1DE-5CB0-45F5-8DA6-93C7FD75CAC3")]
public class StrengthenerDamageFromSuitesUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Master tree: strengthener damage from the suites";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "17 skill strengtheners (Cyclone, Slash, Falling Slash, Lunge, Twisting Slash, Flame, Lightning, Blast, Evil Spirit, Triple Shot, Penetration, Bow, Fire Burst, Force Wave) use the damage curve step of the Season 6/9 server suites.";

    /// <summary>
    /// The strengtheners with the formula HNMO had and the one of the suites.
    /// </summary>
    internal static readonly (SkillNumber Number, string OldFormula, string NewFormula)[] Changes =
    [
        (SkillNumber.CycloneStrengthener, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.SlashStrengthener, SkillsInitializer.Formula632, SkillsInitializer.Formula883),
        (SkillNumber.FallingSlashStreng, SkillsInitializer.Formula632, SkillsInitializer.Formula883),
        (SkillNumber.LungeStrengthener, SkillsInitializer.Formula632, SkillsInitializer.Formula883),
        (SkillNumber.TwistingSlashStreng, SkillsInitializer.Formula632, SkillsInitializer.Formula883),
        (SkillNumber.FlameStrengthener, SkillsInitializer.Formula632, SkillsInitializer.Formula883),
        (SkillNumber.LightningStrengthener, SkillsInitializer.Formula632, SkillsInitializer.Formula883),
        (SkillNumber.BlastStrengthener, SkillsInitializer.Formula502, SkillsInitializer.Formula883),
        (SkillNumber.EvilSpiritStreng, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.TripleShotStrengthener, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.PenetrationStrengthener, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.BowStrengthener, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.CycloneStrengthenerDuelMaster, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.BlastStrengthenerDuelMaster, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.EvilSpiritStrengthenerDuelMaster, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.FireBurstStreng, SkillsInitializer.Formula502, SkillsInitializer.Formula632),
        (SkillNumber.ForceWaveStreng, SkillsInitializer.Formula632, SkillsInitializer.Formula883),
    ];

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (number, oldFormula, newFormula) in Changes)
        {
            if (gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)number)?.MasterDefinition is not { } definition)
            {
                continue;
            }

            if (definition.ValueFormula == oldFormula)
            {
                definition.ValueFormula = newFormula;
            }

            if (definition.DisplayValueFormula == oldFormula)
            {
                definition.DisplayValueFormula = newFormula;
            }
        }

        return ValueTask.CompletedTask;
    }
}
