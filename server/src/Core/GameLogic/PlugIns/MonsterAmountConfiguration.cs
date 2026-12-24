// <copyright file="MonsterAmountConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>How many more or fewer monsters the maps have.</summary>
public class MonsterAmountConfiguration
{
    private const double Minimum = 0.5;
    private const double Maximum = 5;

    /// <summary>Gets or sets the maps with another amount.</summary>
    [Display(Name = nameof(PlugInResources.MonsterAmountConfiguration_Maps_Name), ResourceType = typeof(PlugInResources))]
    public ICollection<MapAmount> Maps { get; set; } = [];

    /// <summary>Changes the number of monsters of an area.</summary>
    /// <param name="quantity">The stored number.</param>
    /// <param name="multiplier">The factor. It's kept between 0.5 and 5; what isn't a positive number counts as 1.</param>
    /// <returns>The number, at least 1 if there was one before.</returns>
    public static int Apply(int quantity, double multiplier)
    {
        if (quantity <= 0)
        {
            return quantity;
        }

        var factor = double.IsFinite(multiplier) && multiplier > 0 ? Math.Clamp(multiplier, Minimum, Maximum) : 1;
        return (int)Math.Max(1, Math.Min(int.MaxValue, Math.Round(quantity * factor, MidpointRounding.AwayFromZero)));
    }

    /// <summary>Changes the number of monsters of an area.</summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="quantity">The stored number.</param>
    /// <returns>The number.</returns>
    public int GetQuantity(short mapNumber, int quantity) => Apply(quantity, this.Maps.FirstOrDefault(x => x.MapNumber == mapNumber)?.Multiplier ?? 1);

    /// <summary>The amount of one map.</summary>
    public class MapAmount
    {
        /// <summary>Gets or sets the number of the map.</summary>
        [Display(Name = nameof(PlugInResources.MonsterAmountConfiguration_MapNumber_Name), ResourceType = typeof(PlugInResources))]
        public short MapNumber { get; set; }

        /// <summary>Gets or sets the factor.</summary>
        [Display(Name = nameof(PlugInResources.MonsterAmountConfiguration_Multiplier_Name), ResourceType = typeof(PlugInResources))]
        public double Multiplier { get; set; } = 1;
    }
}
