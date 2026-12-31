// <copyright file="CrossSeasonSessionResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Outcome of attempting to register an exclusive cross-season login session.</summary>
/// <param name="Acquired"><c>true</c> if the session was acquired (or refreshed by the same season and server); otherwise <c>false</c>.</param>
/// <param name="ExistingSession">When <paramref name="Acquired"/> is <c>false</c>, the active session blocking login.</param>
public readonly record struct CrossSeasonSessionResult(bool Acquired, ActiveCrossSeasonSession? ExistingSession);
