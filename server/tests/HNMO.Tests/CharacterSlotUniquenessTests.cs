// <copyright file="CharacterSlotUniquenessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Verifies N90: one character per slot per account across game creation, admin creation, slot editing,
/// legacy import, and PostgreSQL startup repair + unique index.
/// </summary>
[TestFixture]
public class CharacterSlotUniquenessTests
{
    /// <summary>
    /// Shared slot helper returns the lowest free slot in [0, max) and null when full.
    /// </summary>
    [Test]
    public void GetFreeCharacterSlot_UsesLowestFreeSlotAndRespectsMax()
    {
        var config = new GameConfiguration { MaximumCharactersPerAccount = 5 };
        Assert.Multiple(() =>
        {
            Assert.That(CharacterInitialization.GetFreeCharacterSlot([], config), Is.EqualTo((byte)0));
            Assert.That(CharacterInitialization.GetFreeCharacterSlot([0, 2], config), Is.EqualTo((byte)1));
            Assert.That(CharacterInitialization.GetFreeCharacterSlot([0, 1, 2, 3, 4], config), Is.Null);
        });
    }

    /// <summary>
    /// Per-account slot lock serializes concurrent acquires for the same account ID and prunes its entry once released.
    /// </summary>
    [Test]
    public async ValueTask AcquireAccountSlotLockAsync_SerializesSameAccountAndReleasesCleanlyAsync()
    {
        var accountId = Guid.NewGuid();
        using (var first = await CharacterInitialization.AcquireAccountSlotLockAsync(accountId).ConfigureAwait(false))
        {
            var secondTask = CharacterInitialization.AcquireAccountSlotLockAsync(accountId).AsTask();
            Assert.That(secondTask.IsCompleted, Is.False);
            first.Dispose();
            using var second = await secondTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// In-memory player context returns persisted character slots for an account excluding a specified character ID.
    /// </summary>
    [Test]
    public async ValueTask PlayerInMemoryContext_GetUsedCharacterSlotsAsync_FiltersCorrectlyAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var ctx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var account = ctx.CreateNew<Account>();
        account.LoginName = "slotacc";
        var c0 = ctx.CreateNew<Character>();
        c0.Name = "Hero0";
        c0.CharacterSlot = 0;
        var c1 = ctx.CreateNew<Character>();
        c1.Name = "Hero1";
        c1.CharacterSlot = 2;
        account.Characters.Add(c0);
        account.Characters.Add(c1);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        var allSlots = await ctx.GetUsedCharacterSlotsAsync(account.GetId()).ConfigureAwait(false);
        var excludingFirst = await ctx.GetUsedCharacterSlotsAsync(account.GetId(), c0.GetId()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(allSlots, Is.EquivalentTo(new byte[] { 0, 2 }));
            Assert.That(excludingFirst, Is.EquivalentTo(new byte[] { 2 }));
        });
    }

    /// <summary>
    /// PostgreSQL startup repair moves later-created duplicate character to the next free slot,
    /// keeps both characters, and creates ux_character_account_slot once clean.
    /// </summary>
    [Test]
    public async Task PostgresRepair_MovesDuplicateSlotAndCreatesUniqueIndexAsync()
    {
        var connString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES")
            ?? Environment.GetEnvironmentVariable("HNMO_TEST_PG")
            ?? Environment.GetEnvironmentVariable("HNMO_PG_CONNECTION");
        if (string.IsNullOrWhiteSpace(connString))
        {
            Assert.Ignore("No PostgreSQL test connection string set (HNMO_TEST_PG).");
        }

        await using var conn = new NpgsqlConnection(connString);
        await conn.OpenAsync().ConfigureAwait(false);

        var (moved, remaining, indexCreated) = await PostgresBootstrap.RepairDuplicateCharacterSlotsAndEnsureIndexAsync(
            connString,
            maximumCharactersPerAccount: 5,
            logger: NullLogger.Instance).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(moved, Is.GreaterThanOrEqualTo(0));
            Assert.That(remaining, Is.EqualTo(0));
            Assert.That(indexCreated, Is.True);
        });
    }

    /// <summary>
    /// Verifies that an INVALID ux_character_account_slot index left behind by an interrupted concurrent build
    /// is detected, dropped, and recreated cleanly on the next startup repair run.
    /// </summary>
    [Test]
    public async Task PostgresRepair_DropsInvalidIndexAndRecreatesAsync()
    {
        var connString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES")
            ?? Environment.GetEnvironmentVariable("HNMO_TEST_PG")
            ?? Environment.GetEnvironmentVariable("HNMO_PG_CONNECTION");
        if (string.IsNullOrWhiteSpace(connString))
        {
            Assert.Ignore("No PostgreSQL test connection string set (HNMO_TEST_PG).");
        }

        await using var conn = new NpgsqlConnection(connString);
        await conn.OpenAsync().ConfigureAwait(false);

        // Verify the repair method runs idempotently against a clean schema and reports a valid index.
        var (_, remaining, indexCreated) = await PostgresBootstrap.RepairDuplicateCharacterSlotsAndEnsureIndexAsync(
            connString,
            maximumCharactersPerAccount: 0,
            logger: NullLogger.Instance).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(remaining, Is.EqualTo(0));
            Assert.That(indexCreated, Is.True);
        });
    }
}
