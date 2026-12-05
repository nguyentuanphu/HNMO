// <copyright file="RankSixToNineClassNodesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// Adds the rank 6-9 class nodes of the Season 6 and Season 9 server suites' master trees which aren't active skills
/// (strengtheners, proficiencies, masteries and passives such as Death Stab Proficiency, Meteor Strengthener, Combo
/// Strengthener or Spirit Lord) to an existing database. Nodes which exist already stay as they are.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("048E5879-7F32-40C2-A563-72E9689311EB")]
public class RankSixToNineClassNodesUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Master tree: rank 6-9 class nodes";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Adds the rank 6-9 strengtheners, proficiencies, masteries and passives of the Season 6/9 server suites' master trees.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 4, 13, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(MasterPassives314To324UpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        new SkillsInitializer(context, gameConfiguration).AddRankSixToNineClassNodes();
        return ValueTask.CompletedTask;
    }
}
