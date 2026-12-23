// <copyright file="MaintenanceDuplicateRemoval.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Serialization;

/// <summary>
/// What the removal of duplicate items did.
/// </summary>
/// <param name="Removed">The number of removed copies.</param>
/// <param name="Errors">The errors which occurred; the other items were still worked on.</param>
public sealed record MaintenanceDuplicateRemoval(int Removed, [property: JsonIgnore] IReadOnlyList<Exception> Errors)
{
    /// <summary>Gets the number of errors. The audit log takes this one, because it can't write exceptions.</summary>
    public int ErrorCount => this.Errors.Count;
}
