// <copyright file="ConfigurationTaskOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Read and audited write operations for monster spawns and drop item groups (§2.4.2).</summary>
public sealed class ConfigurationTaskOperations(
    AdminOperationExecutor executor,
    AdminChangeConfirmation confirmations,
    AdminWriteSettings writeSettings,
    GameConfiguration? configuration = null)
{
    /// <summary>Lists monster spawn areas on a map (<c>Viewer</c>).</summary>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paginated spawn entries.</returns>
    public async ValueTask<object> SpawnsListAsync(
        short mapNumber,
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

        var map = configuration.Maps.FirstOrDefault(m => m.Number == mapNumber)
            ?? throw new AdminResourceNotFoundException($"Map {mapNumber} was not found.", nameof(mapNumber));

        var spawns = map.MonsterSpawns
            .Skip(offset)
            .Take(limit)
            .Select(s => (object)new
            {
                Id = GetId(s),
                MonsterNumber = s.MonsterDefinition?.Number,
                MonsterName = s.MonsterDefinition?.Designation,
                s.X1,
                s.Y1,
                s.X2,
                s.Y2,
                Direction = s.Direction.ToString(),
                s.Quantity,
                SpawnTrigger = s.SpawnTrigger.ToString(),
                s.WaveNumber,
                s.MaximumHealthOverride,
            })
            .ToList();

        return AdminReadResult.Page(spawns, map.MonsterSpawns.Count, offset, limit);
    }

    /// <summary>Updates a monster spawn definition using a JSON merge patch (<c>Administrator</c>).</summary>
    /// <param name="spawnId">The spawn identifier.</param>
    /// <param name="patch">The JSON merge patch.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> SpawnsUpdateAsync(
        Guid spawnId,
        string patch,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        var patchNode = ConfigurationPatch.Parse(patch);

        var spawn = configuration.Maps
            .SelectMany(m => m.MonsterSpawns)
            .FirstOrDefault(s => GetId(s) == spawnId)
            ?? throw new AdminResourceNotFoundException($"Spawn '{spawnId}' was not found.", nameof(spawnId));

        var args = new { spawnId, patch };
        var change = new JsonObject
        {
            ["spawnId"] = spawnId.ToString(),
            ["patch"] = patchNode.DeepClone(),
        };

        if (!apply)
        {
            return confirmations.Preview(actor, "spawns_update", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "spawns_update",
            args,
            change,
            confirmationToken,
            () =>
            {
                ApplySpawnPatch(spawn, patchNode);
                ConfigurationPatch.Validate(spawn);
                return ValueTask.CompletedTask;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Explains effective drop groups for a monster on a map (<c>Viewer</c>).</summary>
    /// <param name="monsterNumber">The monster number.</param>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paginated drop groups.</returns>
    public async ValueTask<object> DropsExplainAsync(
        short monsterNumber,
        short mapNumber,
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

        var map = configuration.Maps.FirstOrDefault(m => m.Number == mapNumber)
            ?? throw new AdminResourceNotFoundException($"Map {mapNumber} was not found.", nameof(mapNumber));
        var monster = configuration.Monsters.FirstOrDefault(m => m.Number == monsterNumber)
            ?? throw new AdminResourceNotFoundException($"Monster {monsterNumber} was not found.", nameof(monsterNumber));

        var groups = configuration.DropItemGroups
            .Concat(map.DropItemGroups)
            .Concat(monster.DropItemGroups)
            .Distinct()
            .ToList();

        var page = groups.Skip(offset).Take(limit)
            .Select(g => (object)new
            {
                Id = GetId(g),
                Description = g.Description.ToString(),
                g.Chance,
                g.MinimumMonsterLevel,
                g.MaximumMonsterLevel,
                ItemType = g.ItemType.ToString(),
                PossibleItemsCount = g.PossibleItems.Count,
            })
            .ToList();

        return AdminReadResult.Page(page, groups.Count, offset, limit);
    }

    /// <summary>Updates a drop item group's chance and optionally appends an item (<c>Administrator</c>).</summary>
    /// <param name="groupId">The drop group identifier.</param>
    /// <param name="chance">Probability in <c>[0, 1]</c>.</param>
    /// <param name="addItemId">Optional item definition identifier to add.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> DropsUpdateAsync(
        Guid groupId,
        double chance,
        Guid? addItemId = null,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        if (!double.IsFinite(chance) || chance < 0 || chance > 1)
        {
            throw new AdminOperationException("Chance must be between 0 and 1.", AdminOperationErrorKind.InvalidInput);
        }

        var group = FindAllDropGroups(configuration).FirstOrDefault(g => GetId(g) == groupId)
            ?? throw new AdminResourceNotFoundException($"Drop group '{groupId}' was not found.", nameof(groupId));

        var itemToAdd = addItemId.HasValue
            ? configuration.Items.FirstOrDefault(i => GetId(i) == addItemId.Value)
                ?? throw new AdminResourceNotFoundException($"Item definition '{addItemId}' was not found.", nameof(addItemId))
            : null;

        var args = new { groupId, chance, addItemId };
        var change = new JsonObject
        {
            ["groupId"] = groupId.ToString(),
            ["previousChance"] = group.Chance,
            ["chance"] = chance,
            ["addItemId"] = addItemId?.ToString(),
        };

        if (!apply)
        {
            return confirmations.Preview(actor, "drops_update", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "drops_update",
            args,
            change,
            confirmationToken,
            () =>
            {
                group.Chance = chance;
                if (itemToAdd is not null && !group.PossibleItems.Contains(itemToAdd))
                {
                    group.PossibleItems.Add(itemToAdd);
                }

                return ValueTask.CompletedTask;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static void ApplySpawnPatch(MonsterSpawnArea spawn, JsonObject patch)
    {
        foreach (var (key, value) in patch)
        {
            var prop = typeof(MonsterSpawnArea).GetProperty(key, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase);
            if (prop is null || !prop.CanWrite || key.Equals("Id", StringComparison.OrdinalIgnoreCase))
            {
                throw new AdminOperationException($"Property '{key}' is not writable on MonsterSpawnArea.", AdminOperationErrorKind.InvalidInput);
            }

            if (value is null)
            {
                if (prop.PropertyType.IsValueType && Nullable.GetUnderlyingType(prop.PropertyType) is null)
                {
                    throw new AdminOperationException($"Property '{key}' cannot be null.", AdminOperationErrorKind.InvalidInput);
                }

                prop.SetValue(spawn, null);
                continue;
            }

            var targetType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            object? converted;
            try
            {
                converted = targetType.IsEnum
                    ? Enum.Parse(targetType, value.ToString(), ignoreCase: true)
                    : value.Deserialize(targetType);
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException or NotSupportedException or FormatException)
            {
                throw new AdminOperationException($"Invalid value for property '{key}'.", AdminOperationErrorKind.InvalidInput, ex);
            }

            prop.SetValue(spawn, converted);
        }
    }

    private static IEnumerable<DropItemGroup> FindAllDropGroups(GameConfiguration config)
        => config.DropItemGroups
            .Concat(config.Maps.SelectMany(m => m.DropItemGroups))
            .Concat(config.Monsters.SelectMany(m => m.DropItemGroups))
            .Distinct();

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
