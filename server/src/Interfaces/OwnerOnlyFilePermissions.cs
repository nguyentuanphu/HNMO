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
    /// Creates a new file with owner-only permissions applied at creation time (Unix <c>0600</c> via
    /// <see cref="FileStreamOptions.UnixCreateMode"/>; Windows protected owner + <c>SYSTEM</c> ACL passed
    /// to <c>CreateFile</c>, falling back to immediate pre-write ACL restriction if unsupported).
    /// </summary>
    /// <param name="filePath">Target file path (must not already exist).</param>
    /// <param name="onError">Optional callback invoked if the OS rejects a fallback ACL change.</param>
    /// <returns>An open writable <see cref="FileStream"/> positioned at byte 0.</returns>
    public static FileStream CreateOwnerOnlyFile(string filePath, Action<Exception>? onError = null)
    {
        if (OperatingSystem.IsWindows())
        {
            return CreateWindowsOwnerOnlyFile(filePath, onError);
        }

        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = OwnerOnlyFileMode,
        };
        return new FileStream(filePath, options);
    }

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
    private static FileStream CreateWindowsOwnerOnlyFile(string filePath, Action<Exception>? onError)
    {
        var ownerSid = WindowsIdentity.GetCurrent().User;
        if (ownerSid is null)
        {
            return new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }

        try
        {
            var security = new FileSecurity();
            ClearAndGrantOwnerAndSystem(security, ownerSid, InheritanceFlags.None);
            return new FileInfo(filePath).Create(
                FileMode.CreateNew,
                FileSystemRights.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.None,
                security);
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or IdentityNotMappedException or UnauthorizedAccessException)
        {
            // Fall back to CreateNew + immediate pre-write ACL restriction if the filesystem rejects create-time ACLs.
            var fs = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                RestrictFile(filePath, onError);
                return fs;
            }
            catch
            {
                fs.Dispose();
                throw;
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
