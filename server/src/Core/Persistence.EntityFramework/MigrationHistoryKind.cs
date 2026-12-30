// <copyright file="MigrationHistoryKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Classifies the applied EF migration history found in an existing PostgreSQL database.</summary>
public enum MigrationHistoryKind
{
    /// <summary>No applied migration records exist.</summary>
    Empty = 0,

    /// <summary>Contains the current Core baseline migration (<c>20261225024943_GameBaseline</c>).</summary>
    Baseline = 1,

    /// <summary>Matches the supported 1.0.9 final migration (<c>20261225070000</c> or <c>20261225070000_*</c>) and can be upgraded in place.</summary>
    Legacy109 = 2,

    /// <summary>Contains unrecognized or older migration records and must not be modified automatically.</summary>
    Unknown = 3,
}
