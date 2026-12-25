// <copyright file="ItemTraceEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>An item has changed its owner or its place.</summary>
/// <param name="Id">The identifier.</param>
/// <param name="Serial">The serial of the item.</param>
/// <param name="EventKind">What has happened.</param>
/// <param name="ActorAccount">The account which has done it.</param>
/// <param name="ActorCharacter">The character which has done it.</param>
/// <param name="TargetAccount">The account which has the item now.</param>
/// <param name="TargetCharacter">The character which has the item now.</param>
/// <param name="Details">What else is known.</param>
/// <param name="OccurredAtUtc">The time.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record ItemTraceEvent(
    Guid Id,
    Guid Serial,
    string EventKind,
    string? ActorAccount,
    string? ActorCharacter,
    string? TargetAccount,
    string? TargetCharacter,
    string Details,
    DateTimeOffset OccurredAtUtc);
