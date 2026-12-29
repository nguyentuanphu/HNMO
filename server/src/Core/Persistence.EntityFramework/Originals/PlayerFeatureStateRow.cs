// <copyright file="PlayerFeatureStateRow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Originals;

/// <summary>Represents a row loaded from <c>hnmo.player_feature_state</c>.</summary>
/// <param name="Feature">The feature key.</param>
/// <param name="ScopeId">The scope identifier (account login, character, or guild key).</param>
/// <param name="PayloadJson">The raw JSONB payload text.</param>
/// <param name="UpdatedAtUtc">The last update timestamp in UTC.</param>
/// <param name="ExpiresAtUtc">Optional expiration timestamp in UTC.</param>
/// <param name="Version">The optimistic concurrency version counter.</param>
public sealed record PlayerFeatureStateRow(
    string Feature,
    string ScopeId,
    string PayloadJson,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    long Version);
