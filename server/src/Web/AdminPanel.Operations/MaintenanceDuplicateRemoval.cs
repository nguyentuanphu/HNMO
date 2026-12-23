// <copyright file="MaintenanceDuplicateRemoval.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>
/// What the removal of duplicate items did.
/// </summary>
/// <param name="Removed">The number of removed copies.</param>
/// <param name="Errors">The errors which occurred; the other items were still worked on.</param>
public sealed record MaintenanceDuplicateRemoval(int Removed, IReadOnlyList<Exception> Errors);
