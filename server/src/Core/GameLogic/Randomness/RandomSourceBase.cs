// <copyright file="RandomSourceBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Holds the rules which turn draws into decisions, so that every source shares the same number and order of draws.
/// </summary>
public abstract class RandomSourceBase : IRandomSource
{
    /// <inheritdoc />
    public bool NextRandomBool() => this.NextInt(0, 2) == 1;

    /// <inheritdoc />
    public bool NextRandomBool(int percent) => percent switch
    {
        0 => false,
        100 => true,
        _ => this.NextRandomBool(percent, 100),
    };

    /// <inheritdoc />
    public bool NextRandomBool(int chance, int basis) => this.NextInt(0, basis) <= chance;

    /// <inheritdoc />
    public bool NextRandomBool(double chance) => chance != 0.0 && this.NextDouble() <= chance;

    /// <inheritdoc />
    public abstract int NextInt(int min, int max);

    /// <inheritdoc />
    public int NextInt(uint min, uint max) => this.NextInt(unchecked((int)min), unchecked((int)max));

    /// <inheritdoc />
    public uint NextUInt(uint min, uint max) => unchecked((uint)this.NextInt(min, max));

    /// <inheritdoc />
    public abstract double NextDouble();
}
