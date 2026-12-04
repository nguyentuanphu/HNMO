// <copyright file="MasterTreeRealmUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// Takes the master tree nodes out of an existing database which its realm's server suite doesn't have:
/// <list type="bullet">
/// <item>Cast Invincibility (314) for the Dimension Master, Duel Master and Lord Emperor (neither the Season 6 nor the Season 9
/// suite gives it to them);</item>
/// <item>on a Season 6.3 instance, the Season 9 additions 314 (all classes) and the wing absorption nodes 321/374/409.</item>
/// </list>
/// A node is taken out by removing the classes which may learn it, so the definitions stay and nothing refers to a deleted
/// skill. Characters who learned such a node get its master points back when they enter the game
/// (<c>SkillList.RefundUnlearnableMasterSkillsAsync</c>). On a Season 9 instance, <see cref="SeasonNine.SeasonNineMasterTreeUpdatePlugIn"/>
/// runs after this update and keeps the Season 9 nodes for their classes.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("B70E2BB7-A79F-4D29-8862-6F8550009EA2")]
public class MasterTreeRealmUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Master tree: nodes per realm";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Cast Invincibility leaves the Dimension Master, Duel Master and Lord Emperor; on a Season 6.3 realm the Season 9 nodes 314/321/374/409 leave the tree. Learned points are refunded.";

    private const byte DimensionMasterNumber = 23;
    private const byte DuelMasterNumber = 13;
    private const byte LordEmperorNumber = 17;

    private readonly Func<bool> _isSeasonNine;

    /// <summary>
    /// Initializes a new instance of the <see cref="MasterTreeRealmUpdatePlugIn"/> class.
    /// </summary>
    public MasterTreeRealmUpdatePlugIn()
        : this(() => HnmoSeasonInstance.IsSeasonNine)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MasterTreeRealmUpdatePlugIn"/> class with a season check (tests).
    /// </summary>
    /// <param name="isSeasonNine">Whether this instance is the Season 9 realm.</param>
    internal MasterTreeRealmUpdatePlugIn(Func<bool> isSeasonNine)
    {
        this._isSeasonNine = isSeasonNine;
    }

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 4, 12, 15, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (this._isSeasonNine())
        {
            if (gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)SkillNumber.CastInvincibility) is { } castInvincibility)
            {
                foreach (var characterClass in castInvincibility.QualifiedCharacters
                             .Where(c => c.Number is DimensionMasterNumber or DuelMasterNumber or LordEmperorNumber)
                             .ToList())
                {
                    castInvincibility.QualifiedCharacters.Remove(characterClass);
                }
            }

            return ValueTask.CompletedTask;
        }

        foreach (var number in SkillsInitializer.SeasonNineOnlyMasterPassiveNumbers)
        {
            gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)number)?.QualifiedCharacters.Clear();
        }

        return ValueTask.CompletedTask;
    }
}
