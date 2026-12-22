// <copyright file="CastleSiegeUpgradeDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Properties;

/// <summary>
/// An upgrade of the castle siege.
/// </summary>
[Cloneable]
public partial class CastleSiegeUpgradeDefinition
{
    /// <summary>Gets or sets the level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the number of required jewels of guardian.</summary>
    public int RequiredJewelOfGuardianCount { get; set; }

    /// <summary>Gets or sets the required zen.</summary>
    public int RequiredZen { get; set; }

    /// <summary>Gets or sets the value.</summary>
    public int Value { get; set; }

    /// <inheritdoc />
    public override string ToString() => string.Format(Resources.CastleSiegeUpgradeSummary, this.Level, this.Value, this.RequiredJewelOfGuardianCount, this.RequiredZen);
}
