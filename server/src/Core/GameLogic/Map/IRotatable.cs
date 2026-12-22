// <copyright file="IRotatable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>
/// Something which looks in a direction.
/// </summary>
public interface IRotatable
{
    /// <summary>Gets or sets the direction.</summary>
    Direction Rotation { get; set; }
}
