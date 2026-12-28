// <copyright file="ConfigurationReadOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Collections;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Read operations for game configuration rates, schema, query, and search (§2.4.2).</summary>
public sealed class ConfigurationReadOperations(
    AdminOperationExecutor executor,
    GameConfiguration? configuration = null)
{
    /// <summary>Gets global experience and drop rates (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rate summary.</returns>
    public async ValueTask<object> GetRatesAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        return new
        {
            configuration.ExperienceRate,
            configuration.MasterExperienceRate,
            configuration.MaximumLevel,
            configuration.MaximumMasterLevel,
        };
    }

    /// <summary>Lists available configuration entity types and item counts (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The type catalog.</returns>
    public async ValueTask<object> TypesAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        var entries = GetCollectionProperties()
            .Select(p =>
            {
                var elementType = p.PropertyType.GetGenericArguments()[0];
                var count = configuration is not null && p.GetValue(configuration) is IEnumerable seq
                    ? seq.Cast<object>().Count()
                    : 0;
                return (object)new
                {
                    Name = elementType.Name,
                    FullName = elementType.FullName,
                    PropertyName = p.Name,
                    Count = count,
                };
            })
            .ToList();

        return AdminReadResult.Page(entries, entries.Count, 0, Math.Max(entries.Count, 1));
    }

    /// <summary>Describes public properties of a configuration type (<c>Viewer</c>).</summary>
    /// <param name="type">The type name or collection property name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The type metadata.</returns>
    public async ValueTask<object> DescribeAsync(string type, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        var targetType = ResolveType(type);
        var props = targetType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => new
            {
                p.Name,
                Type = p.PropertyType.Name,
                IsCollection = p.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(p.PropertyType),
                IsWritable = p.CanWrite && p.GetSetMethod() is not null,
            })
            .ToList();

        return new
        {
            targetType.Name,
            targetType.FullName,
            Properties = props,
        };
    }

    /// <summary>Gets a single configuration entity by type and identifier (<c>Viewer</c>).</summary>
    /// <param name="type">The type name or collection property name.</param>
    /// <param name="id">The entity identifier.</param>
    /// <param name="depth">Projection depth (0..3).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entity summary.</returns>
    public async ValueTask<object> GetAsync(
        string type,
        Guid id,
        int depth = 1,
        CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        _ = Math.Clamp(depth, 0, 3);
        var (_, items) = GetCollectionItems(configuration, type);
        var match = items.FirstOrDefault(o => GetId(o) == id)
            ?? throw new AdminResourceNotFoundException($"Configuration '{type}' item '{id}' was not found.", nameof(id));

        return ProjectObject(match, fields: null);
    }

    /// <summary>Queries configuration entities with optional field filter and projection (<c>Viewer</c>).</summary>
    /// <param name="type">The type name or collection property name.</param>
    /// <param name="field">Optional field name to filter on.</param>
    /// <param name="op">Filter operator (<c>eq</c>, <c>neq</c>, <c>contains</c>).</param>
    /// <param name="value">Filter value.</param>
    /// <param name="fields">Comma-separated list of fields to project.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paginated query results.</returns>
    public async ValueTask<object> QueryAsync(
        string type,
        string? field = null,
        string op = "eq",
        string? value = null,
        string? fields = null,
        int offset = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (offset < 0 || limit < 1 || limit > 100)
        {
            throw new AdminOperationException("Offset must be non-negative and limit must be in 1..100.", AdminOperationErrorKind.InvalidInput);
        }

        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        var (elementType, items) = GetCollectionItems(configuration, type);
        var fieldList = string.IsNullOrWhiteSpace(fields)
            ? null
            : fields.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        IEnumerable<object> filtered = items;
        if (!string.IsNullOrWhiteSpace(field))
        {
            var prop = elementType.GetProperty(field, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                ?? throw new AdminOperationException($"Unknown field '{field}' on '{elementType.Name}'.", AdminOperationErrorKind.InvalidInput);
            filtered = filtered.Where(item => MatchesFilter(prop.GetValue(item)?.ToString(), op, value));
        }

        var matched = filtered.ToList();
        var page = matched.Skip(offset).Take(limit)
            .Select(item => (object)ProjectObject(item, fieldList))
            .ToList();

        return AdminReadResult.Page(page, matched.Count, offset, limit);
    }

    /// <summary>Searches configuration entities across all collections by text (<c>Viewer</c>).</summary>
    /// <param name="text">Case-insensitive search text.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paginated search hits.</returns>
    public async ValueTask<object> SearchAsync(
        string text,
        int offset = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (offset < 0 || limit < 1 || limit > 100)
        {
            throw new AdminOperationException("Offset must be non-negative and limit must be in 1..100.", AdminOperationErrorKind.InvalidInput);
        }

        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        var hits = new List<object>();
        foreach (var prop in GetCollectionProperties())
        {
            if (prop.GetValue(configuration) is not IEnumerable seq)
            {
                continue;
            }

            var elementType = prop.PropertyType.GetGenericArguments()[0];
            foreach (var item in seq)
            {
                if (item is null)
                {
                    continue;
                }

                var display = item.ToString() ?? string.Empty;
                if (string.IsNullOrEmpty(text) || display.Contains(text, StringComparison.OrdinalIgnoreCase))
                {
                    hits.Add(new
                    {
                        Type = elementType.Name,
                        Id = GetId(item),
                        DisplayName = display,
                    });
                }
            }
        }

        var page = hits.Skip(offset).Take(limit).ToList();
        return AdminReadResult.Page(page, hits.Count, offset, limit);
    }

    private static IEnumerable<PropertyInfo> GetCollectionProperties()
        => typeof(GameConfiguration).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType.IsGenericType
                && p.PropertyType.GetGenericTypeDefinition() == typeof(ICollection<>));

    private static Type ResolveType(string type)
    {
        if (string.Equals(type, nameof(GameConfiguration), StringComparison.OrdinalIgnoreCase))
        {
            return typeof(GameConfiguration);
        }

        foreach (var prop in GetCollectionProperties())
        {
            var elementType = prop.PropertyType.GetGenericArguments()[0];
            if (string.Equals(prop.Name, type, StringComparison.OrdinalIgnoreCase)
                || string.Equals(elementType.Name, type, StringComparison.OrdinalIgnoreCase))
            {
                return elementType;
            }
        }

        throw new AdminOperationException($"Unknown configuration type '{type}'.", AdminOperationErrorKind.InvalidInput);
    }

    private static (Type ElementType, List<object> Items) GetCollectionItems(GameConfiguration config, string type)
    {
        foreach (var prop in GetCollectionProperties())
        {
            var elementType = prop.PropertyType.GetGenericArguments()[0];
            if (string.Equals(prop.Name, type, StringComparison.OrdinalIgnoreCase)
                || string.Equals(elementType.Name, type, StringComparison.OrdinalIgnoreCase))
            {
                var items = prop.GetValue(config) is IEnumerable seq
                    ? seq.Cast<object>().ToList()
                    : [];
                return (elementType, items);
            }
        }

        throw new AdminOperationException($"Unknown configuration collection '{type}'.", AdminOperationErrorKind.InvalidInput);
    }

    private static bool MatchesFilter(string? actual, string op, string? expected)
        => op.ToLowerInvariant() switch
        {
            "eq" => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            "neq" => !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            "contains" => actual is not null && expected is not null && actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            _ => throw new AdminOperationException($"Unsupported filter operator '{op}'.", AdminOperationErrorKind.InvalidInput),
        };

    private static Dictionary<string, object?> ProjectObject(object item, string[]? fields)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Id"] = GetId(item),
        };

        var props = item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var prop in props)
        {
            if (fields is not null && !fields.Contains(prop.Name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (prop.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(prop.PropertyType))
            {
                continue;
            }

            var val = prop.GetValue(item);
            result[prop.Name] = val is null or string || val.GetType().IsPrimitive || val.GetType().IsEnum || val is Guid || val is TimeSpan
                ? val
                : val.ToString();
        }

        return result;
    }

    private static Guid GetId(object obj)
    {
        if (obj is IIdentifiable identifiable)
        {
            return identifiable.Id;
        }

        var prop = obj.GetType().GetProperty("Id");
        return prop?.PropertyType == typeof(Guid) && prop.GetValue(obj) is Guid id ? id : Guid.Empty;
    }
}
