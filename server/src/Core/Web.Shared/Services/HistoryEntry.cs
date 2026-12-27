// <copyright file="HistoryEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Represents a visited page entry in <see cref="NavigationHistory"/>.</summary>
/// <param name="Uri">The visited URI.</param>
/// <param name="Title">The page title.</param>
public sealed record HistoryEntry(string Uri, string Title);
