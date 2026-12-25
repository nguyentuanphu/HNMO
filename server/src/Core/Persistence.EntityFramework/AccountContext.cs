// <copyright file="AccountContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>Stores the accounts with their characters. The configuration isn't part of it, an object has only the identifiers of its definitions.</summary>
/// <param name="options">The options.</param>
public class AccountContext(DbContextOptions options) : EntityDataContext(options)
{
    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // The attributes of a character are data, although their class is one of the attribute system.
        modelBuilder.IgnoreTypes(x => IsConfiguration(x) || x == typeof(Guild) || x == typeof(GuildMember));

        // With it, a storage would come into the context with each of its items.
        modelBuilder.Entity<Item>().Ignore(x => x.RawItemStorage);
    }

    private static bool IsConfiguration(Type type) => IsConfigurationLink(type) || (type != typeof(StatAttribute) && type.BaseType?.Namespace is { } name
        && (name.Contains("Configuration", StringComparison.Ordinal) || name.Contains("AttributeSystem", StringComparison.Ordinal)));

    /// <summary>An entry between two types has no base type, only its table tells where it belongs.</summary>
    private static bool IsConfigurationLink(Type type) => type.BaseType == typeof(object) && type.GetCustomAttribute<TableAttribute>()?.Schema == "config";
}
