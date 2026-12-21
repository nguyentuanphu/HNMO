// <copyright file="RawEditorAudit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Audits generic raw-editor writes through <see cref="AdminOperationExecutor"/> (the hash-chained <c>/audit</c> log)
/// with actor, realm, entity identity, and secret-redacted before/after diffs bounded below the 16 KB audit limit.
/// </summary>
internal static class RawEditorAudit
{
    private const int DefaultJsonBudget = 15000;
    private const int MaxScalarStringLength = 512;
    private const string RedactedValue = "[redacted]";

    /// <summary>
    /// Snapshots pending context changes before saving and executes the save under <see cref="AdminOperationExecutor"/>.
    /// Fails closed when <see cref="AdminOperationExecutor"/> is not registered, the caller is not an Administrator,
    /// or the durable audit entry cannot be recorded.
    /// </summary>
    /// <param name="services">The service provider for resolving <see cref="AdminOperationExecutor"/> and realm.</param>
    /// <param name="context">The persistence context with pending changes.</param>
    /// <param name="operation">The audit operation name (e.g. <c>raw_editor_save</c>).</param>
    /// <param name="entityType">The primary edited entity type.</param>
    /// <param name="entityId">The primary edited entity identifier, if known before save.</param>
    /// <param name="entity">Optional entity instance used to capture an identifier assigned during save.</param>
    /// <param name="sourceEntityId">Optional source identifier for duplicate operations.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when changes were saved; otherwise, <see langword="false"/>.</returns>
    internal static async ValueTask<bool> ExecuteSaveAsync(
        IServiceProvider services,
        IContext context,
        string operation,
        Type? entityType,
        Guid? entityId,
        object? entity = null,
        Guid? sourceEntityId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(context);

        var executor = services.GetService<AdminOperationExecutor>()
            ?? throw new InvalidOperationException("Admin operation executor is not configured; refusing unaudited write.");

        var pending = context.GetPendingChanges() ?? [];
        var realm = AdminPanelSeason.Of(services);
        var resolvedType = entityType?.Name ?? pending.FirstOrDefault()?.EntityType ?? "Unknown";
        var resolvedId = NormalizeId(entityId) ?? pending.FirstOrDefault(p => !string.IsNullOrEmpty(p.EntityId))?.EntityId;

        var arguments = BuildBoundedArguments(
            realm,
            resolvedType,
            resolvedId,
            pending,
            sourceEntityId,
            DefaultJsonBudget);

        var saved = false;
        await executor.ExecuteAsync(
            AdminRoles.Administrator,
            operation,
            arguments,
            async _ =>
            {
                saved = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                var result = new JsonObject
                {
                    ["saved"] = saved,
                };
                var afterId = NormalizeId(entity?.GetId()) ?? resolvedId;
                if (afterId is not null)
                {
                    result["entityId"] = afterId;
                }

                return result;
            },
            cancellationToken).ConfigureAwait(true);

        return saved;
    }

    /// <summary>
    /// Builds a secret-redacted, size-bounded diff object that fits within <paramref name="maxSerializedLength"/>.
    /// </summary>
    /// <param name="pendingChanges">The pending entity changes captured prior to save.</param>
    /// <param name="maxSerializedLength">The maximum JSON length allowed for the returned diff node.</param>
    /// <returns>A JSON object containing <c>changeCount</c>, <c>truncated</c>, and redacted <c>changes</c>.</returns>
    internal static JsonObject BuildBoundedDiff(
        IReadOnlyList<PendingEntityChange> pendingChanges,
        int maxSerializedLength)
    {
        var budget = Math.Max(128, maxSerializedLength);
        var changesArray = new JsonArray();
        var truncated = false;
        var usedBytes = 64 + pendingChanges.Count.ToString(CultureInfo.InvariantCulture).Length;
        var diff = new JsonObject
        {
            ["changeCount"] = pendingChanges.Count,
            ["truncated"] = false,
            ["changes"] = changesArray,
        };

        foreach (var change in pendingChanges)
        {
            var propsObject = new JsonObject();
            var entryObject = new JsonObject
            {
                ["entityType"] = change.EntityType,
                ["state"] = change.State,
                ["properties"] = propsObject,
            };
            var entryOverhead = 48 + Encoding.UTF8.GetByteCount(change.EntityType) + Encoding.UTF8.GetByteCount(change.State);
            if (!string.IsNullOrEmpty(change.EntityId))
            {
                entryObject["entityId"] = change.EntityId;
                entryOverhead += 16 + Encoding.UTF8.GetByteCount(change.EntityId);
            }

            if (usedBytes + entryOverhead > budget)
            {
                truncated = true;
                break;
            }

            usedBytes += entryOverhead;
            changesArray.Add(entryObject);

            foreach (var prop in change.Properties)
            {
                var isSecret = IsSecretProperty(prop);
                var beforeNode = isSecret ? RedactedValue : ToSafeJsonNode(prop.Before);
                var afterNode = isSecret ? RedactedValue : ToSafeJsonNode(prop.After);
                var propCost = 28 + Encoding.UTF8.GetByteCount(prop.Name) + EstimateNodeLength(beforeNode) + EstimateNodeLength(afterNode);
                if (usedBytes + propCost > budget)
                {
                    truncated = true;
                    break;
                }

                propsObject[prop.Name] = new JsonObject
                {
                    ["before"] = beforeNode,
                    ["after"] = afterNode,
                };
                usedBytes += propCost;
            }

            if (truncated)
            {
                break;
            }
        }

        diff["truncated"] = truncated;
        while (changesArray.Count > 0 && AdminAuditSanitizer.Serialize(diff).Length > budget)
        {
            changesArray.RemoveAt(changesArray.Count - 1);
            diff["truncated"] = true;
        }

        if (AdminAuditSanitizer.Serialize(diff).Length > budget)
        {
            return new JsonObject
            {
                ["changeCount"] = pendingChanges.Count,
                ["truncated"] = true,
                ["changes"] = new JsonArray(),
            };
        }

        return diff;
    }

    private static bool IsSecretProperty(PendingPropertyChange prop)
        => prop.IsSecret
            || AdminAuditSanitizer.IsSecretPropertyName(prop.Name)
            || string.Equals(prop.Name, "CustomConfiguration", StringComparison.OrdinalIgnoreCase);

    private static int EstimateNodeLength(JsonNode? node)
        => node is null ? 4 : node.ToJsonString().Length;

    private static JsonObject BuildBoundedArguments(
        string realm,
        string entityType,
        string? entityId,
        IReadOnlyList<PendingEntityChange> pendingChanges,
        Guid? sourceEntityId,
        int totalBudget)
    {
        var envelope = new JsonObject
        {
            ["realm"] = realm,
            ["entityType"] = entityType,
            ["entityId"] = entityId,
        };
        if (NormalizeId(sourceEntityId) is { } sourceId)
        {
            envelope["sourceEntityId"] = sourceId;
        }

        var overhead = AdminAuditSanitizer.Serialize(envelope).Length + 32;
        var diff = BuildBoundedDiff(pendingChanges, Math.Max(128, totalBudget - overhead));
        envelope["changeCount"] = diff["changeCount"]!.DeepClone();
        envelope["truncated"] = diff["truncated"]!.DeepClone();
        envelope["changes"] = diff["changes"]!.DeepClone();

        if (AdminAuditSanitizer.Serialize(envelope).Length > 16384)
        {
            envelope["truncated"] = true;
            envelope["changes"] = new JsonArray();
        }

        return envelope;
    }

    private static string? NormalizeId(Guid? id)
        => id is { } value && value != Guid.Empty ? value.ToString("D") : null;

    private static JsonNode? ToSafeJsonNode(object? value)
    {
        return value switch
        {
            null => null,
            bool b => JsonValue.Create(b),
            byte bt => JsonValue.Create(bt),
            sbyte sb => JsonValue.Create(sb),
            short s => JsonValue.Create(s),
            ushort us => JsonValue.Create(us),
            int i => JsonValue.Create(i),
            uint ui => JsonValue.Create(ui),
            long l => JsonValue.Create(l),
            ulong ul => JsonValue.Create(ul),
            float f when float.IsFinite(f) => JsonValue.Create(f),
            double d when double.IsFinite(d) => JsonValue.Create(d),
            decimal m => JsonValue.Create(m),
            Guid g => JsonValue.Create(g.ToString("D")),
            DateTime dt => JsonValue.Create(dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)),
            DateTimeOffset dto => JsonValue.Create(dto.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)),
            TimeSpan ts => JsonValue.Create(ts.ToString("c", CultureInfo.InvariantCulture)),
            Enum e => JsonValue.Create(e.ToString()),
            byte[] bytes => JsonValue.Create($"<bytes:{bytes.Length}>"),
            string s => JsonValue.Create(Truncate(s)),
            _ => JsonValue.Create(Truncate(Convert.ToString(value, CultureInfo.InvariantCulture) ?? value.GetType().Name)),
        };
    }

    private static string Truncate(string value)
        => value.Length <= MaxScalarStringLength ? value : string.Concat(value.AsSpan(0, MaxScalarStringLength), "…");
}
