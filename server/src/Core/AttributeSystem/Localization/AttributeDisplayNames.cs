// <copyright file="AttributeDisplayNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Extension methods resolving localized display titles and descriptions for built-in attributes and aggregation modes.
/// </summary>
public static class AttributeDisplayNames
{
    /// <summary>
    /// Returns the localized display name when <paramref name="attribute"/> matches the invariant resource entry, or its raw designation otherwise.
    /// </summary>
    /// <param name="attribute">The attribute definition to inspect.</param>
    /// <returns>The localized or custom designation string.</returns>
    public static string? GetDisplayName(this AttributeDefinition attribute)
    {
        return ResourceCatalogLookup.ResolveTitle(attribute);
    }

    /// <summary>
    /// Returns the localized description when both designation and description on <paramref name="attribute"/> match invariant entries.
    /// </summary>
    /// <param name="attribute">The attribute definition to inspect.</param>
    /// <returns>The localized or custom description string.</returns>
    public static string? GetDisplayDescription(this AttributeDefinition attribute)
    {
        return ResourceCatalogLookup.ResolveSummary(attribute);
    }

    /// <summary>
    /// Returns the localized label for <paramref name="aggregateType"/>, falling back to its enum member name.
    /// </summary>
    /// <param name="aggregateType">The aggregation role to format.</param>
    /// <returns>The localized aggregation label.</returns>
    public static string GetDisplayName(this AggregateType aggregateType)
    {
        return ResourceCatalogLookup.ResolveRoleLabel(aggregateType);
    }
}
