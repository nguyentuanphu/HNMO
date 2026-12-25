// <copyright file="ConfigurationIdReferenceResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using HNMO.Persistence.EntityFramework.Model;

/// <summary>Knows all objects of the loaded configurations by their identifiers. Several threads can use it.</summary>
public class ConfigurationIdReferenceResolver : ReferenceResolver
{
    private readonly ConcurrentDictionary<Guid, object> _objects = new();

    /// <summary>Adds a configuration and everything which can be reached from it.</summary>
    /// <param name="configuration">The configuration.</param>
    public void AddConfiguration(GameConfiguration configuration)
    {
        var open = new Stack<object>([configuration]);
        var known = new HashSet<object>(ReferenceEqualityComparer.Instance);
        while (open.TryPop(out var item))
        {
            if (!known.Add(item))
            {
                continue;
            }

            if (item is IIdentifiable identifiable)
            {
                this._objects[identifiable.Id] = item;
            }

            foreach (var navigation in EntityDataContext.CompleteModel.FindEntityType(item.GetType())!.GetNavigations())
            {
                var value = navigation.PropertyInfo?.GetValue(item);
                foreach (var target in navigation.IsCollection ? ((IEnumerable?)value)?.Cast<object>() ?? [] : value is null ? [] : [value])
                {
                    open.Push(target);
                }
            }
        }
    }

    /// <summary>Adds, replaces or removes an object.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="value">The object, or <c>null</c> to remove it.</param>
    public void Replace(Guid id, object? value)
    {
        if (value is null)
        {
            this._objects.TryRemove(id, out _);
        }
        else
        {
            this._objects[id] = value;
        }
    }

    /// <summary>Finds an object.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The object, if it's known.</returns>
    public object? Find(Guid id) => this._objects.GetValueOrDefault(id);

    /// <summary>Forgets everything.</summary>
    public void Clear() => this._objects.Clear();

    /// <inheritdoc />
    public override void AddReference(string referenceId, object value) => this._objects[Guid.Parse(referenceId)] = value;

    /// <inheritdoc />
    public override string GetReference(object value, out bool alreadyExists)
    {
        var id = value.GetId();
        alreadyExists = this._objects.ContainsKey(id);
        return id.ToString();
    }

    /// <inheritdoc />
    /// <returns>The object, or <c>null</c> if it isn't known.</returns>
    public override object ResolveReference(string referenceId) => (Guid.TryParse(referenceId, out var id) ? this.Find(id) : null)!;
}
