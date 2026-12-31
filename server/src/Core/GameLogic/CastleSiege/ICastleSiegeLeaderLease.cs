// <copyright file="ICastleSiegeLeaderLease.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>A lease ensuring only one server process decides the castle siege for a given database at a time.</summary>
public interface ICastleSiegeLeaderLease : IDisposable
{
    /// <summary>Attempts to acquire (or confirm ownership of) the leader lease without blocking.</summary>
    /// <returns><c>true</c> if this process holds the lease; otherwise <c>false</c>.</returns>
    bool TryAcquire();

    /// <summary>Releases the leader lease if held by this process.</summary>
    void Release();
}
