// <copyright file="StoredReference.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Model;

/// <summary>Reads the identifiers of objects to which others refer.</summary>
internal static class StoredReference
{
    /// <summary>Gets the identifier for the column of a reference.</summary>
    /// <param name="value">The object.</param>
    /// <returns>The identifier, or <c>null</c> without an object or as long as it has no identifier. Then the column gets it when the object is saved.</returns>
    public static Guid? GetStoredId(this object? value) => value?.GetId() is { } id && id != Guid.Empty ? id : null;
}
