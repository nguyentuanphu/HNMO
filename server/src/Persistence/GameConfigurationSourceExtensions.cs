// <copyright file="GameConfigurationSourceExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>Extensions of the <see cref="GameConfiguration"/> source.</summary>
public static class GameConfigurationSourceExtensions
{
    /// <summary>
    /// Gets the game configuration, or <see langword="null"/> on the Shared Host, which has accounts but no world.
    /// Everywhere else a missing configuration stays an error.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The game configuration, if this program has a world.</returns>
    public static async ValueTask<GameConfiguration?> GetOwnerUnlessSharedHostAsync(this IDataSource<GameConfiguration> source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return HnmoSeasonInstance.IsStandaloneSharedHostEnabled()
            ? null
            : await source.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
    }
}
