// <copyright file="SystemRandomSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Draws from a <see cref="Random"/>. It is as thread-safe as the instance it wraps.
/// </summary>
public sealed class SystemRandomSource : RandomSourceBase
{
    private readonly Random _random;

    /// <summary>
    /// Initializes a new instance of the <see cref="SystemRandomSource"/> class.
    /// </summary>
    /// <param name="random">The generator to draw from.</param>
    public SystemRandomSource(Random random)
    {
        this._random = random;
    }

    /// <inheritdoc />
    public override int NextInt(int min, int max) => this._random.Next(min, max);

    /// <inheritdoc />
    public override uint NextUInt(uint min, uint max) => (uint)this._random.NextInt64(min, max);

    /// <inheritdoc />
    public override double NextDouble() => this._random.NextDouble();
}
