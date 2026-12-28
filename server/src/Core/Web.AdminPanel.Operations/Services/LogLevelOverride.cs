// <copyright file="LogLevelOverride.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Represents a per-source Serilog minimum log-level override (§3.7).</summary>
/// <param name="Source">The logger source prefix.</param>
/// <param name="Level">The minimum log level.</param>
public sealed record LogLevelOverride(string Source, string Level);
