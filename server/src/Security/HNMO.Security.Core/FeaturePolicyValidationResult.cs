// <copyright file="FeaturePolicyValidationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>Result of validating a signed Hub <c>featurePolicy</c> envelope.</summary>
/// <param name="Status">Detailed validation status.</param>
/// <param name="IsValid"><c>true</c> only when all cryptographic and policy checks succeeded.</param>
/// <param name="Message">Human-readable validation summary.</param>
/// <param name="Claims">
/// Parsed signed claims when signature, envelope, and machine checks succeeded (present on
/// <see cref="FeaturePolicyStatus.Valid"/> and signature/machine-verified <see cref="FeaturePolicyStatus.Expired"/>).
/// </param>
public sealed record FeaturePolicyValidationResult(
    FeaturePolicyStatus Status,
    bool IsValid,
    string Message,
    FeaturePolicyClaims? Claims = null);
