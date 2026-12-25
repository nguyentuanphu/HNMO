// <copyright file="QuestKillsUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects the monsters which quests ask for on databases of Season 6 (and those which are based on it).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestKillsUpdatePlugIn_Name), Description = nameof(PlugInResources.QuestKillsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5C27F0B1-E84A-4D13-B6F9-2A91D7E3408C")]
public class QuestKillsUpdatePlugInSeason6 : QuestKillsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;
}
