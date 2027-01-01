// <copyright file="SetupSeasonValidationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Result of validating active season selection in Step 1.</summary>
/// <param name="IsValid">Whether the selection is valid.</param>
/// <param name="AutoPlayLockedOff">True when Classic mode is included, locking auto-play off.</param>
/// <param name="ErrorEn">English error message when invalid.</param>
/// <param name="ErrorVi">Vietnamese error message when invalid.</param>
public sealed record SetupSeasonValidationResult(bool IsValid, bool AutoPlayLockedOff, string ErrorEn, string ErrorVi);
