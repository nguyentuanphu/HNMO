// <copyright file="IIdentifiable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An object with a number which is unique on its map.
/// </summary>
public interface IIdentifiable
{
    /// <summary>Gets the number.</summary>
    ushort Id { get; }
}
