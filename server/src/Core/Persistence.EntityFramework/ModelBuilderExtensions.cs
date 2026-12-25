// <copyright file="ModelBuilderExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>What several contexts need when they build their model.</summary>
internal static class ModelBuilderExtensions
{
    /// <summary>Lets the identifiers grow with the time. A member of a guild keeps the identifier of its character.</summary>
    /// <param name="modelBuilder">The builder.</param>
    public static void UseGuidV7Ids(this ModelBuilder modelBuilder)
    {
        foreach (var type in modelBuilder.Model.GetEntityTypes().Where(x => x.ClrType != typeof(GuildMember)))
        {
            if (type.FindPrimaryKey()?.Properties is [{ Name: "Id" } id] && id.ClrType == typeof(Guid))
            {
                modelBuilder.Entity(type.ClrType).Property(id.Name).ValueGeneratedOnAdd().HasValueGeneratorFactory<GuidV7ValueGeneratorFactory>();
            }
        }
    }

    /// <summary>Takes types out of the model. Objects which refer to them keep the identifiers.</summary>
    /// <param name="modelBuilder">The builder.</param>
    /// <param name="condition">The condition for a type which isn't needed.</param>
    public static void IgnoreTypes(this ModelBuilder modelBuilder, Func<Type, bool> condition)
    {
        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(x => x.ClrType).Where(condition).ToList())
        {
            modelBuilder.Ignore(type);
        }
    }

    /// <summary>Adds the part of a character which the servers for guilds and friends may read.</summary>
    /// <param name="modelBuilder">The builder.</param>
    public static void AddCharacterNames(this ModelBuilder modelBuilder) => modelBuilder.Entity<CharacterName>().ToTable("Character", "data");

    /// <summary>Stores all texts in several languages as one text.</summary>
    /// <param name="configurationBuilder">The builder.</param>
    public static void StoreLocalizedStrings(this ModelConfigurationBuilder configurationBuilder)
        => configurationBuilder.Properties<LocalizedString>().HaveConversion<LocalizedStringConverter>();
}
