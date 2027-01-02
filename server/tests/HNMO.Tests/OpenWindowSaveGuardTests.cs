// <copyright file="OpenWindowSaveGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemStacks;
using NUnit.Framework;

/// <summary>
/// Regression tests verifying that direct <c>SaveProgressAsync()</c> callers refuse with the standard EN/VI message
/// when a player still has an unstored item in <see cref="Player.TemporaryStorage"/> (post-mix state).
/// </summary>
[TestFixture]
public class OpenWindowSaveGuardTests
{
    private static async ValueTask<Player> CreatePlayerWithTempMixItemAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        var tempItem = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 },
            Durability = 1,
        };
        Assert.That(player.TemporaryStorage, Is.Not.Null);
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, tempItem).ConfigureAwait(false), Is.True);
        Assert.That(player.IsEveryItemStored, Is.False);
        return player;
    }

    [Test]
    public async Task ItemStackUnlock_RefusedWithStandardMessage_WhenMixItemStillInWindowAsync()
    {
        var player = await CreatePlayerWithTempMixItemAsync().ConfigureAwait(false);
        var plugIn = new ItemStackPlugIn();
        plugIn.Configuration = new ItemStackConfiguration
        {
            Enabled = true,
            Kinds = [new ItemStackKind { Key = "bless", Free = false, UnlockPrice = 100 }],
        };

        var (ok, message) = await plugIn.UnlockAsync(player, "bless").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(message, Is.EqualTo("Put the items from the other window back into your bag first."));
        });
    }

    [Test]
    public async Task MultiVaultSwitch_RefusedWithStandardMessage_WhenMixItemStillInWindowAsync()
    {
        var player = await CreatePlayerWithTempMixItemAsync().ConfigureAwait(false);
        var plugIn = new MultiVaultPlugIn();
        plugIn.Configuration = new MultiVaultConfiguration
        {
            Enabled = true,
            FreeVaults = 2,
            MaxVaultsPerAccount = 5,
        };

        var (ok, message) = await plugIn.SwitchVaultAsync(player, 2).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(message, Is.EqualTo("Put the items from the other window back into your bag first."));
        });
    }
}
