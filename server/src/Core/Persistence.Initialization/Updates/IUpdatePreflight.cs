// <copyright file="IUpdatePreflight.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;

/// <summary>An update which looks at the data before something is changed.</summary>
public interface IUpdatePreflight
{
    /// <summary>Checks whether the update can run. A new database isn't checked.</summary>
    /// <param name="contextProvider">The provider of contexts.</param>
    /// <param name="gameConfiguration">The configuration of the game.</param>
    /// <returns>The task.</returns>
    /// <exception cref="ConfigurationUpdateBlockedException">The update can't run.</exception>
    ValueTask PreflightAsync(IPersistenceContextProvider contextProvider, GameConfiguration gameConfiguration);
}
