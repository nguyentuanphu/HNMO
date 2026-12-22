// <copyright file="ISupportIdUpdate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An object which gets its number from the map.
/// </summary>
public interface ISupportIdUpdate : IIdentifiable
{
    /// <summary>Gets or sets the number.</summary>
    new ushort Id { get; set; }
}
