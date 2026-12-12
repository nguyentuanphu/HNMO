// <copyright file="BackupOrigin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Where a save backup comes from (<see cref="ControlOperations.InspectBackupOrigin"/>).</summary>
/// <param name="FromOtherFolder">
/// Whether the backup was taken in another HNMO folder: it holds an install id, and this folder has another one or none
/// yet. Only then does a restore need the host's <see cref="InstallIdChoice"/>.
/// </param>
/// <param name="BackupHasInstallId">Whether the backup holds an install id (older or brand-new folders may not).</param>
/// <param name="ThisFolderHasInstallId">Whether this folder has an install id already.</param>
public sealed record BackupOrigin(bool FromOtherFolder, bool BackupHasInstallId, bool ThisFolderHasInstallId);
