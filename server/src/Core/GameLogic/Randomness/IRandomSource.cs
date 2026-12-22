// <copyright file="IRandomSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The injectable source of randomness of the game rules. Replace it to replay a fixed sequence of draws.
/// </summary>
public interface IRandomSource : IRandomizer
{
}
