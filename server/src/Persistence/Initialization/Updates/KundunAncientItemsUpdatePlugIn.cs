// <copyright file="KundunAncientItemsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Lets Kundun drop an ancient item in 60 % of his kills.
/// </summary>
/// <remarks>
/// It runs on new databases, too, after <see cref="BossDropsUpdatePlugIn"/>. A Kundun without the drops of that update, or with
/// a group of ancient items already, is left alone: that's what the host set up.
/// Classic has no twin: Kundun isn't part of version 0.97d and is switched off there.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.KundunAncientItemsUpdatePlugIn_Name), Description = nameof(PlugInResources.KundunAncientItemsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7E1B93C5-60DA-4F27-8A3E-C95D2F0B7146")]
public class KundunAncientItemsUpdatePlugIn : UpdatePlugInBase
{
    private const short Kundun = 275;

    private const double Chance = 0.6;

    /// <inheritdoc />
    public override string Name => PlugInResources.KundunAncientItemsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.KundunAncientItemsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 3, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(BossDropsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var description = LocalizedString.FromResource(() => DropGroupDescriptions.ItemsFromKundun);
        if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == Kundun) is not { } monster
            || monster.DropItemGroups.All(group => group.Description.ValueInNeutralLanguage != description.ValueInNeutralLanguage)
            || monster.DropItemGroups.Any(group => group.ItemType == SpecialItemType.Ancient))
        {
            return ValueTask.CompletedTask;
        }

        var ancient = context.CreateNew<DropItemGroup>();
        ancient.Description = LocalizedString.FromResource(() => DropGroupDescriptions.AncientItemsFromKundun);
        ancient.ItemType = SpecialItemType.Ancient;
        ancient.Chance = Chance;
        gameConfiguration.DropItemGroups.Add(ancient);
        monster.DropItemGroups.Add(ancient);
        return ValueTask.CompletedTask;
    }
}
