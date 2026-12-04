// <copyright file="SeasonNineMasterTreeUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// The master tree nodes which only the Season 9 server suite's tree (<c>IGC_MasterSkillTree.xml</c>) has: Cast Invincibility
/// (314) for the Blade Master, Grand Master and High Elf, and the absorption nodes of their third wings (321, 374, 409).
/// The shared (Season 6.3) data doesn't have them; on a Season 6 instance this update does nothing.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("0263046D-8637-454F-9922-91170D18B2DD")]
public class SeasonNineMasterTreeUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Season 9: master tree nodes of the Season 9 tree";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Adds Cast Invincibility (Blade Master, Grand Master, High Elf) and the wing absorption nodes 321/374/409, which only the Season 9 tree has.";

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineMasterTreeUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineMasterTreeUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineMasterTreeUpdatePlugIn"/> class with a season check (tests).
    /// </summary>
    /// <param name="isSeasonNine">Whether this instance is the Season 9 realm.</param>
    internal SeasonNineMasterTreeUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 4, 12, 20, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(MasterTreeRealmUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        new SkillsInitializer(context, gameConfiguration).AddSeasonNineMasterPassives();
        return ValueTask.CompletedTask;
    }
}
