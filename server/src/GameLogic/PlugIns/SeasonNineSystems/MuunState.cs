// <copyright file="MuunState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>The Season 9 Muun state of a character, kept in its state row (<see cref="MuunCompanion.FeatureKey"/>).</summary>
public sealed class MuunState
{
    /// <summary>Gets or sets the identifier of the active Muun item (in the bag), or <c>null</c>.</summary>
    public Guid? ActiveItemId { get; set; }

    /// <summary>Gets or sets the energy from converted Muuns, spent on level ups.</summary>
    public int Energy { get; set; }

    /// <summary>
    /// Gets or sets the part of <see cref="Energy"/> that came from bound Muuns or converters (K3). It is spent first: a
    /// level up that uses any of it binds the Muun. Never more than <see cref="Energy"/>.
    /// </summary>
    public int BoundEnergy { get; set; }
}
