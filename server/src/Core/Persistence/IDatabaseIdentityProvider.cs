// <copyright file="IDatabaseIdentityProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Exposes a credential-free key identifying the backing database for cross-process coordination.</summary>
public interface IDatabaseIdentityProvider
{
    /// <summary>Gets a normalized key identifying the database, or <c>null</c> when unavailable.</summary>
    string? DatabaseKey { get; }
}
