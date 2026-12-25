// <copyright file="FeatureStateWrite.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>The state of a feature, which is saved with an operation.</summary>
/// <param name="Feature">The feature.</param>
/// <param name="ScopeId">To whom or what the state belongs.</param>
/// <param name="PayloadJson">The state.</param>
/// <param name="UpdatedAtUtc">The time of the change.</param>
/// <param name="ExpiresAtUtc">The time at which the state ends, if it does.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record FeatureStateWrite(string Feature, string ScopeId, string PayloadJson, DateTimeOffset UpdatedAtUtc, DateTimeOffset? ExpiresAtUtc = null);
