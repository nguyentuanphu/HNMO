// <copyright file="EntityDataContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>The complete model of a game with all its tables (section 2.2 of the persistence-ef spec).</summary>
/// <param name="options">The options.</param>
/// <remarks>As everywhere with a default in the database, a new object with the value 0 gets this default when it is added.</remarks>
public class EntityDataContext(DbContextOptions options) : ExtendedTypeContext(options)
{
    private const string DefaultExperienceFormula = "if(level == 0, 0, if(level < 256, 10 * (level + 8) * (level - 1) * (level - 1), (10 * (level + 8) * (level - 1) * (level - 1)) + (1000 * (level - 247) * (level - 256) * (level - 256))))";
    private const string DefaultMasterExperienceFormula = "(505 * level * level * level) + (35278500 * level) + (228045 * level * level)";

    private static readonly Lazy<IModel> Complete = new(() =>
    {
        // No connection is opened for the model.
        using var context = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql().Options);
        return context.Model;
    });

    /// <summary>Gets the model with all tables of a game.</summary>
    public static IModel CompleteModel => Complete.Value;

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        GuildContext.ConfigureModel(modelBuilder);
        FriendContext.ConfigureModel(modelBuilder);
        ConfigureAccounts(modelBuilder);
        ConfigureCharacters(modelBuilder);
        ConfigureCastleSiege(modelBuilder);
        ConfigureGame(modelBuilder);
        modelBuilder.UseGuidV7Ids();
    }

    private static void ConfigureAccounts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(account =>
        {
            account.Property(x => x.LoginName).HasMaxLength(10).IsRequired();
            account.Property(x => x.LanguageIsoCode).HasMaxLength(3).HasDefaultValue("en");
            account.HasIndex(x => x.LoginName).IsUnique();
        });
        modelBuilder.Entity<AccountExternalLink>(link =>
        {
            link.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
            link.HasIndex(x => x.CodeHash);
            link.HasIndex(x => new { x.AccountId, x.Provider }).IsUnique();
            link.HasIndex(x => new { x.Provider, x.ExternalUserId }).IsUnique();
        });
        modelBuilder.Entity<AssetOperation>(operation =>
        {
            operation.Property(x => x.Kind).HasMaxLength(64);
            operation.Property(x => x.PayloadHash).HasMaxLength(128);
            operation.Property(x => x.PendingKey).HasMaxLength(64);
            operation.Property(x => x.Source).HasMaxLength(32);
            operation.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
            operation.HasIndex(x => new { x.AccountId, x.PendingCount });
        });
        modelBuilder.Entity<CashShopCoinGrant>(grant =>
        {
            grant.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
            grant.HasIndex(x => x.Reference).IsUnique();
            grant.HasIndex(x => new { x.AccountId, x.AppliedAt });
        });
        modelBuilder.Entity<CashShopStorageItem>().HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        modelBuilder.Entity<JewelBankBalance>(balance =>
        {
            balance.Property(x => x.JewelKey).HasMaxLength(64);
            balance.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
            balance.HasIndex(x => new { x.AccountId, x.JewelKey }).IsUnique();
        });
    }

    private static void ConfigureCharacters(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Character>(character =>
        {
            character.Property(x => x.Name).HasMaxLength(10).IsRequired();
            character.HasIndex(x => x.Name).IsUnique();
            character.HasOne(x => x.RawCharacterClass).WithMany().HasForeignKey(x => x.CharacterClassId).IsRequired().OnDelete(DeleteBehavior.Cascade);
            character.HasMany(x => x.RawLetters).WithOne().HasForeignKey(x => x.ReceiverId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LetterHeader>().Ignore(x => x.ReceiverName);

        // The table has no column for it, so that the sender of a letter has always the usual status after it is loaded.
        modelBuilder.Entity<AppearanceData>().Ignore(x => x.CharacterStatus);
        modelBuilder.Entity<Item>().HasIndex(x => x.Serial);
        modelBuilder.Entity<GuildMember>().HasOne<Character>().WithMany().HasForeignKey(x => x.Id);
        modelBuilder.Entity<GuildChatBinding>(binding =>
        {
            binding.HasOne<Guild>().WithMany().HasForeignKey(x => x.GuildId);
            binding.HasIndex(x => new { x.Provider, x.ExternalChannelId }).IsUnique();
            binding.HasIndex(x => new { x.GuildId, x.Scope, x.Provider }).IsUnique();
        });
        modelBuilder.Entity<GensMember>(member =>
        {
            member.HasOne<Character>().WithMany().HasForeignKey(x => x.CharacterId);
            member.HasIndex(x => x.CharacterId).IsUnique();
        });
        modelBuilder.Entity<GensAbuse>(abuse =>
        {
            abuse.HasOne<Character>().WithMany().HasForeignKey(x => x.KillerId);
            abuse.HasOne<Character>().WithMany().HasForeignKey(x => x.VictimId);
            abuse.HasIndex(x => new { x.KillerId, x.VictimId }).IsUnique();
        });
    }

    private static void ConfigureCastleSiege(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CastleSiegeConfiguration>(siege =>
        {
            siege.Property(x => x.CrownHoldTimeSeconds).HasDefaultValue(30);
            siege.Property(x => x.MaxAttackingGuilds).HasDefaultValue(3);
            siege.Property(x => x.RegisterMinLevel).HasDefaultValue(200);
            siege.Property(x => x.RegisterMinMembers).HasDefaultValue(20);
            siege.Property(x => x.SignOfLordItemLevel).HasDefaultValue((byte)3);
            siege.HasOne(x => x.RawCastleSiegeMapDefinition).WithMany().HasForeignKey(x => x.CastleSiegeMapDefinitionId).OnDelete(DeleteBehavior.Restrict);
            siege.HasOne(x => x.RawLandOfTrialsMapDefinition).WithMany().HasForeignKey(x => x.LandOfTrialsMapDefinitionId).OnDelete(DeleteBehavior.Restrict);
            siege.HasOne(x => x.RawRewardItemDefinition).WithMany().HasForeignKey(x => x.RewardItemDefinitionId).OnDelete(DeleteBehavior.Restrict);
            siege.HasOne(x => x.RawSignOfLordItemDefinition).WithMany().HasForeignKey(x => x.SignOfLordItemDefinitionId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CastleSiegeNpcDefinition>(npc =>
        {
            npc.HasOne(x => x.RawMonsterDefinition).WithMany().HasForeignKey(x => x.MonsterDefinitionId).IsRequired().OnDelete(DeleteBehavior.Restrict);
            npc.HasIndex(x => new { x.MonsterDefinitionId, x.InstanceId });
        });
        modelBuilder.Entity<CastleSiegeData>().HasOne<Guild>().WithMany().HasForeignKey(x => x.OwnerGuildId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<CastleSiegeNpcState>().HasIndex(x => new { x.MonsterNumber, x.InstanceId }).IsUnique();
        modelBuilder.Entity<CastleSiegeGuild>(guild =>
        {
            guild.Property(x => x.GuildName).HasMaxLength(8);
            guild.HasOne<Guild>().WithMany().HasForeignKey(x => x.GuildId);
            guild.HasIndex(x => x.GuildId).IsUnique();
        });
        modelBuilder.Entity<CastleSiegeGuildRegistration>(registration =>
        {
            registration.Property(x => x.GuildName).HasMaxLength(8);
            registration.HasOne<Guild>().WithMany().HasForeignKey(x => x.GuildId);
            registration.HasIndex(x => x.GuildId).IsUnique();
        });
        modelBuilder.Entity<CastleSiegePendingReward>(reward =>
        {
            reward.HasOne<Character>().WithMany().HasForeignKey(x => x.CharacterId);
            reward.HasOne<ItemDefinition>().WithMany().HasForeignKey(x => x.ItemDefinitionId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureGame(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GameConfiguration>(game =>
        {
            game.Property(x => x.ExcellentItemDropLevelDelta).HasDefaultValue((byte)25);
            game.Property(x => x.ExperienceFormula).HasDefaultValue(DefaultExperienceFormula);
            game.Property(x => x.MasterExperienceFormula).HasDefaultValue(DefaultMasterExperienceFormula);
            game.Property(x => x.ItemDropDuration).HasDefaultValue(TimeSpan.FromMinutes(1));
            game.Property(x => x.MoneyDropDuration).HasDefaultValue(TimeSpan.FromSeconds(15));
        });
        modelBuilder.Entity<GameServerDefinition>().Property(x => x.PvpEnabled).HasDefaultValue(true);
        modelBuilder.Entity<ItemDefinition>().HasOne(x => x.RawStatProfile).WithMany().HasForeignKey(x => x.StatProfileId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ItemRequirementFormula>().HasIndex("ItemStatProfileId", nameof(ItemRequirementFormula.AttributeId)).IsUnique();
        modelBuilder.Entity<ItemStatTerms>().HasIndex("ItemStatProfileId", nameof(ItemStatTerms.AttributeId)).IsUnique();
        modelBuilder.Entity<ItemStatProfile>().HasIndex("GameConfigurationId", nameof(ItemStatProfile.Name)).IsUnique();
        modelBuilder.Entity<PlugInConfiguration>(plugIn =>
        {
            plugIn.HasIndex("GameConfigurationId");
            plugIn.HasIndex("GameConfigurationId", nameof(PlugInConfiguration.TypeId)).IsUnique();
            plugIn.Ignore(x => x.Name);
        });
        modelBuilder.Entity<MiniGameRankingEntry>(entry =>
        {
            entry.HasOne(x => x.RawCharacter).WithMany().HasForeignKey(x => x.CharacterId).OnDelete(DeleteBehavior.Cascade);
            entry.HasOne(x => x.RawMiniGame).WithMany().HasForeignKey(x => x.MiniGameId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
