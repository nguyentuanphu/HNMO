// <copyright file="PakVerificationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System.Collections.Generic;

/// <summary>
/// Result of verifying local client files and <c>Data/hnmo.pak</c> against <c>hnmo.pak.manifest.json</c>.
/// </summary>
/// <param name="IsValid"><c>true</c> if all checked files passed digest and signature validation.</param>
/// <param name="CheckedFileCount">Number of files verified.</param>
/// <param name="UsedCachedHash"><c>true</c> if size+timestamp cache satisfied a Play check without re-hashing.</param>
/// <param name="Mismatches">List of missing, mismatched, or invalid entries.</param>
/// <param name="ErrorMessage">Optional human-readable diagnostic.</param>
public sealed record PakVerificationResult(
    bool IsValid,
    int CheckedFileCount,
    bool UsedCachedHash,
    IReadOnlyList<string> Mismatches,
    string? ErrorMessage = null);
