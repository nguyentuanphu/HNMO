// <copyright file="ConfigurationSearchIndexer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Web.Shared;

/// <summary>Builds a bounded depth-5 search index across <see cref="GameConfiguration"/> (§2.6, §5.5).</summary>
public sealed class ConfigurationSearchIndexer
{
    /// <summary>Minimum search query length.</summary>
    public const int MinimumQueryLength = 2;

    /// <summary>Maximum number of search results returned.</summary>
    public const int MaxResults = 15;

    /// <summary>Maximum object traversal depth.</summary>
    public const int MaxDepth = 5;

    private readonly List<ConfigurationSearchEntry> _entries = [];

    /// <summary>Gets the visited object set used for cycle detection.</summary>
    public HashSet<object> Visited { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the indexed entries.</summary>
    public IReadOnlyList<ConfigurationSearchEntry> Entries => this._entries;

    /// <summary>Gets the count of traversed collection properties.</summary>
    public int CollectionProperties { get; private set; }

    /// <summary>Gets the count of indexed scalar properties.</summary>
    public int ScalarProperties { get; private set; }

    /// <summary>Indexes <paramref name="configuration"/> up to <see cref="MaxDepth"/>.</summary>
    /// <param name="configuration">The root game configuration.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public Task BuildSearchIndexAsync(GameConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        this.Visited.Clear();
        this._entries.Clear();
        this.CollectionProperties = 0;
        this.ScalarProperties = 0;

        this.IndexObject(configuration, "GameConfiguration", depth: 0, cancellationToken);
        return Task.CompletedTask;
    }

    /// <summary>Queries the index for <paramref name="query"/> (min length 2, max 15 results).</summary>
    /// <param name="query">The search query.</param>
    /// <returns>Matching entries.</returns>
    public IReadOnlyList<ConfigurationSearchEntry> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var trimmed = query.Trim();
        if (trimmed.Length < MinimumQueryLength)
        {
            return [];
        }

        return this._entries
            .Where(e => e.DisplayName.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                        || e.MatchText.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            .Take(MaxResults)
            .ToList();
    }

    private void IndexObject(object? obj, string path, int depth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (obj is null || depth > MaxDepth || !this.Visited.Add(obj))
        {
            return;
        }

        var type = obj.GetType();
        var id = obj.GetId();
        var name = obj.GetName();
        if (!string.IsNullOrWhiteSpace(name))
        {
            this._entries.Add(new ConfigurationSearchEntry(type.FullName ?? type.Name, name, id, path, $"{type.Name} {name}"));
        }

        if (depth == MaxDepth)
        {
            return;
        }

        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var propType = prop.PropertyType;
            if (propType == typeof(string) || propType.IsValueType)
            {
                this.ScalarProperties++;
                continue;
            }

            object? value;
            try
            {
                value = prop.GetValue(obj);
            }
            catch
            {
                continue;
            }

            if (value is null)
            {
                continue;
            }

            if (value is IEnumerable enumerable and not byte[])
            {
                this.CollectionProperties++;
                var idx = 0;
                foreach (var item in enumerable)
                {
                    if (item is not null && !item.GetType().IsValueType && item is not string)
                    {
                        this.IndexObject(item, $"{path}.{prop.Name}[{idx}]", depth + 1, cancellationToken);
                    }

                    idx++;
                }
            }
            else if (!propType.IsArray)
            {
                this.IndexObject(value, $"{path}.{prop.Name}", depth + 1, cancellationToken);
            }
        }
    }

    /// <summary>An indexed configuration entry.</summary>
    /// <param name="TypeName">The full CLR type name.</param>
    /// <param name="DisplayName">The display name.</param>
    /// <param name="Id">The entity ID.</param>
    /// <param name="Path">The property path.</param>
    /// <param name="MatchText">The searchable text.</param>
    public sealed record ConfigurationSearchEntry(string TypeName, string DisplayName, Guid Id, string Path, string MatchText);
}
