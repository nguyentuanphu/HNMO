// <copyright file="InterruptedRestoreNotice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A notice about an interrupted restore or a copy which it has left, for the administration.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="DatabaseName">The name of the database.</param>
/// <param name="CopyName">The name of the copy, if one was involved.</param>
/// <param name="RecordedAtUtc">When it was noticed.</param>
/// <param name="EnglishMessage">The message in English.</param>
/// <param name="VietnameseMessage">The message in Vietnamese.</param>
public sealed record InterruptedRestoreNotice(
    InterruptedRestoreNoticeKind Kind,
    string DatabaseName,
    string? CopyName,
    DateTimeOffset RecordedAtUtc,
    string EnglishMessage,
    string VietnameseMessage);
