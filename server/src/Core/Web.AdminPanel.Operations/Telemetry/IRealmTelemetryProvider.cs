// <copyright file="IRealmTelemetryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations.Telemetry;

using System.Threading;
using HNMO.Interfaces;

/// <summary>Supplies lightweight realm freshness, bandwidth, and spectator telemetry to AdminPanel consumers.</summary>
public interface IRealmTelemetryProvider
{
    /// <summary>Gets the latest telemetry snapshot for a single realm, or <c>null</c> if unknown.</summary>
    /// <param name="realmId">The realm identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The telemetry snapshot, or <c>null</c>.</returns>
    ValueTask<RealmHealthTelemetry?> GetRealmTelemetryAsync(string realmId, CancellationToken cancellationToken = default);

    /// <summary>Gets the latest telemetry snapshots for all known realms.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The telemetry snapshots ordered by realm identifier.</returns>
    ValueTask<IReadOnlyList<RealmHealthTelemetry>> GetAllRealmsTelemetryAsync(CancellationToken cancellationToken = default);
}
