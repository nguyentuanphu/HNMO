// <copyright file="SetupValidationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Validation outcome with optional sanitized value and bilingual EN/VI errors.</summary>
/// <param name="IsValid">Whether validation succeeded.</param>
/// <param name="NormalizedValue">Sanitized normalized value when valid.</param>
/// <param name="ErrorEn">English error message when invalid.</param>
/// <param name="ErrorVi">Vietnamese error message when invalid.</param>
public sealed record SetupValidationResult(bool IsValid, string? NormalizedValue, string ErrorEn, string ErrorVi);
