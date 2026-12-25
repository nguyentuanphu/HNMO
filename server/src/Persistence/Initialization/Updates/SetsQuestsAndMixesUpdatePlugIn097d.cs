// <copyright file="SetsQuestsAndMixesUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects the data of sets, quests, master skills and mixes on databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SetsQuestsAndMixesUpdatePlugIn_Name), Description = nameof(PlugInResources.SetsQuestsAndMixesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EF37D97E-16B6-4D05-A6AF-FAC109415516")]
public class SetsQuestsAndMixesUpdatePlugIn097d : SetsQuestsAndMixesUpdatePlugInBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SetsQuestsAndMixesUpdatePlugIn097d"/> class.
    /// </summary>
    public SetsQuestsAndMixesUpdatePlugIn097d()
        : this(() => HnmoSeasonInstance.IsSeasonNine)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SetsQuestsAndMixesUpdatePlugIn097d"/> class with a season check (tests).
    /// </summary>
    /// <param name="isSeasonNine">Whether this instance is the Season 9 realm.</param>
    internal SetsQuestsAndMixesUpdatePlugIn097d(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
