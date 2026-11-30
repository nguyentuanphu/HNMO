// <copyright file="IUpdatePreflight.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;

/// <summary>
/// An update which has to look at the data of the players before it changes the configuration. The
/// <see cref="DataUpdateService"/> calls it right before <see cref="IConfigurationUpdatePlugIn.ApplyUpdateAsync"/>, with the
/// context provider, so that the update can read the players with a player context (which resolves the item definitions to the
/// ones of the loaded configuration) instead of the configuration context. It only reads; it throws a
/// <see cref="ConfigurationUpdateBlockedException"/> if the update must not run.
/// </summary>
public interface IUpdatePreflight
{
    /// <summary>
    /// Looks at the data. Must not change anything.
    /// </summary>
    /// <param name="contextProvider">The context provider.</param>
    /// <param name="gameConfiguration">The game configuration the update is going to change.</param>
    /// <returns>The task.</returns>
    ValueTask PreflightAsync(IPersistenceContextProvider contextProvider, GameConfiguration gameConfiguration);
}
