// <copyright file="TypedContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Concurrent;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

/// <summary>A context for the objects of one type, with what belongs to them. Its model has only the types which it needs for that.</summary>
public class TypedContext : EntityDataContext
{
    private const string GameConfigurationId = "GameConfigurationId";

    private static readonly ConcurrentDictionary<Type, EditScope> Scopes = new();

    /// <summary>Initializes a new instance of the <see cref="TypedContext"/> class.</summary>
    /// <param name="editType">The type of the data model, or its stored type.</param>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentException">The type isn't stored.</exception>
    public TypedContext(Type editType, DbContextOptions options)
        : base(options)
    {
        this.EditType = GetStoredType(editType);
        this.Scope = Scopes.GetOrAdd(this.EditType, static type => EditScope.Of(CompleteModel, type));
        this.SavingChanges += (_, _) => this.PrepareChanges();
    }

    /// <summary>Gets the stored type which is edited.</summary>
    public Type EditType { get; }

    /// <summary>Gets or sets the identifier of the configuration to which new objects belong.</summary>
    /// <remarks>The configuration itself isn't added to the context, because it would bring everything else with it.</remarks>
    public Guid? CurrentGameConfigurationId { get; set; }

    /// <summary>Gets the types of the model.</summary>
    public EditScope Scope { get; }

    /// <summary>Creates the context for a type.</summary>
    /// <param name="editType">The type of the data model, or its stored type.</param>
    /// <param name="options">The options.</param>
    /// <returns>The context.</returns>
    /// <remarks>The types which a running game stores have a class of their own.</remarks>
    public static TypedContext Create(Type editType, DbContextOptions options) => GetStoredType(editType).Name switch
    {
        nameof(CastleSiegeData) => new CastleSiegeDataTypedContext(options),
        nameof(CastleSiegeGuildRegistration) => new CastleSiegeGuildRegistrationTypedContext(options),
        nameof(CastleSiegePendingReward) => new CastleSiegePendingRewardTypedContext(options),
        nameof(CrywolfData) => new CrywolfDataTypedContext(options),
        nameof(GensAbuse) => new GensAbuseTypedContext(options),
        nameof(GensMember) => new GensMemberTypedContext(options),
        nameof(MiniGameRankingEntry) => new MiniGameRankingEntryTypedContext(options),
        nameof(PlugInConfiguration) => new PlugInConfigurationTypedContext(options),
        nameof(SystemConfiguration) => new SystemConfigurationTypedContext(options),
        _ => new TypedContext(editType, options),
    };

    /// <inheritdoc />
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, MyModelCacheKeyFactory>();
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.IgnoreTypes(x => !this.Scope.Contains(x));
    }

    private static Type GetStoredType(Type editType)
        => typeof(TypedContext).Assembly.GetPersistentTypeOf(editType) ?? throw new ArgumentException($"{editType} isn't stored.", nameof(editType));

    private void PrepareChanges()
    {
        foreach (var entry in this.ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified).ToList())
        {
            var type = entry.Metadata.ClrType;
            if (this.Scope.ReadOnly.Contains(type))
            {
                entry.State = EntityState.Unchanged;
            }
            else if (type == this.EditType && entry.State is EntityState.Added && this.CurrentGameConfigurationId is { } id
                && entry.Metadata.FindProperty(GameConfigurationId) is not null && entry.Property(GameConfigurationId) is { CurrentValue: null } property)
            {
                property.CurrentValue = id;
            }
        }
    }
}
