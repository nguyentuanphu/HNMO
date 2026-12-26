// <copyright file="SeasonNineWingValuesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// The Cloak of Death and the Wings of Chaos, Magic and Life have a damage increase and an absorption of their own.
/// They were created with the values of the second wings (32 % and 25 %). What they get per item level stays.
/// Values which the host changed are kept.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineWingValuesUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineWingValuesUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("40FA6AE3-60FF-466D-8FCD-0E73A0DAA38C")]
public class SeasonNineWingValuesUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    private const int FormerIncrease = 32;
    private const int FormerAbsorption = 25;
    private const float Tolerance = 0.0001f;

    private static readonly (short Number, int Increase, int Absorption)[] Wings =
    [
        (262, 21, 13), // Cloak of Death
        (263, 33, 30), // Wings of Chaos
        (264, 35, 29), // Wings of Magic
        (265, 35, 29), // Wings of Life
    ];

    /// <summary>Initializes a new instance of the <see cref="SeasonNineWingValuesUpdatePlugIn"/> class.</summary>
    public SeasonNineWingValuesUpdatePlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SeasonNineWingValuesUpdatePlugIn"/> class with a test season selector.</summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineWingValuesUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineWingValuesUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineWingValuesUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 26, 4, 55, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(SeasonNineOnlyItemsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (number, increase, absorption) in Wings)
        {
            if (gameConfiguration.Items.FirstOrDefault(item => item.Group == 12 && item.Number == number) is { } wing)
            {
                Replace(wing, Stats.AttackDamageIncrease, 1f + (FormerIncrease / 100f), 1f + (increase / 100f));
                Replace(wing, Stats.DamageReceiveDecrement, 1f - (FormerAbsorption / 100f), 1f - (absorption / 100f));
            }
        }

        return ValueTask.CompletedTask;
    }

    private static void Replace(ItemDefinition wing, AttributeDefinition attribute, float formerValue, float newValue)
    {
        if (wing.BasePowerUpAttributes.FirstOrDefault(powerUp => powerUp.TargetAttribute == attribute) is { } value
            && Math.Abs(value.BaseValue - formerValue) < Tolerance)
        {
            value.BaseValue = newValue;
        }
    }
}
