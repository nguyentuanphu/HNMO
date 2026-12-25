// <copyright file="MountChainPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.Persistence;

/// <summary>
/// Craft and salvage of the Mount Chain against a real PostgreSQL database: the bag, the Zen and the receipt are in the
/// database together, and the shards follow exactly once, also when the answer of the write got lost.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class MountChainPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private const byte BagSlot = 20;
    private const int StartShards = 50;
    private string _folder = string.Empty;

    /// <summary>A folder per test.</summary>
    [SetUp]
    public void CreateFolder()
    {
        MountChainPlugIn.ArenaOverride = false;
        this._folder = Path.Combine(Path.GetTempPath(), $"hnmo-mc-pg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._folder);
    }

    /// <summary>Removes the folder.</summary>
    [TearDown]
    public void DeleteFolder()
    {
        MountChainPlugIn.ArenaOverride = null;
        Directory.Delete(this._folder, true);
    }

    /// <summary>The change is written completely, or not at all, and the shards follow the database.</summary>
    /// <param name="craft">Whether it's the craft, otherwise the salvage.</param>
    /// <param name="outcome">What happens around the write.</param>
    /// <param name="login">The account.</param>
    /// <returns>A task.</returns>
    [TestCase(true, "ok", "test0")]
    [TestCase(false, "ok", "test1")]
    [TestCase(true, "refused", "test2")]
    [TestCase(false, "refused", "test3")]
    [TestCase(true, "answer lost", "test4")]
    [TestCase(false, "answer lost", "test5")]
    [TestCase(true, "stopped before", "test6")]
    [TestCase(false, "stopped before", "test7")]
    public async Task BagAndShardsStayTogetherAsync(bool craft, string outcome, string login)
    {
        var plugIn = this.CreatePlugIn();
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        plugIn.GetEngine().AwardShards(login, StartShards);
        var mount = player.PersistenceContext.CreateNew<Item>();
        mount.Definition = this.Configuration.Items.First(d => d is { Group: 13, Number: 2 });
        mount.Durability = 255;
        Assert.That(await player.Inventory!.AddItemAsync(BagSlot, mount).ConfigureAwait(false), Is.True);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        plugIn.CommitHook = outcome switch
        {
            "refused" => (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused),
            "stopped before" => (_, _) => ValueTask.FromResult<AssetCommitStatus?>(null),
            "answer lost" => async (p, request) =>
            {
                Assert.That(await AssetOperationCommitter.CommitAsync(p, request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
                return null;
            },
            _ => null,
        };

        await (craft ? plugIn.CraftTierAsync(player, "second") : plugIn.SalvageDuplicateAsync(player, "first")).ConfigureAwait(false);

        if (outcome is "answer lost" or "stopped before")
        {
            Assert.That(ShardsOf(plugIn, login), Is.EqualTo(StartShards), "no shards move before the answer is known");

            // The next login loads the character from the database.
            player = await this.LoadAgainAsync(login).ConfigureAwait(false);
            plugIn = this.CreatePlugIn();
            await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
            await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        }

        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True, "the player can save afterwards");
        var isWritten = outcome is "ok" or "answer lost";
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var saved = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.Single(c => c.Name == player.Name).Inventory!;
        var expectedItems = !isWritten ? new short[] { 2 } : craft ? [0] : [];
        Assert.Multiple(() =>
        {
            Assert.That(saved.Items.Select(i => i.Definition!.Number), Is.EqualTo(expectedItems));
            Assert.That(saved.Money, Is.EqualTo(StartMoney - (craft && isWritten ? 1_000 : 0)));
            Assert.That(ShardsOf(plugIn, login), Is.EqualTo(StartShards + (!isWritten ? 0 : craft ? -6 : 2)));
            Assert.That(plugIn.GetEngine().GetPendingOperation(login), Is.Null);
        });
    }

    private static int ShardsOf(MountChainPlugIn plugIn, string login) =>
        plugIn.GetEngine().Store.Read(d => d.Accounts.TryGetValue(login, out var account) ? account.Shards : 0);

    // Version 0.75 has only the first mount, so the second one is a pet which it has.
    private MountChainPlugIn CreatePlugIn() => new()
    {
        Configuration = new MountChainConfiguration
        {
            FileName = Path.Combine(this._folder, "state.json"),
            Tiers =
            [
                new() { Id = "first", ItemNumber = 2, ShardsOnSalvage = 2 },
                new() { Id = "second", ItemNumber = 0, ShardsRequired = 6, PreviousTierId = "first", PreviousMountsRequired = 1, ZenCost = 1_000 },
            ],
        },
    };

    private async Task<Player> LoadAgainAsync(string login)
    {
        var player = await this.LoadAccountAsync(login).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First()).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return player;
    }
}
