// <copyright file="OwnerOnlyFilePermissions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

/// <summary>
/// Applies restrictive owner-only filesystem permissions for sensitive host files and directories:
/// protected Windows ACL granting <c>FullControl</c> solely to the owning account and <c>SYSTEM</c>,
/// or Unix <c>0600</c>/<c>0700</c> modes on Linux/macOS.
/// </summary>
public static class OwnerOnlyFilePermissions
{
    /// <summary>Unix mode for owner-only files (<c>0600</c>).</summary>
    public const UnixFileMode OwnerOnlyFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Unix mode for owner-only directories (<c>0700</c>).</summary>
    public const UnixFileMode OwnerOnlyDirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// Restricts permissions on <paramref name="filePath"/> to the owner and <c>SYSTEM</c> (Windows)
    /// or <c>0600</c> (Unix).
    /// </summary>
    /// <param name="filePath">Target file path.</param>
    /// <param name="onError">Optional callback invoked if the OS rejects the ACL/mode change.</param>
    public static void RestrictFile(string filePath, Action<Exception>? onError = null)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                RestrictWindowsFile(filePath);
            }
            else
            {
                File.SetUnixFileMode(filePath, OwnerOnlyFileMode);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or IdentityNotMappedException)
        {
            if (onError is not null)
            {
                onError(ex);
            }
            else
            {
                Trace.TraceWarning($"[HNMO OwnerOnlyFilePermissions] Failed to restrict file permissions on '{filePath}': {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Restricts permissions on <paramref name="directoryPath"/> to the owner and <c>SYSTEM</c> (Windows)
    /// or <c>0700</c> (Unix).
    /// </summary>
    /// <param name="directoryPath">Target directory path.</param>
    /// <param name="onError">Optional callback invoked if the OS rejects the ACL/mode change.</param>
    public static void RestrictDirectory(string directoryPath, Action<Exception>? onError = null)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                RestrictWindowsDirectory(directoryPath);
            }
            else
            {
                File.SetUnixFileMode(directoryPath, OwnerOnlyDirectoryMode);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or IdentityNotMappedException)
        {
            if (onError is not null)
            {
                onError(ex);
            }
            else
            {
                Trace.TraceWarning($"[HNMO OwnerOnlyFilePermissions] Failed to restrict directory permissions on '{directoryPath}': {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RestrictWindowsFile(string filePath)
    {
        var ownerSid = WindowsIdentity.GetCurrent().User;
        if (ownerSid is null)
        {
            return;
        }

        var info = new FileInfo(filePath);
        var security = info.GetAccessControl();
        ClearAndGrantOwnerAndSystem(security, ownerSid, InheritanceFlags.None);
        info.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void RestrictWindowsDirectory(string directoryPath)
    {
        var ownerSid = WindowsIdentity.GetCurrent().User;
        if (ownerSid is null)
        {
            return;
        }

        var info = new DirectoryInfo(directoryPath);
        var security = info.GetAccessControl();
        ClearAndGrantOwnerAndSystem(security, ownerSid, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        info.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void ClearAndGrantOwnerAndSystem(FileSystemSecurity security, SecurityIdentifier ownerSid, InheritanceFlags inheritance)
    {
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            security.RemoveAccessRuleSpecific(rule);
        }

        security.AddAccessRule(new FileSystemAccessRule(ownerSid, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        if (!ownerSid.Equals(systemSid))
        {
            security.AddAccessRule(new FileSystemAccessRule(systemSid, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        }
    }
}
