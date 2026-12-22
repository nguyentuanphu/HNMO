// <copyright file="AdminUserMutationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>The result of a change of an administrator.</summary>
/// <remarks>Unconfirmed: the order of the values.</remarks>
public enum AdminUserMutationResult
{
    /// <summary>The change was made.</summary>
    Succeeded,

    /// <summary>There is no such user.</summary>
    NotFound,

    /// <summary>Without this user, nobody could administrate the server anymore.</summary>
    LastAdministrator,

    /// <summary>An active administrator can't delete the own user.</summary>
    CannotDeleteSelf,
}
