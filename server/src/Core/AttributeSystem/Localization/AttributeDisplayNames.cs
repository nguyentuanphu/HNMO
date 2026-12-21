// <copyright file="AttributeDisplayNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Resources;

namespace HNMO.AttributeSystem;

/// <summary>
/// Provides localized display names and descriptions for built-in attributes and aggregate types while preserving customized database values.
/// </summary>
public static class AttributeDisplayNames
{
    private static readonly ResourceManager ResourceManager = new(
        "HNMO.AttributeSystem.Properties.AttributeTexts",
        typeof(AttributeDisplayNames).Assembly);

    /// <summary>
    /// Gets the localized display name for an <see cref="AttributeDefinition"/> if its designation matches the invariant resource entry exactly.
    /// </summary>
    /// <param name="attribute">The attribute definition.</param>
    /// <returns>The localized display name, or <see cref="AttributeDefinition.Designation"/> when customized or missing.</returns>
    public static string? GetDisplayName(this AttributeDefinition attribute)
    {
        var designation = attribute.Designation;
        var key = "Name_" + NormalizeKey(designation);
        var invariant = ResourceManager.GetString(key, CultureInfo.InvariantCulture);
        if (invariant is not null && string.Equals(invariant, designation, StringComparison.Ordinal))
        {
            return ResourceManager.GetString(key, CultureInfo.CurrentUICulture) ?? designation;
        }

        return designation;
    }

    /// <summary>
    /// Gets the localized description for an <see cref="AttributeDefinition"/> if both its designation and description match the invariant resource entries exactly.
    /// </summary>
    /// <param name="attribute">The attribute definition.</param>
    /// <returns>The localized description, or <see cref="AttributeDefinition.Description"/> when customized or missing.</returns>
    public static string? GetDisplayDescription(this AttributeDefinition attribute)
    {
        var designation = attribute.Designation;
        var description = attribute.Description;
        var normalized = NormalizeKey(designation);
        var nameKey = "Name_" + normalized;
        var descriptionKey = "Description_" + normalized;

        var invariantName = ResourceManager.GetString(nameKey, CultureInfo.InvariantCulture);
        var invariantDescription = ResourceManager.GetString(descriptionKey, CultureInfo.InvariantCulture);
        if (invariantName is not null
            && invariantDescription is not null
            && string.Equals(invariantName, designation, StringComparison.Ordinal)
            && string.Equals(invariantDescription, description, StringComparison.Ordinal))
        {
            return ResourceManager.GetString(descriptionKey, CultureInfo.CurrentUICulture) ?? description;
        }

        return description;
    }

    /// <summary>
    /// Gets the localized display label for an <see cref="AggregateType"/> value.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <returns>The localized label, or the enum member name if absent.</returns>
    public static string GetDisplayName(this AggregateType aggregateType)
    {
        var memberName = aggregateType.ToString();
        return ResourceManager.GetString("AggregateType_" + memberName, CultureInfo.CurrentUICulture) ?? memberName;
    }

    private static string NormalizeKey(string? designation)
    {
        if (string.IsNullOrEmpty(designation))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(designation.Length);
        for (int i = 0; i < designation.Length; i++)
        {
            var ch = designation[i];
            if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }
}
