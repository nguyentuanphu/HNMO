// <copyright file="SampleValues.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using GuildPosition = HNMO.Interfaces.GuildPosition;
using LocalizedString = HNMO.Interfaces.LocalizedString;

/// <summary>Makes objects whose properties all have a value of their own.</summary>
internal static class SampleValues
{
    /// <summary>Gets the values of the primary key as a text.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The text.</returns>
    public static string GetKey(EntityEntry entry)
        => string.Join(';', entry.Metadata.FindPrimaryKey()!.Properties.Select(x => entry.Property(x.Name).CurrentValue));

    /// <summary>Gets a value for a property.</summary>
    /// <param name="property">The property.</param>
    /// <param name="number">The number which makes the value different from others.</param>
    /// <returns>The value.</returns>
    public static object GetSample(IProperty property, int number) => (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) switch
    {
        var type when type.IsEnum => Enum.GetValues(type).GetValue(Enum.GetValues(type).Length - 1)!,
        var type when type == typeof(Guid) => Guid.NewGuid(),
        var type when type == typeof(string) => property.Name == nameof(ItemSlotType.RawItemSlots) ? "1;2;70" : $"{number}"[^Math.Min($"{number}".Length, 3)..],
        var type when type == typeof(LocalizedString) => new LocalizedString($"{number}||vi={number} ơ"),
        var type when type == typeof(DateTime) => new DateTime(2026, 12, 25, 1, 2, 3, DateTimeKind.Utc).AddSeconds(number),
        var type when type == typeof(TimeSpan) => TimeSpan.FromSeconds(number),
        var type when type == typeof(byte[]) => BitConverter.GetBytes(number),
        var type when type == typeof(bool) => true,
        var type when type == typeof(float) => number + 0.25f,
        var type => Convert.ChangeType(number % 100 + 1, type, System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>Determines whether the target of a navigation belongs to its owner.</summary>
    /// <param name="navigation">The navigation.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public static bool IsPart(INavigation navigation)
        => navigation.DeclaringType.ClrType.GetProperty(navigation.Name.StartsWith("Raw", StringComparison.Ordinal) ? navigation.Name[3..] : navigation.Name) is { } property
           && Attribute.IsDefined(property, typeof(HNMO.DataModel.Composition.MemberOfAggregateAttribute), true);

    /// <summary>Makes an object and one for each reference and list of what belongs to it. All other references lead to one of the objects.</summary>
    /// <param name="rootType">The type of the object.</param>
    /// <param name="others">Other objects to which the references can lead.</param>
    /// <returns>All objects. The first one is the root.</returns>
    public static List<object> CreateGraph(Type rootType, IEnumerable<object> others)
    {
        var result = new List<object>();
        var number = 0;
        var model = EntityDataContext.CompleteModel;
        Create(rootType);
        var targets = result.Concat(others).ToLookup(x => x.GetType());
        foreach (var item in result)
        {
            foreach (var navigation in model.FindEntityType(item.GetType())!.GetNavigations().Where(x => !IsPart(x)))
            {
                if (navigation.Name.StartsWith("Joined", StringComparison.Ordinal))
                {
                    var target = navigation.TargetEntityType.GetForeignKeys().Single(x => x != navigation.ForeignKey).PrincipalEntityType.ClrType;
                    var collection = item.GetType().GetProperty(navigation.Name["Joined".Length..])!.GetValue(item)!;
                    collection.GetType().GetMethod("Add")!.Invoke(collection, [targets[target].First()]);
                }
                else if (navigation is { IsCollection: false, IsOnDependent: true } && (navigation.Inverse is not { } inverse || !IsPart(inverse)))
                {
                    navigation.PropertyInfo!.SetValue(item, targets[navigation.TargetEntityType.ClrType].FirstOrDefault());
                }
                else
                {
                    // It's the other side of a reference.
                }
            }
        }

        return result;

        object Create(Type type)
        {
            var isFirst = result.All(x => x.GetType() != type);
            var item = Activator.CreateInstance(type)!;
            result.Add(item);
            var entityType = model.FindEntityType(type)!;
            foreach (var property in entityType.GetProperties().Where(x => x.PropertyInfo is not null && !x.IsForeignKey()))
            {
                property.PropertyInfo!.SetValue(item, GetSample(property, ++number));
            }

            foreach (var navigation in entityType.GetNavigations().Where(x => isFirst && IsPart(x)))
            {
                var part = Create(navigation.TargetEntityType.ClrType);
                if (navigation.IsCollection)
                {
                    var collection = navigation.PropertyInfo!.GetValue(item)!;
                    collection.GetType().GetMethod("Add")!.Invoke(collection, [part]);
                }
                else
                {
                    navigation.PropertyInfo!.SetValue(item, part);
                }
            }

            return item;
        }
    }
}
