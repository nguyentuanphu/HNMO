// <copyright file="SetsQuestsAndMixesUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects the data of sets, quests, master skills and mixes on databases of Season 6.3, Season 9 and the Arena.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SetsQuestsAndMixesUpdatePlugIn_Name), Description = nameof(PlugInResources.SetsQuestsAndMixesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C40C5385-4A4D-499E-940A-6E92CF6AA06C")]
public class SetsQuestsAndMixesUpdatePlugInSeason6 : SetsQuestsAndMixesUpdatePlugInBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SetsQuestsAndMixesUpdatePlugInSeason6"/> class.
    /// </summary>
    public SetsQuestsAndMixesUpdatePlugInSeason6()
        : this(() => HnmoSeasonInstance.IsSeasonNine)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SetsQuestsAndMixesUpdatePlugInSeason6"/> class with a season check (tests).
    /// </summary>
    /// <param name="isSeasonNine">Whether this instance is the Season 9 realm.</param>
    internal SetsQuestsAndMixesUpdatePlugInSeason6(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
