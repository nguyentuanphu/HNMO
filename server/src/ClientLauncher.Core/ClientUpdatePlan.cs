// <copyright file="ClientUpdatePlan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System.Collections.Generic;

/// <summary>
/// Computed update plan containing verified manifest metadata and only the files that need downloading.
/// </summary>
/// <param name="TargetVersion">Manifest client version.</param>
/// <param name="GenerationId">Manifest generation/build ID.</param>
/// <param name="FilesToUpdate">Files missing locally or differing in SHA-256/size.</param>
/// <param name="TotalDownloadBytes">Sum of expected bytes across <paramref name="FilesToUpdate"/>.</param>
public sealed record ClientUpdatePlan(
    string TargetVersion,
    string GenerationId,
    IReadOnlyList<ClientManifestFileEntry> FilesToUpdate,
    long TotalDownloadBytes);
