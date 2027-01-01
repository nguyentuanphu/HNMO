// <copyright file="StaffPermissionCheckResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Outcome of checking whether a staff character may execute a command.</summary>
/// <param name="Allowed"><c>true</c> if execution is allowed; otherwise <c>false</c>.</param>
/// <param name="RequiredGroup">The permission group required by the command (unknown commands require <see cref="GmPermission.EditCharacter"/>).</param>
/// <param name="Reason">Reason code for the decision.</param>
public sealed record StaffPermissionCheckResult(bool Allowed, GmPermission RequiredGroup, string Reason);
