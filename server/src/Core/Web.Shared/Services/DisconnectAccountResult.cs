// <copyright file="DisconnectAccountResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Result of a logged-in account disconnect operation.</summary>
/// <param name="Outcome">The disconnect outcome.</param>
/// <param name="BlockApplied">Whether an account block was applied.</param>
public sealed record DisconnectAccountResult(DisconnectAccountOutcome Outcome, bool BlockApplied);
