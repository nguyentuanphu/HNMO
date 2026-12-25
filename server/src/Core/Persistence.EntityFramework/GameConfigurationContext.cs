// <copyright file="GameConfigurationContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>Reads the configuration from the database. It has nothing to save.</summary>
/// <param name="context">The context of the database.</param>
/// <param name="repositoryProvider">The provider of the repositories.</param>
/// <param name="logger">The logger.</param>
public class GameConfigurationContext(ConfigurationContext context, CacheAwareRepositoryProvider repositoryProvider, ILogger<GameConfigurationContext> logger) : EntityFrameworkContextBase(context, repositoryProvider, logger, null, true), IConfigurationContext
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the configuration with the lowest identifier is the default one. That's the oldest.</remarks>
    public async ValueTask<Guid?> GetDefaultGameConfigurationIdAsync(CancellationToken cancellationToken = default)
        => await this.Context.Set<Stored.GameConfiguration>().OrderBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
}
