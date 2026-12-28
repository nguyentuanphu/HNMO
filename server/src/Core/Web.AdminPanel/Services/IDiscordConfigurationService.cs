// <copyright file="IDiscordConfigurationService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;

/// <summary>Abstraction for reading and persisting <see cref="DiscordPublisherOptions"/>.</summary>
public interface IDiscordConfigurationService
{
    /// <summary>Reads <see cref="DiscordPublisherOptions"/>.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The options.</returns>
    Task<DiscordPublisherOptions> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>Persists <paramref name="options"/>.</summary>
    /// <param name="options">The options to save.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task SaveAsync(DiscordPublisherOptions options, CancellationToken cancellationToken = default);
}
