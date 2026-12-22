// <copyright file="LiveEventInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>An event of a game server and when it runs next.</summary>
/// <param name="EventType">The type.</param>
/// <param name="DisplayName">The name for people.</param>
/// <param name="Enabled">If set to <c>true</c>, it is enabled.</param>
/// <param name="State">The state.</param>
/// <param name="NextRunUtc">The time of the next run.</param>
/// <param name="Duration">The duration.</param>
public sealed record LiveEventInfo(string EventType, string DisplayName, bool Enabled, string State, DateTimeOffset? NextRunUtc, TimeSpan Duration);
