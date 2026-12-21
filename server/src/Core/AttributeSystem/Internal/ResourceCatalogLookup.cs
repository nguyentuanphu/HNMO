// <copyright file="ResourceCatalogLookup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

using System.Globalization;
using System.Resources;

/// <summary>
/// Performs invariant-guarded localized lookups against the embedded <c>AttributeTexts</c> resource table.
/// </summary>
internal static class ResourceCatalogLookup
{
    private const string EmbeddedTableBaseName = "HNMO.AttributeSystem.Properties.AttributeTexts";
    private const string TitleKeyPrefix = "Name_";
    private const string SummaryKeyPrefix = "Description_";
    private const string RoleKeyPrefix = "AggregateType_";

    private static readonly ResourceManager Catalog = new(
        EmbeddedTableBaseName,
        typeof(ResourceCatalogLookup).Assembly);

    /// <summary>
    /// Resolves the localized display name for <paramref name="definition"/> when its designation matches the invariant entry.
    /// </summary>
    internal static string? ResolveTitle(AttributeDefinition definition)
    {
        string? rawDesignation = definition.Designation;
        string suffix = StripNonAsciiAlphanumerics(rawDesignation);
        string resourceKey = string.Concat(TitleKeyPrefix, suffix);

        string? baselineTitle = Catalog.GetString(resourceKey, CultureInfo.InvariantCulture);
        if (baselineTitle is not null && string.Equals(baselineTitle, rawDesignation, StringComparison.Ordinal))
        {
            return Catalog.GetString(resourceKey, CultureInfo.CurrentUICulture) ?? rawDesignation;
        }

        return rawDesignation;
    }

    /// <summary>
    /// Resolves the localized description for <paramref name="definition"/> when both designation and description match invariant entries.
    /// </summary>
    internal static string? ResolveSummary(AttributeDefinition definition)
    {
        string? rawDesignation = definition.Designation;
        string? rawSummary = definition.Description;
        string suffix = StripNonAsciiAlphanumerics(rawDesignation);
        string titleKey = string.Concat(TitleKeyPrefix, suffix);
        string summaryKey = string.Concat(SummaryKeyPrefix, suffix);

        string? baselineTitle = Catalog.GetString(titleKey, CultureInfo.InvariantCulture);
        string? baselineSummary = Catalog.GetString(summaryKey, CultureInfo.InvariantCulture);

        bool unmodified = baselineTitle is not null
            && baselineSummary is not null
            && string.Equals(baselineTitle, rawDesignation, StringComparison.Ordinal)
            && string.Equals(baselineSummary, rawSummary, StringComparison.Ordinal);

        return unmodified
            ? Catalog.GetString(summaryKey, CultureInfo.CurrentUICulture) ?? rawSummary
            : rawSummary;
    }

    /// <summary>
    /// Resolves the localized label for <paramref name="role"/>, falling back to its enum identifier.
    /// </summary>
    internal static string ResolveRoleLabel(AggregateType role)
    {
        string enumToken = role.ToString();
        string resourceKey = string.Concat(RoleKeyPrefix, enumToken);
        return Catalog.GetString(resourceKey, CultureInfo.CurrentUICulture) ?? enumToken;
    }

    private static string StripNonAsciiAlphanumerics(string? source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return string.Empty;
        }

        Span<char> scratch = source.Length <= 128
            ? stackalloc char[source.Length]
            : new char[source.Length];

        int written = 0;
        foreach (char ch in source)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                scratch[written++] = ch;
            }
        }

        return written == source.Length
            ? source
            : new string(scratch[..written]);
    }
}
