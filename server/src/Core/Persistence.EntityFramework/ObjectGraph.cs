// <copyright file="ObjectGraph.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Brings objects which were loaded as JSON into a context, so that each stored object is there only once.</summary>
/// <remarks>
/// An object which is only mentioned by a loaded one gets the values of its own table, but not what belongs to it. When it's asked for
/// itself later, the rest is loaded into it.
/// </remarks>
internal sealed class ObjectGraph : ReferenceHandler, IIdReferenceHandler
{
    /// <summary>The objects which were only mentioned until now.</summary>
    private static readonly ConditionalWeakTable<object, object> Incomplete = [];

    private readonly DbContext _context;
    private readonly bool _isTracking;
    private readonly Resolver _resolver;

    /// <summary>Initializes a new instance of the <see cref="ObjectGraph"/> class.</summary>
    /// <param name="context">The context.</param>
    /// <param name="isTracking">If set to <c>true</c>, the context gets the objects.</param>
    /// <param name="findShared">Finds the objects which are shared with others, for example the ones of the configuration.</param>
    public ObjectGraph(DbContext context, bool isTracking, Func<Guid, object?> findShared)
    {
        this._context = context;
        this._isTracking = isTracking;
        this._resolver = new(isTracking ? GetTracked(context) : [], findShared);
    }

    /// <inheritdoc />
    public ReferenceResolver Current => this._resolver;

    /// <inheritdoc />
    public override ReferenceResolver CreateResolver() => this._resolver;

    /// <summary>Finds an object which is in the context with everything that belongs to it.</summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <returns>The object, if there is one.</returns>
    public T? FindComplete<T>(Guid id)
        where T : class
        => this._resolver.Tracked.GetValueOrDefault(id)?.Entity is T item && !Incomplete.TryGetValue(item, out _) ? item : null;

    /// <summary>Brings loaded objects into the context.</summary>
    /// <param name="roots">The objects.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async ValueTask AttachAsync(IEnumerable<object> roots, CancellationToken cancellationToken)
    {
        if (!this._isTracking)
        {
            return;
        }

        var tracker = this._context.ChangeTracker;
        var detectsChanges = tracker.AutoDetectChangesEnabled;
        tracker.AutoDetectChangesEnabled = false;
        try
        {
            var changedOwners = GetChangedOwners(tracker.Entries()).Select(x => (x.EntityEntry.Entity, x.Metadata.Name)).ToHashSet();
            this._resolver.RestoreValues();
            var parts = this.GetParts(roots.Where(x => this.FindComplete<object>(x.GetId()) is null));
            foreach (var part in parts)
            {
                Incomplete.Remove(part);
                this.Track(part);
            }

            foreach (var mentioned in parts.SelectMany(x => this.GetTargets(x, false)).Where(x => !parts.Contains(x)).ToList())
            {
                if (this.Track(mentioned) && this._resolver.IsNew(mentioned))
                {
                    Incomplete.AddOrUpdate(mentioned, mentioned);
                    await this._context.Entry(mentioned).ReloadAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            // Many objects know their owner only by a column which the class doesn't have. The context finds it out by the lists of the owner,
            // and takes it for a change, although the database has this value already.
            tracker.DetectChanges();
            foreach (var owner in GetChangedOwners(tracker.Entries().Where(x => parts.Contains(x.Entity))).Where(x => !changedOwners.Contains((x.EntityEntry.Entity, x.Metadata.Name))).ToList())
            {
                owner.OriginalValue = owner.CurrentValue;
                owner.IsModified = false;
            }
        }
        finally
        {
            tracker.AutoDetectChangesEnabled = detectsChanges;
        }
    }

    /// <summary>Reads the values of objects which are only mentioned, if the context doesn't get the loaded ones. Otherwise that's done already.</summary>
    /// <param name="roots">The loaded objects. What was replaced in them isn't read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async ValueTask ReadMentionedAsync(IReadOnlyList<object> roots, CancellationToken cancellationToken)
    {
        if (this._isTracking || !this._resolver.HasNew || roots.Count == 0 || this._context.Model.FindEntityType(roots[0].GetType()) is null)
        {
            return;
        }

        var parts = this.GetParts(roots);
        foreach (var mentioned in parts.SelectMany(x => this.GetTargets(x, false)).Where(x => !parts.Contains(x) && this._resolver.IsNew(x)).Distinct(ReferenceEqualityComparer.Instance).ToList())
        {
            var entry = this._context.Entry(mentioned!);
            if (await entry.GetDatabaseValuesAsync(cancellationToken).ConfigureAwait(false) is { } values)
            {
                entry.CurrentValues.SetValues(values);
            }
        }
    }

    private static Dictionary<Guid, EntityEntry> GetTracked(DbContext context)
        => context.ChangeTracker.Entries().Where(x => x.Entity is IIdentifiable).DistinctBy(x => ((IIdentifiable)x.Entity).Id).ToDictionary(x => ((IIdentifiable)x.Entity).Id);

    private static IEnumerable<PropertyEntry> GetChangedOwners(IEnumerable<EntityEntry> entries)
        => entries.Where(x => x.State is EntityState.Modified).SelectMany(x => x.Properties).Where(x => x.IsModified && x.Metadata.IsShadowProperty() && x.Metadata.IsForeignKey());

    /// <summary>Gets the objects and everything which belongs to them. The owners come first.</summary>
    private OrderedSet GetParts(IEnumerable<object> roots)
    {
        var result = new OrderedSet();
        foreach (var root in roots)
        {
            result.Add(root);
        }

        for (var i = 0; i < result.Count; i++)
        {
            foreach (var part in this.GetTargets(result[i], true))
            {
                result.Add(part);
            }
        }

        return result;
    }

    private IEnumerable<object> GetTargets(object item, bool parts)
    {
        foreach (var navigation in this._context.Model.FindEntityType(item.GetType())!.GetNavigations())
        {
            var isLink = navigation.IsCollection && navigation.Name.StartsWith("Joined", StringComparison.Ordinal);
            if ((isLink || AggregateParts.IsPart(navigation)) == parts && navigation.PropertyInfo?.GetValue(item) is { } value)
            {
                foreach (var target in navigation.IsCollection ? (IEnumerable)value : new[] { value })
                {
                    yield return target;
                }
            }
        }
    }

    private bool Track(object item)
    {
        var entry = this._context.Entry(item);
        if (entry.State is not EntityState.Detached)
        {
            return false;
        }

        entry.State = EntityState.Unchanged;
        return true;
    }

    private sealed class OrderedSet
    {
        private readonly List<object> _items = [];
        private readonly HashSet<object> _known = new(ReferenceEqualityComparer.Instance);

        public int Count => this._items.Count;

        public object this[int index] => this._items[index];

        public void Add(object item)
        {
            if (this._known.Add(item))
            {
                this._items.Add(item);
            }
        }

        public bool Contains(object item) => this._known.Contains(item);

        public List<object>.Enumerator GetEnumerator() => this._items.GetEnumerator();

        public IEnumerable<TResult> SelectMany<TResult>(Func<object, IEnumerable<TResult>> select) => this._items.SelectMany(select);
    }

    /// <summary>Finds the new objects first, then the ones of the context, and then the shared ones.</summary>
    private sealed class Resolver(Dictionary<Guid, EntityEntry> tracked, Func<Guid, object?> findShared) : ReferenceResolver
    {
        private readonly Dictionary<Guid, object> _objects = [];
        private readonly Dictionary<Guid, (PropertyValues Values, List<(INavigation Navigation, object? Value)> Targets)> _values = [];

        public Dictionary<Guid, EntityEntry> Tracked { get; } = tracked;

        public bool HasNew => this._objects.Count > 0;

        public bool IsNew(object item) => item is IIdentifiable identifiable && this._objects.TryGetValue(identifiable.Id, out var known) && ReferenceEquals(known, item);

        public override void AddReference(string referenceId, object value) => this._objects[Guid.Parse(referenceId)] = value;

        public override string GetReference(object value, out bool alreadyExists) => throw new NotSupportedException();

        public override object ResolveReference(string referenceId)
        {
            if (!Guid.TryParse(referenceId, out var id))
            {
                return null!;
            }

            if (this._objects.TryGetValue(id, out var item))
            {
                return item;
            }

            if (this.Tracked.TryGetValue(id, out var entry))
            {
                if (entry.State is not EntityState.Detached)
                {
                    this._values.TryAdd(id, (entry.CurrentValues.Clone(), Incomplete.TryGetValue(entry.Entity, out _) ? [] : GetTargets(entry)));
                }

                return entry.Entity;
            }

            return findShared(id)!;
        }

        /// <summary>
        /// The objects which were in the context before keep their values and lists, because they may have changes which weren't saved.
        /// </summary>
        public void RestoreValues()
        {
            foreach (var (id, (values, targets)) in this._values)
            {
                var entry = this.Tracked[id];
                foreach (var (navigation, value) in targets)
                {
                    if (value is List<object> items)
                    {
                        var list = (IList)navigation.PropertyInfo!.GetValue(entry.Entity)!;
                        list.Clear();
                        items.ForEach(x => list.Add(x));
                    }
                    else
                    {
                        navigation.PropertyInfo!.SetValue(entry.Entity, value);
                    }
                }

                entry.CurrentValues.SetValues(values);
            }
        }

        private static List<(INavigation Navigation, object? Value)> GetTargets(EntityEntry entry)
            => [.. entry.Metadata.GetNavigations().Where(x => x.PropertyInfo is not null).Select(x => (x, x.PropertyInfo!.GetValue(entry.Entity) is var value && x.IsCollection ? ((IEnumerable)value!).Cast<object>().ToList() : value))];
    }
}
