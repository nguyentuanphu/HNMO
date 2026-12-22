// <copyright file="CommunityHighlightEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Something happened that is worth telling the community.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="Category">The category.</param>
/// <param name="HeadlineEn">The headline in English.</param>
/// <param name="HeadlineVi">The headline in Vietnamese.</param>
/// <param name="SubjectName">The name of the subject, if there is one.</param>
/// <param name="Detail">A detail, if there is one.</param>
/// <remarks>HNMO has its own file for this event. This one stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record CommunityHighlightEvent(byte ServerId, DateTime TimestampUtc, string Category, string HeadlineEn, string HeadlineVi, string? SubjectName, string? Detail) : GameEvent(ServerId, TimestampUtc);
