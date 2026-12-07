// <copyright file="RankSixToNineActiveSkillsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// Adds the active skills of ranks 6-9 of the Season 6 and Season 9 server suites' master trees (Blood Storm, Earth Prison,
/// Iron Defense, Cure, Party Healing, Bless, Poison Arrow, Summon Satyros, Blind, Blood Howling) and their strengtheners to an
/// existing database. Skills which exist already stay as they are.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("A260692D-334A-45CC-A730-2AF0682B0608")]
public class RankSixToNineActiveSkillsUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Master tree: rank 6-9 active skills";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Adds the rank 6-9 active skills of the Season 6/9 server suites' master trees and their strengtheners.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 4, 22, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(RankSixToNineClassNodesUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        new SkillsInitializer(context, gameConfiguration).AddRankSixToNineActiveSkills();
        return ValueTask.CompletedTask;
    }
}
