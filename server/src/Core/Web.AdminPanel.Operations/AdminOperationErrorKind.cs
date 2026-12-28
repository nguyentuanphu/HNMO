// <copyright file="AdminOperationErrorKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Categorizes failures thrown by admin operations.</summary>
public enum AdminOperationErrorKind
{
    /// <summary>State conflict or invalid precondition.</summary>
    Conflict,

    /// <summary>Caller lacks required role, permission, or feature gate.</summary>
    Forbidden,

    /// <summary>Caller supplied invalid arguments.</summary>
    InvalidInput,

    /// <summary>Required service or storage is unavailable.</summary>
    Unavailable,

    /// <summary>Persistence commit outcome could not be verified.</summary>
    Uncertain,
}
