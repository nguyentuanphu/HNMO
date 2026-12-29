// <copyright file="AggregateParts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections;
using System.Collections.Generic;
using HNMO.DataModel.Composition;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Finds the objects which belong to another one.</summary>
internal static class AggregateParts
{
    private static readonly HashSet<Type> SharedConfigurationTypes =
    [
        typeof(AttributeDefinition), typeof(ItemOption), typeof(ItemOptionDefinition), typeof(CharacterClass), typeof(Skill), typeof(MasterSkillDefinition),
    ];

    /// <summary>Gets the entries of an object and of everything in the memory which belongs to it. Nothing is loaded.</summary>
    /// <param name="context">The context.</param>
    /// <param name="root">The object. It's the last one of the result.</param>
    /// <returns>The entries.</returns>
    public static List<EntityEntry> GetEntries(DbContext context, object root)
    {
        var result = new List<EntityEntry>();
        Add(context.Entry(root), result, [], new HashSet<object>(ReferenceEqualityComparer.Instance));
        return result;
    }

    /// <summary>Changes the state of an object and of everything in the memory which belongs to it.</summary>
    /// <param name="context">The context.</param>
    /// <param name="root">The object.</param>
    /// <param name="change">Changes one entry.</param>
    /// <remarks>The context takes new objects apart when they leave it, so that they are put together again.</remarks>
    public static void Change(DbContext context, object root, Action<EntityEntry> change)
    {
        var entries = new List<EntityEntry>();
        var links = new List<(object Owner, INavigation Navigation, object Part)>();
        Add(context.Entry(root), entries, links, new HashSet<object>(ReferenceEqualityComparer.Instance));
        entries.ForEach(change);
        foreach (var (owner, navigation, part) in links)
        {
            if (!navigation.IsCollection)
            {
                navigation.PropertyInfo!.SetValue(owner, part);
            }
            else if (navigation.PropertyInfo!.GetValue(owner) is IList list && !list.Contains(part))
            {
                list.Add(part);
            }
            else
            {
                // It's still there.
            }
        }
    }

    /// <summary>Determines whether the target of a navigation belongs to its owner.</summary>
    /// <param name="navigation">The navigation.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public static bool IsPart(INavigation navigation)
        => navigation.DeclaringType.ClrType.GetProperty(navigation.Name.StartsWith("Raw", StringComparison.Ordinal) ? navigation.Name[3..] : navigation.Name) is { } property
           && Attribute.IsDefined(property, typeof(MemberOfAggregateAttribute), true);

    private static void Add(EntityEntry entry, List<EntityEntry> result, List<(object Owner, INavigation Navigation, object Part)> links, HashSet<object> known)
    {
        if (!known.Add(entry.Entity))
        {
            return;
        }

        foreach (var navigation in entry.Metadata.GetNavigations().Where(x => IsPart(x) && !x.TargetEntityType.IsOwned() && !SharedConfigurationTypes.Contains(x.TargetEntityType.ClrType)))
        {
            var value = navigation.PropertyInfo?.GetValue(entry.Entity);
            var parts = navigation.IsCollection ? ((IEnumerable?)value)?.Cast<object>().ToList() : value is null ? null : [value];
            foreach (var part in parts ?? [])
            {
                if (entry.Context.Model.FindEntityType(part.GetType()) is not { } partType || partType.IsOwned())
                {
                    continue;
                }

                links.Add((entry.Entity, navigation, part));
                Add(entry.Context.Entry(part), result, links, known);
            }
        }

        result.Add(entry);
    }
}
