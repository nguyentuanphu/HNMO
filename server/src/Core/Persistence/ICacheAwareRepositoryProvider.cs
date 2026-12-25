// <copyright file="ICacheAwareRepositoryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>A provider which keeps the configuration in the memory.</summary>
/// <remarks>Unconfirmed: the parameters and results. The spec has only the names.</remarks>
public interface ICacheAwareRepositoryProvider : IRepositoryProvider
{
    /// <summary>Loads the configuration, if it isn't in the memory yet.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
#pragma warning disable VSTHRD200 // The name is a part of the contract.
    ValueTask EnsureCachesForCurrentGameConfiguration(CancellationToken cancellationToken = default);
#pragma warning restore VSTHRD200

    /// <summary>Forgets the configuration, so that the next request loads it again.</summary>
    void ResetCache();

    /// <summary>Brings the values of a changed object to the one in the memory.</summary>
    /// <param name="changedInstance">The changed object.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateCachedInstanceAsync(object changedInstance);
}
