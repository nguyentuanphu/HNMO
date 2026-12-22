// <copyright file="LegacyBackupUnverifiedException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;

/// <summary>
/// Raised when restoring a genuine pre-manifest or format-1 backup lacking SHA-256 checksums without explicit
/// host confirmation (<c>allowLegacyUnverified</c>). Forged downgraded archives carrying partial checksums throw
/// <see cref="System.IO.InvalidDataException"/> instead and are never eligible for confirmation.
/// </summary>
public sealed class LegacyBackupUnverifiedException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="LegacyBackupUnverifiedException"/> class.</summary>
    /// <param name="message">Localized EN/VI explanation prompting confirmation.</param>
    public LegacyBackupUnverifiedException(string message)
        : base(message)
    {
    }
}
