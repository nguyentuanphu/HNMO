// <copyright file="LiveEventInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>An event of a game server and when it starts next.</summary>
/// <param name="Type">The type.</param>
/// <param name="Name">The name for people.</param>
/// <param name="Enabled">If set to <c>true</c>, it is enabled.</param>
/// <param name="Active">If set to <c>true</c>, it is running.</param>
/// <param name="StartsIn">The time until the next start, if it is known.</param>
/// <param name="Participants">The number of participants.</param>
public sealed record LiveEventInfo(string Type, string Name, bool Enabled, bool Active, TimeSpan? StartsIn, int Participants = 0);
