// <copyright file="QuestKillsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Corrects the monsters which quests ask for on databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestKillsUpdatePlugIn_Name), Description = nameof(PlugInResources.QuestKillsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A8E15D37-2B6C-4F90-91D4-7C3E0B52F6A9")]
public class QuestKillsUpdatePlugIn097d : QuestKillsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
