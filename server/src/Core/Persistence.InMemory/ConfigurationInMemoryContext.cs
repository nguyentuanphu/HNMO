// <copyright file="ConfigurationInMemoryContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>Loads the configuration from the memory.</summary>
/// <param name="provider">The provider of the repositories.</param>
public class ConfigurationInMemoryContext(InMemoryRepositoryProvider provider) : InMemoryContext(provider), IConfigurationContext
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the first configuration is the default one.</remarks>
    public async ValueTask<Guid?> GetDefaultGameConfigurationIdAsync(CancellationToken cancellationToken = default)
        => (await this.GetAsync<GameConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault()?.GetId();
}
