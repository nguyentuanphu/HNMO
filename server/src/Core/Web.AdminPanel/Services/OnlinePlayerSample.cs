// <copyright file="OnlinePlayerSample.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Represents a timestamped online player count sample (§2.6).</summary>
/// <param name="Timestamp">Sample UTC timestamp.</param>
/// <param name="Count">Online player count.</param>
public sealed record OnlinePlayerSample(DateTime Timestamp, int Count);
