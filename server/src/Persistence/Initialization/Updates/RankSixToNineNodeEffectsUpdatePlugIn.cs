// <copyright file="RankSixToNineNodeEffectsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// Gives the rank 6-9 master nodes which only had their value their effect on an existing database: Swell Life, Soul Barrier,
/// Berserker and Critical Damage Increase Mastery, Fire Slash Mastery and the Weakness/Innovation Strengtheners now change their
/// skill's buff or debuff (<see cref="RankSixToNineNodeEffects"/>).
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("107CD5F5-DEB8-4802-8C11-8967FC6C7327")]
public class RankSixToNineNodeEffectsUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Master tree: effects of the rank 6-9 masteries";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Swell Life, Soul Barrier, Berserker, Critical Damage Increase and Fire Slash Mastery and the Weakness/Innovation Strengtheners change their skill's effect; Bless takes the caster's base energy.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 5, 6, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(RankSixToNineActiveSkillsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        RankSixToNineNodeEffects.Apply(context, gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
