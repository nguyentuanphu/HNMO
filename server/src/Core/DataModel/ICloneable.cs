// <copyright file="ICloneable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using HNMO.DataModel.Configuration;

/// <summary>
/// An object which can be cloned for a configuration.
/// </summary>
/// <typeparam name="T">The type of the clone.</typeparam>
public interface ICloneable<out T>
    where T : class
{
    /// <summary>Creates a clone.</summary>
    /// <param name="gameConfiguration">The configuration in which references are looked up.</param>
    /// <returns>The clone.</returns>
    T Clone(GameConfiguration gameConfiguration);
}
