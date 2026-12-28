// <copyright file="ContentActivationOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Read and audited write operations for content activation and version restriction (§2.4.2).</summary>
public sealed class ContentActivationOperations(
    AdminOperationExecutor executor,
    AdminChangeConfirmation confirmations,
    AdminWriteSettings writeSettings,
    GameConfiguration? configuration = null)
{
    /// <summary>Lists content definitions and their activation status (<c>Viewer</c>).</summary>
    /// <param name="type">Content type: <c>Maps</c>, <c>CharacterClasses</c>, <c>Monsters</c>, <c>Items</c>, or <c>MiniGames</c>.</param>
    /// <param name="isActive">Optional active state filter.</param>
    /// <param name="text">Case-insensitive substring filter on key, name, or version.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paginated content entries.</returns>
    public async ValueTask<object> ListAsync(
        string type,
        bool? isActive = null,
        string text = "",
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

        var items = GetEntriesForType(configuration, type)
            .Where(e => !isActive.HasValue || e.IsActive == isActive.Value)
            .Where(e => string.IsNullOrEmpty(text)
                || e.Key.Contains(text, StringComparison.OrdinalIgnoreCase)
                || e.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                || e.IntroducedIn.ToString().Contains(text, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var page = items.Skip(offset).Take(limit)
            .Select(e => (object)new
            {
                e.Id,
                e.Key,
                e.Name,
                e.IsActive,
                IntroducedIn = e.IntroducedIn.ToString(),
            })
            .ToList();

        return AdminReadResult.Page(page, items.Count, offset, limit);
    }

    /// <summary>Activates or deactivates content definitions by identifier (<c>Administrator</c>).</summary>
    /// <param name="activateIds">Identifiers to activate.</param>
    /// <param name="deactivateIds">Identifiers to deactivate.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> SetActiveAsync(
        IReadOnlyList<Guid>? activateIds = null,
        IReadOnlyList<Guid>? deactivateIds = null,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        var activateSet = activateIds?.ToHashSet() ?? [];
        var deactivateSet = deactivateIds?.ToHashSet() ?? [];
        if (activateSet.Count == 0 && deactivateSet.Count == 0)
        {
            throw new AdminOperationException("At least one activateIds or deactivateIds entry is required.", AdminOperationErrorKind.InvalidInput);
        }

        if (activateSet.Overlaps(deactivateSet))
        {
            throw new AdminOperationException("An identifier cannot be both activated and deactivated.", AdminOperationErrorKind.InvalidInput);
        }

        var allEntries = GetAllEntries(configuration).ToDictionary(e => e.Id);
        foreach (var id in activateSet.Concat(deactivateSet))
        {
            if (!allEntries.ContainsKey(id))
            {
                throw new AdminResourceNotFoundException($"Content item '{id}' was not found.", nameof(id));
            }
        }

        var args = new { activateIds = activateSet.OrderBy(x => x).ToArray(), deactivateIds = deactivateSet.OrderBy(x => x).ToArray() };
        var change = new JsonObject
        {
            ["activateCount"] = activateSet.Count,
            ["deactivateCount"] = deactivateSet.Count,
        };

        if (!apply)
        {
            return confirmations.Preview(actor, "content_set_active", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "content_set_active",
            args,
            change,
            confirmationToken,
            () =>
            {
                foreach (var id in activateSet)
                {
                    allEntries[id].SetActive(true);
                }

                foreach (var id in deactivateSet)
                {
                    allEntries[id].SetActive(false);
                }

                return ValueTask.CompletedTask;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Restricts content definitions to a target <see cref="GameVersion"/> (<c>Administrator</c>).</summary>
    /// <param name="target">The target <see cref="GameVersion"/> name.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> RestrictToGameVersionAsync(
        string target,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        if (!Enum.TryParse<GameVersion>(target, ignoreCase: true, out var version) || !Enum.IsDefined(version))
        {
            throw new AdminOperationException($"Unknown GameVersion '{target}'.", AdminOperationErrorKind.InvalidInput);
        }

        var entries = GetAllEntries(configuration).ToList();
        var activeCount = entries.Count(e => e.IntroducedIn <= version);
        var inactiveCount = entries.Count - activeCount;

        var args = new { target = version.ToString() };
        var change = new JsonObject
        {
            ["target"] = version.ToString(),
            ["activeCount"] = activeCount,
            ["deactivatedCount"] = inactiveCount,
        };

        if (!apply)
        {
            return confirmations.Preview(actor, "content_restrict_to_version", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "content_restrict_to_version",
            args,
            change,
            confirmationToken,
            () =>
            {
                foreach (var entry in entries)
                {
                    entry.SetActive(entry.IntroducedIn <= version);
                }

                return ValueTask.CompletedTask;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<ContentEntry> GetAllEntries(GameConfiguration config)
        => GetEntriesForType(config, "Maps")
            .Concat(GetEntriesForType(config, "CharacterClasses"))
            .Concat(GetEntriesForType(config, "Monsters"))
            .Concat(GetEntriesForType(config, "Items"))
            .Concat(GetEntriesForType(config, "MiniGames"));

    private static IEnumerable<ContentEntry> GetEntriesForType(GameConfiguration config, string type)
        => type switch
        {
            "Maps" => config.Maps.Select(m => new ContentEntry(GetId(m), m.Number.ToString(), m.Name.ToString() ?? string.Empty, m.IsActive, m.IntroducedIn, v => m.IsActive = v)),
            "CharacterClasses" => config.CharacterClasses.Select(c => new ContentEntry(GetId(c), c.Number.ToString(), c.Name.ToString() ?? string.Empty, c.IsActive, c.IntroducedIn, v => c.IsActive = v)),
            "Monsters" => config.Monsters.Select(m => new ContentEntry(GetId(m), m.Number.ToString(), m.Designation, m.IsActive, m.IntroducedIn, v => m.IsActive = v)),
            "Items" => config.Items.Select(i => new ContentEntry(GetId(i), $"{i.Group}:{i.Number}", i.Name.ToString() ?? string.Empty, i.IsActive, i.IntroducedIn, v => i.IsActive = v)),
            "MiniGames" => config.MiniGameDefinitions.Select(g => new ContentEntry(GetId(g), g.Name.ToString() ?? string.Empty, g.Name.ToString() ?? string.Empty, g.IsActive, g.IntroducedIn, v => g.IsActive = v)),
            _ => throw new AdminOperationException($"Unknown content type '{type}'.", AdminOperationErrorKind.InvalidInput),
        };

    private static Guid GetId(object obj)
    {
        if (obj is IIdentifiable identifiable)
        {
            return identifiable.Id;
        }

        var prop = obj.GetType().GetProperty("Id");
        return prop?.PropertyType == typeof(Guid) && prop.GetValue(obj) is Guid id ? id : Guid.Empty;
    }

    private sealed record ContentEntry(
        Guid Id,
        string Key,
        string Name,
        bool IsActive,
        GameVersion IntroducedIn,
        Action<bool> SetActive);
}
