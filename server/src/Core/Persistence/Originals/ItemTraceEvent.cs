// <copyright file="ItemTraceEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>An item has changed its owner or its place.</summary>
/// <param name="Id">The identifier.</param>
/// <param name="Serial">The serial of the item.</param>
/// <param name="EventKind">What has happened.</param>
/// <param name="OccurredAtUtc">The time.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone. Unconfirmed: its members, which follow the table.</remarks>
public sealed record ItemTraceEvent(Guid Id, Guid Serial, string EventKind, DateTimeOffset OccurredAtUtc);
