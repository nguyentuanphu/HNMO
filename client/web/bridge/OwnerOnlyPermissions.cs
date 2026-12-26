// <copyright file="OwnerOnlyPermissions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.Diagnostics;
using System.IO;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

namespace HNMO.Web;

/// <summary>
/// Applies restrictive owner-only filesystem permissions (Windows ACL granting owner and <c>SYSTEM</c>
/// without inherited Users/Everyone rules, Unix 0600/0700 modes) for sensitive per-host keys and temporary
/// database rollback snapshots.
/// </summary>
internal static class OwnerOnlyPermissions
{
    public static FileStream CreateOwnerOnlyFile(string filePath, ILogger? logger = null)
        => OwnerOnlyFilePermissions.CreateOwnerOnlyFile(filePath, ex =>
        {
            logger?.LogWarning(ex, "OwnerOnlyPermissions failed to restrict file permissions on '{Path}'.", filePath);
            Trace.TraceWarning($"[HNMO OwnerOnlyPermissions] Failed to restrict file permissions on '{filePath}': {ex.GetType().Name}: {ex.Message}");
        });

    public static void RestrictFile(string filePath, ILogger? logger = null)
        => OwnerOnlyFilePermissions.RestrictFile(filePath, ex =>
        {
            logger?.LogWarning(ex, "OwnerOnlyPermissions failed to restrict file permissions on '{Path}'.", filePath);
            Trace.TraceWarning($"[HNMO OwnerOnlyPermissions] Failed to restrict file permissions on '{filePath}': {ex.GetType().Name}: {ex.Message}");
        });

    public static void RestrictDirectory(string directoryPath, ILogger? logger = null)
        => OwnerOnlyFilePermissions.RestrictDirectory(directoryPath, ex =>
        {
            logger?.LogWarning(ex, "OwnerOnlyPermissions failed to restrict directory permissions on '{Path}'.", directoryPath);
            Trace.TraceWarning($"[HNMO OwnerOnlyPermissions] Failed to restrict directory permissions on '{directoryPath}': {ex.GetType().Name}: {ex.Message}");
        });
}
