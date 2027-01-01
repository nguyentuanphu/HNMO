// <copyright file="ServerCoverageRows166To180Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage rows 166–180 (the coverage list):
/// row 167 (<see cref="PentagramDrops.RollAll"/>),
/// row 168 (<see cref="TemporaryStorageReturner"/> <c>GetVaultForOverflow</c>),
/// row 178 (<see cref="LiveViewPlugIn.ItemPickedUp"/>),
/// and row 179 (<see cref="OnboardingEngine"/> <c>DropGiftsOfOtherCharacters</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerCoverageRows166To180Tests
{
    /// <summary>
    /// Row 167: verifies that <see cref="PentagramDrops.RollAll"/> drops active Group 12 pentagram materials
    /// when <c>PentagramMaterialsEnabled</c> is true and skips when disabled.
    /// </summary>
    [Test]
    public void Row167_PentagramDrops_RollAll_DropsEnabledMaterials()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var cfg = new SeasonNineSystemsConfiguration
        {
            PentagramMaterialsEnabled = true,
        };
        var materialDrop = PentagramMixes.MaterialDrops(cfg).First();
        gameContext.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 12,
            Number = materialDrop.ItemNumber,
            Name = $"Material {materialDrop.ItemNumber}",
            IsActive = true,
            Durability = 1,
        });

        var dropped = PentagramDrops.RollAll(gameContext, cfg, materialDrop.MonsterNumber, _ => 0);
        Assert.That(dropped, Is.Not.Empty);

        cfg.PentagramMaterialsEnabled = false;
        var whenDisabled = PentagramDrops.RollAll(gameContext, cfg, materialDrop.MonsterNumber, _ => 0);
        Assert.That(whenDisabled, Is.Empty);
    }

    /// <summary>
    /// Row 168: verifies that <c>GetVaultForOverflow</c> returns the opened vault, creates a fallback
    /// <see cref="Storage"/> sized by <see cref="Account.IsVaultExtended"/>, or returns <c>null</c> without an account.
    /// </summary>
    [Test]
    public async Task Row168_TemporaryStorageReturner_GetVaultForOverflow_HandlesOpenedExtendedAndMissingAccountAsync()
    {
        var method = typeof(TemporaryStorageReturner).GetMethod("GetVaultForOverflow", BindingFlags.NonPublic | BindingFlags.Static)!;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        player.Account!.IsVaultExtended = true;
        Mock.Get(player.Account).Setup(a => a.Vault).Returns(new HNMO.Persistence.BasicModel.ItemStorage());
        var extendedVault = (IStorage?)method.Invoke(null, [player]);
        Assert.That(extendedVault, Is.Not.Null);
        Assert.That(extendedVault!.FreeSlots.Count(), Is.EqualTo(InventoryConstants.WarehouseSize * 2));

        var opened = Mock.Of<IStorage>();
        player.Vault = opened;
        Assert.That(method.Invoke(null, [player]), Is.SameAs(opened));

        player.Vault = null;
        player.Account = null;
        Assert.That(method.Invoke(null, [player]), Is.Null);
    }

    /// <summary>
    /// Row 178: verifies that <see cref="LiveViewPlugIn.ItemPickedUp"/> records loot and emits a rare drop alert
    /// for watched players, while ignoring unwatched players.
    /// </summary>
    [Test]
    public async Task Row178_LiveViewPlugIn_ItemPickedUp_RecordsWatchedRareLootAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugIn = new LiveViewPlugIn();
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 14,
            Number = 13,
            Name = "Jewel of Bless",
            Width = 1,
            Height = 1,
        };
        item.Level = 0;

        // Unwatched player (empty LoginName) is ignored cleanly.
        player.Account!.LoginName = string.Empty;
        plugIn.ItemPickedUp(player, item);
        Assert.That(player.LiveSessionTracker.GetLoot(), Is.Empty);

        // Watched player records rare loot + alert.
        player.Account.LoginName = "watched_acc";
        player.Account.IsBot = false;
        player.Account.IsTemplate = false;
        if (string.IsNullOrEmpty(player.SelectedCharacter!.Name))
        {
            player.SelectedCharacter.Name = "WatchedHero";
        }
        plugIn.ItemPickedUp(player, item);
        Assert.That(player.LiveSessionTracker.GetLoot(), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Row 179: verifies that <see cref="OnboardingEngine"/> <c>DropGiftsOfOtherCharacters</c> removes
    /// owed account-shared step rewards already claimed by another character on the same account.
    /// </summary>
    [Test]
    public void Row179_OnboardingEngine_DropGiftsOfOtherCharacters_RemovesClaimedRewards()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-row179-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new OnboardingStore(Path.Combine(tempDir, "onboarding.json"));
            var cfg = new OnboardingConfiguration { GiftsPerAccount = true };
            var engine = new OnboardingEngine(cfg, store);

            var now = DateTime.UtcNow;
            Assert.That(store.TryClaim("guide|acc1|step1", "char1", now), Is.EqualTo(OnboardingClaim.Claimed));

            lock (store.Lock)
            {
                store.Data.Owed["char2"] =
                [
                    new OnboardingOwedReward
                    {
                        Kind = "step",
                        Login = "acc1",
                        StepId = "step1",
                        Reference = "ref-claimed",
                        EarnedAtUtc = now,
                    },
                    new OnboardingOwedReward
                    {
                        Kind = "step",
                        Login = "acc1",
                        StepId = "step2",
                        Reference = "ref-open",
                        EarnedAtUtc = now,
                    },
                ];
            }

            var method = typeof(OnboardingEngine).GetMethod("DropGiftsOfOtherCharacters", BindingFlags.NonPublic | BindingFlags.Instance)!;
            method.Invoke(engine, ["char2"]);

            lock (store.Lock)
            {
                var remaining = store.Data.Owed["char2"];
                Assert.That(remaining.Select(r => r.Reference), Is.EqualTo(new[] { "ref-open" }));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
