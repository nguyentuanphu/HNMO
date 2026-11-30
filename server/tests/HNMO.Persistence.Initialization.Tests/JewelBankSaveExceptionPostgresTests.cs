// <copyright file="JewelBankSaveExceptionPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// What the clear of the master skills (Jewel Bank) relies on, against a real PostgreSQL database: a rejected save makes
/// the context throw (it does not return false), nothing is written, and after the master skills are created again in
/// memory the next successful save leaves each master skill exactly once. Runs only with <c>HNMO_TEST_POSTGRES=1</c>;
/// the database is created again from the migrations.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class JewelBankSaveExceptionPostgresTests
{
    private const string Login = "jbthrow";

    private PersistenceContextProvider _provider = null!;

    private GameConfiguration _configuration = null!;

    /// <summary>Creates the database from the migrations and the Season 6 data.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var recreate = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await recreate.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        this._provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await new VersionSeasonSix.DataInitialization(this._provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var source = new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), this._provider);
        this._configuration = (GameConfiguration)await source.GetOwnerAsync().ConfigureAwait(false);
    }

    /// <summary>A save which fails in the database throws; restoring the cleared master skills leaves them once after the next save.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARejectedClearThrowsAndTheRestoredSkillsAreSavedOnceAsync()
    {
        var masterSkills = this._configuration.Skills.Where(s => s.MasterDefinition is not null).Take(2).ToList();
        Assert.That(masterSkills, Has.Count.EqualTo(2));

        using (var context = this._provider.CreateNewPlayerContext(this._configuration))
        {
            var account = context.CreateNew<Account>();
            account.LoginName = Login;
            account.PasswordHash = "hash";
            account.SecurityCode = string.Empty;
            account.EMail = string.Empty;
            account.Vault = context.CreateNew<ItemStorage>();
            var characterClass = this._configuration.CharacterClasses.First(c => c is { CanGetCreated: true, HomeMap: not null });
            var character = context.CreateNew<Character>();
            character.Name = "JbThrow";
            character.CharacterClass = characterClass;
            character.CurrentMap = characterClass.HomeMap;
            character.CreateDate = DateTime.UtcNow;
            character.KeyConfiguration = new byte[30];
            character.Inventory = context.CreateNew<ItemStorage>();
            character.MasterLevelUpPoints = 3;
            account.Characters.Add(character);
            foreach (var skill in masterSkills)
            {
                var entry = context.CreateNew<SkillEntry>();
                entry.Skill = skill;
                entry.Level = 4;
                character.LearnedSkills.Add(entry);
            }

            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        using (var context = this._provider.CreateNewPlayerContext(this._configuration))
        {
            var account = (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            var character = account.Characters.Single();

            // The clear, as the Jewel Bank does it.
            foreach (var entry in character.LearnedSkills.Where(s => s.Skill?.MasterDefinition is not null).ToList())
            {
                character.LearnedSkills.Remove(entry);
                await context.DeleteAsync(entry).ConfigureAwait(false);
            }

            character.MasterLevelUpPoints = 11;

            // Something in the same save which the database rejects (the login name is varchar(10)).
            account.LoginName = "ThisNameIsFarTooLong";
            Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(async () => await context.SaveChangesAsync().ConfigureAwait(false));

            // The undo of the plug-in: the skills as new rows, the points back; the rejected value is fixed by the test.
            foreach (var skill in masterSkills)
            {
                var entry = context.CreateNew<SkillEntry>();
                entry.Skill = skill;
                entry.Level = 4;
                character.LearnedSkills.Add(entry);
            }

            character.MasterLevelUpPoints = 3;
            account.LoginName = Login;
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        using (var context = this._provider.CreateNewPlayerContext(this._configuration))
        {
            var character = (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!.Characters.Single();
            Assert.That(character.MasterLevelUpPoints, Is.EqualTo(3));
            Assert.That(character.LearnedSkills.Count(s => s.Skill?.MasterDefinition is not null), Is.EqualTo(2));
            Assert.That(character.LearnedSkills.Select(s => s.Skill!.Number).Order(), Is.EqualTo(masterSkills.Select(s => s.Number).Order()));
        }
    }
}
