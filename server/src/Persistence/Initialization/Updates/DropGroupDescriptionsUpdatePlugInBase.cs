// <copyright file="DropGroupDescriptionsUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Replaces untouched English drop item group descriptions left by earlier updates with localized
/// <see cref="DropGroupDescriptions"/> resource texts. Host-customized descriptions stay as they are.
/// </summary>
public abstract class DropGroupDescriptionsUpdatePlugInBase : UpdatePlugInBase
{
    private static readonly Dictionary<string, Expression<Func<string>>> ExactEnglishReplacements = new(StringComparer.Ordinal)
    {
        ["Crest of Monarch"] = () => DropGroupDescriptions.CrestOfMonarch,
        ["The jewels drop item group (0.1 % drop chance)"] = () => DropGroupDescriptions.TheJewelsDropItemGroup01PercentDropChance,
        ["Jewel of Guardian"] = () => DropGroupDescriptions.JewelOfGuardian,
        ["The drop item group for Symbol of Kundun (Level 1)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel1,
        ["The drop item group for Symbol of Kundun (Level 2)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel2,
        ["The drop item group for Symbol of Kundun (Level 3)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel3,
        ["The drop item group for Symbol of Kundun (Level 4)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel4,
        ["The drop item group for Symbol of Kundun (Level 5)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel5,
        ["The drop item group for Symbol of Kundun (Level 6)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel6,
        ["The drop item group for Symbol of Kundun (Level 7)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel7,
        ["The drop item group for Rena"] = () => DropGroupDescriptions.TheDropItemGroupForRena,
        ["Jewel of Bless from White Wizard"] = () => DropGroupDescriptions.JewelOfBlessFromWhiteWizard,
        ["Wizard's Ring from Destructive Ogre Soldier"] = () => DropGroupDescriptions.WizardsRingFromDestructiveOgreSoldier,
        ["Wizard's Ring from Destructive Ogre Archer"] = () => DropGroupDescriptions.WizardsRingFromDestructiveOgreArcher,
        ["Dark Horse Spirit"] = () => DropGroupDescriptions.DarkHorseSpirit,
        ["Dark Raven Spirit"] = () => DropGroupDescriptions.DarkRavenSpirit,
    };

    /// <inheritdoc />
    public override string Name => PlugInResources.DropGroupDescriptionsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.DropGroupDescriptionsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var groups = gameConfiguration.DropItemGroups
            .Concat(gameConfiguration.Maps.SelectMany(m => m.DropItemGroups))
            .Concat(gameConfiguration.Monsters.SelectMany(m => m.DropItemGroups))
            .Concat(gameConfiguration.Items.SelectMany(i => i.DropItems))
            .Distinct();

        foreach (var group in groups)
        {
            if (group.Description.Value is { } raw && ExactEnglishReplacements.TryGetValue(raw, out var resourceSelector))
            {
                group.Description = LocalizedString.FromResource(resourceSelector);
            }
        }

        return ValueTask.CompletedTask;
    }
}
