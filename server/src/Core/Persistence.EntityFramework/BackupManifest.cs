// <copyright file="BackupManifest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Metadata manifest describing a database backup payload.</summary>
/// <param name="DatabaseName">The source database name.</param>
/// <param name="LengthBytes">Payload byte length.</param>
/// <param name="Sha256Hex">Lowercase SHA-256 hex digest of the payload.</param>
/// <param name="CreatedAtUtc">Creation timestamp in UTC.</param>
public sealed record BackupManifest(string DatabaseName, long LengthBytes, string Sha256Hex, DateTimeOffset CreatedAtUtc);
