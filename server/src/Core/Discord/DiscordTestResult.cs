// <copyright file="DiscordTestResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Result of <see cref="DiscordIntegration.SendTestMessageAsync"/> (§2.2).</summary>
public sealed record DiscordTestResult(DiscordTestOutcome Outcome, string? ErrorMessage = null);
