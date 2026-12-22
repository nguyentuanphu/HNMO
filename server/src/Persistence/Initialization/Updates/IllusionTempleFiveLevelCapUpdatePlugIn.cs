// <copyright file="IllusionTempleFiveLevelCapUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Raises Illusion Temple 5's maximum normal and special character levels to 400 on existing
/// Season 6.3 and Season 9 databases so Lv 400 non-master characters are not locked out.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("04F14F2A-C4DB-4DA0-97D3-405B8D03D32A")]
public class IllusionTempleFiveLevelCapUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Illusion Temple 5: raise max level to 400";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Raises Illusion Temple 5 maximum character and special character levels to 400 on existing Season 6 and Season 9 databases.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var definition in gameConfiguration.MiniGameDefinitions
            .Where(d => d.Type == MiniGameType.IllusionTemple && d.GameLevel == 5))
        {
            definition.MaximumCharacterLevel = 400;
            definition.MaximumSpecialCharacterLevel = 400;
        }

        return ValueTask.CompletedTask;
    }
}
