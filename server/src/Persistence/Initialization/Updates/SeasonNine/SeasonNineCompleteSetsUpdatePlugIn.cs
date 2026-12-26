// <copyright file="SeasonNineCompleteSetsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence.Initialization.Items;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Season 9: the armour sets which only Season 9 has get the bonus of a complete set like all other sets: more defense rate,
/// and more defense when every part has at least level 10 to 15.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineCompleteSetsUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineCompleteSetsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7C1E94D2-3A5B-4F68-9D07-E2B6A8135C4F")]
public class SeasonNineCompleteSetsUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>
    /// The numbers of the armour sets which only Season 9 has.
    /// </summary>
    internal static readonly short[] SetNumbers = [54, 55, 56, 57, 58, 74, 75, 76, 77];

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineCompleteSetsUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineCompleteSetsUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineCompleteSetsUpdatePlugIn"/> class with an explicit season check.
    /// </summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineCompleteSetsUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineCompleteSetsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineCompleteSetsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 22, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        // The bonuses of the bronze set: a host who changed them has the same values for these sets.
        var bronzeArmor = gameConfiguration.Items.FirstOrDefault(item => item is { Group: 8, Number: 0 });
        var bonuses = gameConfiguration.ItemSetGroups
            .Where(set => set.AlwaysApplies && set.Options is not null && set.Items.Any(item => item.ItemDefinition == bronzeArmor))
            .ToList();
        foreach (var number in SetNumbers)
        {
            var parts = gameConfiguration.Items.Where(item => item.Group is >= 7 and <= 11 && item.Number == number).ToList();
            if (parts.Count == 0)
            {
                continue;
            }

            foreach (var bonus in bonuses)
            {
                if (gameConfiguration.ItemSetGroups.Any(set => set.Options == bonus.Options && set.Items.Any(item => item.ItemDefinition == parts[0])))
                {
                    continue;
                }

                var set = context.CreateNew<ItemSetGroup>();
                gameConfiguration.ItemSetGroups.Add(set);
                set.Name = ArmorInitializerBase.GetSetName(parts, bonus.SetLevel == 0 ? null : (byte)bonus.SetLevel);
                set.MinimumItemCount = parts.Count;
                set.Options = bonus.Options;
                set.AlwaysApplies = true;
                set.SetLevel = bonus.SetLevel;
                foreach (var part in parts)
                {
                    var itemOfSet = context.CreateNew<ItemOfItemSet>();
                    itemOfSet.ItemDefinition = part;
                    set.Items.Add(itemOfSet);
                    part.PossibleItemSetGroups.Add(set);
                }
            }
        }

        return ValueTask.CompletedTask;
    }
}
