// <copyright file="EngagementValidationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Result of validating an <see cref="EngagementConfiguration"/>.</summary>
/// <param name="IsValid"><c>true</c> when all checks passed.</param>
/// <param name="ErrorsEn">English validation errors.</param>
/// <param name="ErrorsVi">Vietnamese validation errors.</param>
public sealed record EngagementValidationResult(bool IsValid, IReadOnlyList<string> ErrorsEn, IReadOnlyList<string> ErrorsVi);
