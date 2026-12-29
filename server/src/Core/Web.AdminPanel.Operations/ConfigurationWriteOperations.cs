// <copyright file="ConfigurationWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited write operations for game configuration settings and entities (§2.4.2, §3.5).</summary>
public sealed class ConfigurationWriteOperations(
    AdminOperationExecutor executor,
    GameConfiguration? configuration = null,
    AdminChangeConfirmation? confirmations = null,
    AdminWriteSettings? writeSettings = null)
{
    private readonly AdminChangeConfirmation _confirmations = confirmations ?? new AdminChangeConfirmation();
    private readonly AdminWriteSettings _writeSettings = writeSettings ?? new AdminWriteSettings();

    /// <summary>Updates global experience rates (<c>Administrator</c>).</summary>
    /// <param name="experienceRate">The normal experience rate.</param>
    /// <param name="masterExperienceRate">The master experience rate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The updated rates.</returns>
    public ValueTask<object> SetRatesAsync(float experienceRate, float masterExperienceRate, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "rates_set",
            new { experienceRate, masterExperienceRate },
            _ =>
            {
                if (configuration is null)
                {
                    throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
                }

                if (!float.IsFinite(experienceRate) || experienceRate < 0 || !float.IsFinite(masterExperienceRate) || masterExperienceRate < 0)
                {
                    throw new AdminOperationException("Experience rates must be finite and non-negative.", AdminOperationErrorKind.InvalidInput);
                }

                configuration.ExperienceRate = experienceRate;
                configuration.MasterExperienceRate = masterExperienceRate;
                ConfigurationPatch.Validate(configuration);
                return ValueTask.FromResult<object>(new
                {
                    configuration.ExperienceRate,
                    configuration.MasterExperienceRate,
                });
            },
            cancellationToken);

    /// <summary>Creates a configuration entity in a parent collection (<c>Administrator</c>).</summary>
    /// <param name="parentType">Parent type name (e.g. <c>GameConfiguration</c> or <c>GameMapDefinition</c>).</param>
    /// <param name="parentId">Parent identifier (use <see cref="Guid.Empty"/> or config ID for <c>GameConfiguration</c>).</param>
    /// <param name="collection">Collection property name on parent.</param>
    /// <param name="values">Initial JSON field values.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> CreateAsync(
        string parentType,
        Guid parentId,
        string collection,
        string values,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, this._writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(parentType) || string.IsNullOrWhiteSpace(collection))
        {
            throw new AdminOperationException("ParentType and collection are required.", AdminOperationErrorKind.InvalidInput);
        }

        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        var patchNode = ConfigurationPatch.Parse(values);
        var parent = ResolveParent(configuration, parentType, parentId);
        var (colProp, colObj, elementType) = ResolveCollection(parent, collection);

        var args = new { parentType, parentId, collection, values };
        var change = new JsonObject
        {
            ["parentType"] = parentType,
            ["parentId"] = parentId.ToString(),
            ["collection"] = colProp.Name,
            ["values"] = patchNode.DeepClone(),
        };

        if (!apply)
        {
            return this._confirmations.Preview(actor, "config_create", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            this._confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "config_create",
            args,
            change,
            confirmationToken,
            () =>
            {
                var created = CreateInstance(elementType);
                ApplyPatch(created, patchNode);
                ConfigurationPatch.Validate(created);
                var addMethod = colObj.GetType().GetMethod("Add", [elementType])
                    ?? throw new AdminOperationException($"Collection '{collection}' does not support Add.", AdminOperationErrorKind.InvalidInput);
                addMethod.Invoke(colObj, [created]);
                return ValueTask.CompletedTask;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates a configuration entity by type and identifier (<c>Administrator</c>).</summary>
    /// <param name="type">Entity type name or collection property name.</param>
    /// <param name="id">Entity identifier.</param>
    /// <param name="patch">JSON merge patch.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> UpdateAsync(
        string type,
        Guid id,
        string patch,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, this._writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(type))
        {
            throw new AdminOperationException("Type is required.", AdminOperationErrorKind.InvalidInput);
        }

        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        var patchNode = ConfigurationPatch.Parse(patch);
        var entity = FindEntityByTypeAndId(configuration, type, id);

        var args = new { type, id, patch };
        var change = new JsonObject
        {
            ["type"] = type,
            ["id"] = id.ToString(),
            ["patch"] = patchNode.DeepClone(),
        };

        if (!apply)
        {
            return this._confirmations.Preview(actor, "config_update", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            this._confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "config_update",
            args,
            change,
            confirmationToken,
            () =>
            {
                ApplyPatch(entity, patchNode);
                ConfigurationPatch.Validate(entity);
                return ValueTask.CompletedTask;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes a configuration entity from a parent collection (<c>Administrator</c>).</summary>
    /// <param name="parentType">Parent type name.</param>
    /// <param name="parentId">Parent identifier.</param>
    /// <param name="collection">Collection property name.</param>
    /// <param name="id">Entity identifier to remove.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> DeleteAsync(
        string parentType,
        Guid parentId,
        string collection,
        Guid id,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, this._writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(parentType) || string.IsNullOrWhiteSpace(collection))
        {
            throw new AdminOperationException("ParentType and collection are required.", AdminOperationErrorKind.InvalidInput);
        }

        if (configuration is null)
        {
            throw new AdminOperationException("Game configuration is not loaded.", AdminOperationErrorKind.Unavailable);
        }

        var parent = ResolveParent(configuration, parentType, parentId);
        var (colProp, colObj, elementType) = ResolveCollection(parent, collection);
        var target = ((IEnumerable)colObj).Cast<object>().FirstOrDefault(o => GetId(o) == id)
            ?? throw new AdminResourceNotFoundException($"Entity '{id}' was not found in '{colProp.Name}'.", nameof(id));

        var args = new { parentType, parentId, collection, id };
        var change = new JsonObject
        {
            ["parentType"] = parentType,
            ["parentId"] = parentId.ToString(),
            ["collection"] = colProp.Name,
            ["id"] = id.ToString(),
        };

        if (!apply)
        {
            return this._confirmations.Preview(actor, "config_delete", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            this._confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "config_delete",
            args,
            change,
            confirmationToken,
            () =>
            {
                var removeMethod = colObj.GetType().GetMethod("Remove", [elementType])
                    ?? throw new AdminOperationException($"Collection '{collection}' does not support Remove.", AdminOperationErrorKind.InvalidInput);
                removeMethod.Invoke(colObj, [target]);
                return ValueTask.CompletedTask;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static object ResolveParent(GameConfiguration config, string parentType, Guid parentId)
    {
        if (string.Equals(parentType, nameof(GameConfiguration), StringComparison.OrdinalIgnoreCase)
            && (parentId == Guid.Empty || GetId(config) == parentId))
        {
            return config;
        }

        return FindEntityByTypeAndId(config, parentType, parentId);
    }

    private static (PropertyInfo Property, object Collection, Type ElementType) ResolveCollection(object parent, string collection)
    {
        var prop = parent.GetType().GetProperty(collection, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (prop is null || !prop.PropertyType.IsGenericType || prop.PropertyType.GetGenericTypeDefinition() != typeof(ICollection<>))
        {
            throw new AdminOperationException($"Unknown collection '{collection}' on '{parent.GetType().Name}'.", AdminOperationErrorKind.InvalidInput);
        }

        var colObj = prop.GetValue(parent)
            ?? throw new AdminOperationException($"Collection '{collection}' is not initialized.", AdminOperationErrorKind.Unavailable);
        return (prop, colObj, prop.PropertyType.GetGenericArguments()[0]);
    }

    private static object FindEntityByTypeAndId(GameConfiguration config, string type, Guid id)
    {
        if (string.Equals(type, nameof(GameConfiguration), StringComparison.OrdinalIgnoreCase) && GetId(config) == id)
        {
            return config;
        }

        foreach (var prop in typeof(GameConfiguration).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.PropertyType.IsGenericType || prop.PropertyType.GetGenericTypeDefinition() != typeof(ICollection<>))
            {
                continue;
            }

            var elementType = prop.PropertyType.GetGenericArguments()[0];
            if (!string.Equals(prop.Name, type, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(elementType.Name, type, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (prop.GetValue(config) is IEnumerable seq)
            {
                var found = seq.Cast<object>().FirstOrDefault(o => GetId(o) == id);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        throw new AdminResourceNotFoundException($"Configuration '{type}' entity '{id}' was not found.", nameof(id));
    }

    private static object CreateInstance(Type elementType)
    {
        var basicName = $"HNMO.Persistence.BasicModel.{elementType.Name}";
        var basicType = typeof(HNMO.Persistence.BasicModel.GameConfiguration).Assembly.GetType(basicName);
        return Activator.CreateInstance(basicType ?? elementType)
            ?? throw new AdminOperationException($"Cannot instantiate '{elementType.Name}'.", AdminOperationErrorKind.InvalidInput);
    }

    private static void ApplyPatch(object target, JsonObject patch)
    {
        foreach (var (key, value) in patch)
        {
            var prop = target.GetType().GetProperty(key, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop is null || !prop.CanWrite || key.Equals("Id", StringComparison.OrdinalIgnoreCase))
            {
                throw new AdminOperationException($"Property '{key}' is not writable on '{target.GetType().Name}'.", AdminOperationErrorKind.InvalidInput);
            }

            if (value is null)
            {
                if (prop.PropertyType.IsValueType && Nullable.GetUnderlyingType(prop.PropertyType) is null)
                {
                    throw new AdminOperationException($"Property '{key}' cannot be null.", AdminOperationErrorKind.InvalidInput);
                }

                prop.SetValue(target, null);
                continue;
            }

            var targetType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            object? converted;
            try
            {
                if (targetType == typeof(LocalizedString))
                {
                    converted = new LocalizedString(value.ToString());
                }
                else if (targetType.IsEnum)
                {
                    converted = Enum.Parse(targetType, value.ToString(), ignoreCase: true);
                }
                else
                {
                    converted = value.Deserialize(targetType);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException or NotSupportedException or FormatException)
            {
                throw new AdminOperationException($"Invalid value for property '{key}'.", AdminOperationErrorKind.InvalidInput, ex);
            }

            prop.SetValue(target, converted);
        }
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
