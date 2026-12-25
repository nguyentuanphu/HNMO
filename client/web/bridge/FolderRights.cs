// <copyright file="FolderRights.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web;

using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

/// <summary>
/// Makes sure that the user who starts HNMO has rights of their own in the save folder.
/// </summary>
/// <remarks>
/// PostgreSQL gives up the administrator's rights before it creates or opens a database. In a folder which only
/// administrators may write to (for example one made by a program which ran as administrator), HNMO itself can write, but the
/// database fails with "Permission denied".
/// </remarks>
internal static class FolderRights
{
    /// <summary>
    /// Gives the current user full rights in the folder when no rule of the folder gives them any without the
    /// administrator's rights. Nobody loses a right by it. Only Windows needs this.
    /// </summary>
    /// <param name="folder">The folder; one which doesn't exist is left alone.</param>
    /// <param name="logger">The logger.</param>
    /// <returns><c>true</c>, if a right was added.</returns>
    internal static bool EnsureForCurrentUser(string folder, ILogger? logger = null)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(folder))
        {
            return false;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User is not { } user || user.IsWellKnown(WellKnownSidType.LocalSystemSid))
            {
                return false;
            }

            var info = new DirectoryInfo(folder);
            var security = info.GetAccessControl(AccessControlSections.Access);
            if (HasOwnRights(security, user))
            {
                return false;
            }

            security.AddAccessRule(new FileSystemAccessRule(
                user,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            info.SetAccessControl(security);
            logger?.LogInformation("Only administrators could write to {Folder}; the user of this computer who starts HNMO can now, too.", folder);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The start goes on: if the folder really can't be used, the step which needs it says so.
            logger?.LogWarning(ex, "The rights of {Folder} couldn't be checked or changed.", folder);
            return false;
        }
    }

    /// <summary>
    /// Whether the rules let the user change files in the folder and below it without the rights of an administrator.
    /// </summary>
    /// <param name="security">The rules of the folder.</param>
    /// <param name="user">The user.</param>
    /// <returns><c>true</c>, if they do.</returns>
    [SupportedOSPlatform("windows")]
    internal static bool HasOwnRights(DirectorySecurity security, SecurityIdentifier user)
    {
        const InheritanceFlags Below = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType == AccessControlType.Allow
                && (rule.FileSystemRights & FileSystemRights.Modify) == FileSystemRights.Modify
                && (rule.InheritanceFlags & Below) == Below
                && rule.PropagationFlags == PropagationFlags.None
                && rule.IdentityReference is SecurityIdentifier sid
                && (sid == user
                    || sid.IsWellKnown(WellKnownSidType.WorldSid)
                    || sid.IsWellKnown(WellKnownSidType.AuthenticatedUserSid)
                    || sid.IsWellKnown(WellKnownSidType.BuiltinUsersSid)))
            {
                return true;
            }
        }

        return false;
    }
}
