// <copyright file="IConfigurationContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>A context which loads the configuration.</summary>
/// <remarks>Unconfirmed: the types of the parameter and the result.</remarks>
public interface IConfigurationContext : IContext
{
    /// <summary>Gets the identifier of the configuration which is used if none is chosen.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifier, if there is a configuration.</returns>
    ValueTask<Guid?> GetDefaultGameConfigurationIdAsync(CancellationToken cancellationToken = default);
}
