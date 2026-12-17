// <copyright file="OwnerOnlyPermissions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace HNMO.Web;

/// <summary>
/// Applies restrictive owner-only filesystem permissions (Windows ACL without inherited Users/Everyone rules,
/// Unix 0600/0700 modes) for sensitive per-host keys and temporary database rollback snapshots.
/// </summary>
internal static class OwnerOnlyPermissions
{
    public static void RestrictFile(string filePath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                RestrictWindowsFile(filePath);
            }
            else
            {
                File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or IdentityNotMappedException)
        {
        }
    }

    public static void RestrictDirectory(string directoryPath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                RestrictWindowsDirectory(directoryPath);
            }
            else
            {
                File.SetUnixFileMode(directoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or IdentityNotMappedException)
        {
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
        ClearAndGrantOwner(security, ownerSid, InheritanceFlags.None);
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
        ClearAndGrantOwner(security, ownerSid, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        info.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void ClearAndGrantOwner(FileSystemSecurity security, SecurityIdentifier ownerSid, InheritanceFlags inheritance)
    {
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            security.RemoveAccessRuleSpecific(rule);
        }

        security.AddAccessRule(new FileSystemAccessRule(ownerSid, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
    }
}
