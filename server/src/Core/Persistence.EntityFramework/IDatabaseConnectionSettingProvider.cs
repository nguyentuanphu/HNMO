// <copyright file="IDatabaseConnectionSettingProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;

/// <summary>Provides the connections of the contexts.</summary>
public interface IDatabaseConnectionSettingProvider
{
    /// <summary>Loads the connections.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets the connection of a context.</summary>
    /// <param name="contextType">The type of the context.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="InvalidOperationException">The context has no connection.</exception>
    ConnectionSetting GetConnectionSetting(Type contextType);
}
