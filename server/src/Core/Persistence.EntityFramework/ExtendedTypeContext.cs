// <copyright file="ExtendedTypeContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.DataModel.Composition;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

/// <summary>Builds the model of the stored classes. The types of the data model below them have no tables.</summary>
/// <param name="options">The options.</param>
public abstract class ExtendedTypeContext(DbContextOptions options) : DbContext(options)
{
    private const string ReferencePrefix = "Raw";
    private const string JoinPrefix = "Joined";

    private static readonly IReadOnlyList<Type> StoredTypes =
    [
        .. typeof(ExtendedTypeContext).Assembly.GetTypes().Where(x => x.IsDefined(typeof(TableAttribute), false)).OrderBy(x => x.Name, StringComparer.Ordinal),
    ];

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.StoreLocalizedStrings();
    }

    /// <inheritdoc />
    /// <remarks>
    /// Tables without a reference to their owner get a column with the name of the owner. When the owner has several lists of the same type,
    /// the columns are numbered in the alphabetical order of the lists. Unconfirmed: the spec has only the names of these columns.
    /// </remarks>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("data");
        modelBuilder.Ignore<SimpleElement>();
        foreach (var type in StoredTypes)
        {
            for (var baseType = type.BaseType; baseType is not null && baseType != typeof(object); baseType = baseType.BaseType)
            {
                modelBuilder.Ignore(baseType);
            }
        }

        foreach (var type in StoredTypes)
        {
            var entity = modelBuilder.Entity(type);
            foreach (var property in type.GetProperties().OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                if (Attribute.IsDefined(property, typeof(TransientAttribute), true))
                {
                    entity.Ignore(property.Name);
                }
                else if (StoredTypes.Contains(property.PropertyType))
                {
                    AddReference(entity, property);
                }
                else if (property.PropertyType.IsGenericType && property.PropertyType.GetGenericArguments() is [var element] && StoredTypes.Contains(element))
                {
                    AddCollection(modelBuilder, entity, property, element);
                }
            }
        }
    }

    private static void AddReference(EntityTypeBuilder entity, PropertyInfo property)
    {
        // The owner has already a list, which leads to this reference. The entries between two types are added with their list, too.
        if (property.IsDefined(typeof(IsLinkToParentAttribute)) || !property.Name.StartsWith(ReferencePrefix, StringComparison.Ordinal))
        {
            return;
        }

        var name = property.Name[ReferencePrefix.Length..];
        var reference = entity.HasOne(property.PropertyType, property.Name);
        if (IsOwned(entity.Metadata.ClrType, name))
        {
            reference.WithOne().HasForeignKey(entity.Metadata.ClrType, name + "Id").OnDelete(DeleteBehavior.Cascade);
        }
        else
        {
            reference.WithMany().HasForeignKey(name + "Id");
        }
    }

    private static void AddCollection(ModelBuilder modelBuilder, EntityTypeBuilder entity, PropertyInfo property, Type element)
    {
        var owner = entity.Metadata.ClrType;
        if (property.Name.StartsWith(JoinPrefix, StringComparison.Ordinal))
        {
            var target = element.Name[owner.Name.Length..];
            var join = modelBuilder.Entity(element);
            join.HasKey(owner.Name + "Id", target + "Id");
            entity.HasMany(element, property.Name).WithOne(owner.Name).HasForeignKey(owner.Name + "Id");
            join.HasOne(element.GetProperty(target)!.PropertyType, target).WithMany().HasForeignKey(target + "Id");
            return;
        }

        var link = element.GetProperties().SingleOrDefault(x => x.PropertyType == owner && x.IsDefined(typeof(IsLinkToParentAttribute)));
        var collection = entity.HasMany(element, property.Name).WithOne(link?.Name);
        if (link is not null)
        {
            collection.HasForeignKey(link.Name[ReferencePrefix.Length..] + "Id");
        }

        collection.OnDelete(DeleteBehavior.Cascade);
    }

    private static bool IsOwned(Type type, string name) => type.GetProperties().Any(x => x.Name == name && Attribute.IsDefined(x, typeof(MemberOfAggregateAttribute), true));
}
