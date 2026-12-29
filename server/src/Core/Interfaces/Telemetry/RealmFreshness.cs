// <copyright file="RealmFreshness.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Freshness classification of a realm telemetry heartbeat.</summary>
public enum RealmFreshness
{
    /// <summary>The realm is connected and its latest heartbeat is within the staleness threshold.</summary>
    Fresh = 0,

    /// <summary>The realm is connected, but its latest heartbeat exceeded the staleness threshold.</summary>
    Stale = 1,

    /// <summary>The realm is disconnected or has not yet reported a heartbeat.</summary>
    Offline = 2,
}
