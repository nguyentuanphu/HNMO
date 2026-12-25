// <copyright file="DarkSideMasteryRangeUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Skills;
using HNMO.PlugIns;

/// <summary>
/// Updates Dark Side Mastery (563) range on existing Season 6.3 and Arena databases from the old default
/// (<c>replaced.Range + 1</c> = 5) to <c>replaced.Range + 2</c> = 6, matching the Season 6.3 client tooltip.
/// Season 9 keeps +1 (5), Classic 0.97d has no master skills, and host-customized ranges are preserved.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("F1A83D27-6C4E-4B9A-9D15-3E8C7A2B4F01")]
public class DarkSideMasteryRangeUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Dark Side Mastery range (Season 6.3 / Arena)";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Updates Dark Side Mastery (563) range from 5 to 6 in Season 6.3 and Arena while preserving customized values and keeping Season 9 at 5.";

    private readonly Func<bool> _isSeasonNine;

    /// <summary>Initializes a new instance of the <see cref="DarkSideMasteryRangeUpdatePlugIn"/> class.</summary>
    public DarkSideMasteryRangeUpdatePlugIn()
        : this(() => HnmoSeasonInstance.IsSeasonNine)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DarkSideMasteryRangeUpdatePlugIn"/> class with a test season check.</summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal DarkSideMasteryRangeUpdatePlugIn(Func<bool> isSeasonNine)
    {
        this._isSeasonNine = isSeasonNine;
    }

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => false;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 17, 35, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (this._isSeasonNine())
        {
            return ValueTask.CompletedTask;
        }

        var strengthener = gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)SkillNumber.DarkSideStrengthener);
        var mastery = gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)SkillNumber.DarkSideMastery);
        if (strengthener is null || mastery is null)
        {
            return ValueTask.CompletedTask;
        }

        var oldDefaultRange = (short)(strengthener.Range + 1);
        if (mastery.Range == oldDefaultRange)
        {
            mastery.Range = (short)(strengthener.Range + 2);
        }

        return ValueTask.CompletedTask;
    }
}
