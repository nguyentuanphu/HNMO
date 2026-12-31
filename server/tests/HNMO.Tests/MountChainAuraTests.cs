// <copyright file="MountChainAuraTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using GameMap = HNMO.GameLogic.GameMap;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using MonsterSpawnArea = HNMO.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>
/// The Mount Chain collection aura (magic effect 242): PvE defence only (never PvP), one aura per player,
/// no aura and no actions in the Arena. NUnit with the Season 6 data is process evidence, not Season 9 gameplay.
/// </summary>
[TestFixture]
public class MountChainAuraTests
{
    private GameConfiguration _configuration = null!;
    private string _tempDir = string.Empty;

    /// <summary>Creates the Season 6 data once.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }

    /// <summary>A temp folder per test.</summary>
    [SetUp]
    public void CreateTemp()
    {
        MountChainPlugIn.ArenaOverride = null;
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-mc-aura-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up.</summary>
    [TearDown]
    public void DeleteTemp()
    {
        MountChainPlugIn.ArenaOverride = null;
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>The bonus is on the PvM defence only: PvP defence and the final defence stay as they were.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DefenceBonusGoesToPvmOnlyAsync()
    {
        var (plugIn, player, _) = await this.CreateAsync("pvm").ConfigureAwait(false);
        var pvm = player.Attributes![Stats.DefensePvm];
        var pvp = player.Attributes[Stats.DefensePvp];
        var final = player.Attributes[Stats.DefenseFinal];

        plugIn.GetEngine().CompleteCraft("pvm", plugIn.Configuration!.Tiers[0], DateTime.UtcNow);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Attributes[Stats.DefensePvm], Is.EqualTo(pvm + 5));
            Assert.That(player.Attributes[Stats.DefensePvp], Is.EqualTo(pvp));
            Assert.That(player.Attributes[Stats.DefenseFinal], Is.EqualTo(final));
        });
    }

    /// <summary>A monster's hit loses exactly the defence delta; a player's hit is not changed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MonsterHitDropsByTheDefenceDeltaAndPlayerHitIsUnchangedAsync()
    {
        var (plugIn, player, gameContext) = await this.CreateAsync("hit").ConfigureAwait(false);
        var monster = CreateMonster(gameContext, this._configuration);
        var pvpAttacker = await this.CreatePlayerAsync(gameContext, "other").ConfigureAwait(false);

        var monsterBefore = await HitAsync(monster, player).ConfigureAwait(false);
        var pvpBefore = await HitAsync(pvpAttacker, player).ConfigureAwait(false);

        plugIn.GetEngine().CompleteCraft("hit", plugIn.Configuration!.Tiers[1], DateTime.UtcNow);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(await HitAsync(monster, player).ConfigureAwait(false), Is.EqualTo(monsterBefore - 12));
            Assert.That(await HitAsync(pvpAttacker, player).ConfigureAwait(false), Is.EqualTo(pvpBefore));
        });
    }

    /// <summary>Switching all five tiers and entering the world again keeps exactly one aura, and marriage 241 stays.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SwitchingTiersKeepsOneAuraAndOtherBuffsAsync()
    {
        var (plugIn, player, _) = await this.CreateAsync("life").ConfigureAwait(false);
        var engine = plugIn.GetEngine();
        var tiers = plugIn.Configuration!.Tiers;
        var baseExp = player.Attributes![Stats.BonusExperienceRate];
        var baseZen = player.Attributes[Stats.MoneyAmountRate];

        var marriage = new MagicEffect(TimeSpan.FromMinutes(5), new MagicEffectDefinition { Number = 241, Name = "marriage", SubType = 241 }, new MagicEffect.ElementWithTarget(new ConstantElement(1), Stats.DefenseFinal));
        await player.MagicEffectList.AddEffectAsync(marriage).ConfigureAwait(false);
        var baseline = player.Attributes![Stats.DefensePvm];

        foreach (var tier in tiers)
        {
            engine.CompleteCraft("life", tier, DateTime.UtcNow);
            await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
            await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(player.MagicEffectList.GetActiveEffectsSnapshot().Count(e => e.Definition.Number == MountChainPlugIn.BuffEffectNumber), Is.EqualTo(1));
                Assert.That(player.Attributes[Stats.DefensePvm], Is.EqualTo(baseline + tier.PveDefenseBonus));
                Assert.That(player.MagicEffectList.ContainsEffect(241), Is.True);
            });
        }

        // Switch down to the first tier through Activate: still one aura.
        Assert.That(engine.ActivateTier("life", tiers[0].Id), Is.EqualTo(MountActionResult.Ok));
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.DefensePvm], Is.EqualTo(baseline + tiers[0].PveDefenseBonus));

        // Remove the aura: everything is back to the baseline; marriage stays.
        var aura = player.MagicEffectList.GetActiveEffectsSnapshot().Single(e => e.Definition.Number == MountChainPlugIn.BuffEffectNumber);
        await aura.DisposeAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Attributes[Stats.DefensePvm], Is.EqualTo(baseline));
            Assert.That(player.Attributes[Stats.BonusExperienceRate], Is.EqualTo(baseExp));
            Assert.That(player.Attributes[Stats.MoneyAmountRate], Is.EqualTo(baseZen));
            Assert.That(player.MagicEffectList.ContainsEffect(241), Is.True);
            Assert.That(player.MagicEffectList.ContainsEffect(MountChainPlugIn.BuffEffectNumber), Is.False);
        });
    }

    /// <summary>A reconnect (a new player of the same account) gets exactly one aura of the stored tier; the bag does not matter.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ReconnectRebuildsExactlyOneAuraByTheStoredTierAsync()
    {
        var (plugIn, first, gameContext) = await this.CreateAsync("again").ConfigureAwait(false);
        plugIn.GetEngine().CompleteCraft("again", plugIn.Configuration!.Tiers[2], DateTime.UtcNow);
        await plugIn.PlayerStateChangedAsync(first, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        var second = await this.CreatePlayerAsync(gameContext, "again").ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(second, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(second.MagicEffectList.GetActiveEffectsSnapshot().Count(e => e.Definition.Number == MountChainPlugIn.BuffEffectNumber), Is.EqualTo(1));
            Assert.That(plugIn.GetEngine().GetActiveTier("again")?.Id, Is.EqualTo(plugIn.Configuration.Tiers[2].Id));
            Assert.That(second.Attributes![Stats.DefensePvm] - first.Attributes![Stats.DefensePvm], Is.Zero);
        });
    }

    /// <summary>In the Arena nothing applies: no aura on entering, the engine is off, crafting and activation are refused.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ArenaHasNoAuraAndRefusesActionsAsync()
    {
        var (plugIn, player, _) = await this.CreateAsync("arena").ConfigureAwait(false);
        plugIn.GetEngine().AwardShards("arena", 50);
        plugIn.GetEngine().CompleteCraft("arena", plugIn.Configuration!.Tiers[0], DateTime.UtcNow);

        MountChainPlugIn.ArenaOverride = true;
        var defence = player.Attributes![Stats.DefensePvm];
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.MagicEffectList.ContainsEffect(MountChainPlugIn.BuffEffectNumber), Is.False);
            Assert.That(player.Attributes[Stats.DefensePvm], Is.EqualTo(defence));
            Assert.That(plugIn.GetEngine().Enabled, Is.False);
            Assert.That(plugIn.GetEngine().GetActiveTier("arena"), Is.Null);
            Assert.That(plugIn.GetEngine().PlanCraft("arena", "dinorant", [], 100_000_000, out _), Is.EqualTo(MountActionResult.Disabled));
        });

        var shardsBefore = plugIn.GetEngine().Store.Read(d => d.Accounts["arena"].Shards);
        await plugIn.CraftTierAsync(player, "dinorant").ConfigureAwait(false);
        await plugIn.ActivateTierAsync(player, "horn-uniria").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(plugIn.GetEngine().Store.Read(d => d.Accounts["arena"].Shards), Is.EqualTo(shardsBefore));
            Assert.That(player.MagicEffectList.ContainsEffect(MountChainPlugIn.BuffEffectNumber), Is.False);
        });

        // Back in a normal program the same account still has its tier and gets the aura.
        MountChainPlugIn.ArenaOverride = false;
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.MagicEffectList.ContainsEffect(MountChainPlugIn.BuffEffectNumber), Is.True);
    }

    /// <summary>
    /// K3: shards from salvaging a bound mount make the mount crafted with them bound; once the shards are spent, a
    /// mount crafted from free shards is free. Free shards make a free mount.
    /// </summary>
    /// <param name="bound">Whether the salvaged mount is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ShardsFromABoundMountMakeABoundMountAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var login = bound ? "salvage-bound" : "salvage-free";
            var (plugIn, player, _) = await this.CreateAsync(login).ConfigureAwait(false);
            player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
            player.TryAddMoney(100_000_000);
            var uniria = await AddMountAsync(player, 2, bound).ConfigureAwait(false);

            await plugIn.SalvageDuplicateAsync(player, "horn-uniria").ConfigureAwait(false);
            Assert.That(player.Inventory!.Items, Does.Not.Contain(uniria));
            plugIn.GetEngine().AwardShards(login, 1);
            await plugIn.CraftTierAsync(player, "horn-uniria").ConfigureAwait(false);

            var made = player.Inventory.Items.Single(i => i.Definition is { Group: 13, Number: 2 });
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(made.Serial), Is.EqualTo(bound));

            // All shards are spent: new, free shards make a free mount.
            await player.Inventory.RemoveItemAsync(made).ConfigureAwait(false);
            plugIn.GetEngine().AwardShards(login, 3);
            await plugIn.CraftTierAsync(player, "horn-uniria").ConfigureAwait(false);
            var next = player.Inventory.Items.Single(i => i.Definition is { Group: 13, Number: 2 });
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(next.Serial), Is.False);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 (owner decision 12 Dec 2026, only the bound part is bound): bound and free shards are kept apart and bound
    /// shards are spent first. A craft that spends some bound shards is bound; the next craft, paid with free shards
    /// only, is free although shards were left all along.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OnlyACraftSpendingBoundShardsBindsAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            const string login = "salvage-mixed";
            var (plugIn, player, _) = await this.CreateAsync(login).ConfigureAwait(false);
            player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
            player.TryAddMoney(100_000_000);
            await AddMountAsync(player, 2, bound: true).ConfigureAwait(false);
            await plugIn.SalvageDuplicateAsync(player, "horn-uniria").ConfigureAwait(false);
            var boundShards = plugIn.GetEngine().Store.Read(d => d.Accounts[login].BoundShards);
            Assert.That(boundShards, Is.GreaterThan(0));
            plugIn.GetEngine().AwardShards(login, 6);

            await plugIn.CraftTierAsync(player, "horn-uniria").ConfigureAwait(false);
            var first = player.Inventory!.Items.Single(i => i.Definition is { Group: 13, Number: 2 });
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(first.Serial), Is.True);
            Assert.That(plugIn.GetEngine().Store.Read(d => d.Accounts[login].BoundShards), Is.Zero);
            Assert.That(plugIn.GetEngine().Store.Read(d => d.Accounts[login].Shards), Is.GreaterThan(0), "free shards are left");

            await player.Inventory.RemoveItemAsync(first).ConfigureAwait(false);
            await plugIn.CraftTierAsync(player, "horn-uniria").ConfigureAwait(false);
            var second = player.Inventory.Items.Single(i => i.Definition is { Group: 13, Number: 2 });
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(second.Serial), Is.False);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3: the craft decides by the bound shards it really spent (CompleteCraft's count), and bound shards whose marker
    /// was lost still make a bound mount. Before, a lost marker let bound shards make a free mount.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BoundShardsWithoutAMarkerStillMakeABoundMountAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            const string login = "salvage-nomarker";
            var (plugIn, player, _) = await this.CreateAsync(login).ConfigureAwait(false);
            player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
            player.TryAddMoney(100_000_000);
            await AddMountAsync(player, 2, bound: true).ConfigureAwait(false);
            await plugIn.SalvageDuplicateAsync(player, "horn-uniria").ConfigureAwait(false);
            Assert.That(plugIn.GetEngine().Store.Read(d => d.Accounts[login].BoundShards), Is.GreaterThan(0));
            HNMO.Interfaces.GiftItemRegistry.ResetForTests(); // the marker is lost
            plugIn.GetEngine().AwardShards(login, 6);

            await plugIn.CraftTierAsync(player, "horn-uniria").ConfigureAwait(false);

            var made = player.Inventory!.Items.Single(i => i.Definition is { Group: 13, Number: 2 });
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(made.Serial), Is.True);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>K3: a bound previous-tier mount that goes into a craft makes the new mount bound.</summary>
    /// <param name="bound">Whether the previous mount is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABoundPreviousMountMakesABoundMountAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var login = bound ? "craft-bound" : "craft-free";
            var (plugIn, player, _) = await this.CreateAsync(login).ConfigureAwait(false);
            player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
            player.TryAddMoney(100_000_000);
            await AddMountAsync(player, 2, bound).ConfigureAwait(false);
            plugIn.GetEngine().AwardShards(login, 6);

            await plugIn.CraftTierAsync(player, "dinorant").ConfigureAwait(false);

            var made = player.Inventory!.Items.Single(i => i.Definition is { Group: 13, Number: 3 });
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(made.Serial), Is.EqualTo(bound));
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>Craft and salvage do nothing while the bag has a backup (an open trade or crafting dialog).</summary>
    /// <param name="craft">Whether it's the craft, otherwise the salvage.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task NothingHappensWhileTheBagHasABackupAsync(bool craft)
    {
        var (plugIn, player, mount, login) = await this.CreateWithMountAsync(craft).ConfigureAwait(false);
        var (shards, money) = (ShardsOf(plugIn, login), player.Money);

        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        await RunAsync(plugIn, player, craft).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory.Items, Is.EquivalentTo(new[] { mount }));
            Assert.That(ShardsOf(plugIn, login), Is.EqualTo(shards));
            Assert.That(player.Money, Is.EqualTo(money));
        });

        player.BackupInventory = null;
        await RunAsync(plugIn, player, craft).ConfigureAwait(false);
        Assert.That(player.Inventory.Items, Does.Not.Contain(mount), "it works when the dialog is closed");
    }

    /// <summary>
    /// The whole way of a player's message: the group handler doesn't pass it on while the bag has a backup, and the same
    /// message is handled when the dialog is closed.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheMessageIsHandledOnlyWithoutABackupAsync()
    {
        var (plugIn, player, mount, _) = await this.CreateWithMountAsync(craft: false).ConfigureAwait(false);
        var manager = player.GameContext.PlugInManager;
        manager.RegisterPlugInAtPlugInPoint<GameLogic.PlugIns.IPlayerStateChangedPlugIn>(plugIn);
        manager.RegisterPlugIn<ISubPacketHandlerPlugIn, HnmoMountChainCommandHandlerPlugIn>();
        var version = new Mock<HNMO.GameServer.IClientVersionProvider>();
        version.SetupGet(v => v.ClientVersion).Returns(new ClientVersion(106, 3, ClientLanguage.English));
        using var group = new ChatCommandGroupHandlerPlugIn(version.Object, manager, NullLoggerFactory.Instance);
        group.Initialize();
        const string Tier = "horn-uniria";
        Memory<byte> message = new HnmoMountChainCommand(new byte[5 + Tier.Length + 1]) { Action = 3, Id = Tier };

        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        await group.HandlePacketAsync(player, message).ConfigureAwait(false);
        Assert.That(player.Inventory.Items, Does.Contain(mount));

        player.BackupInventory = null;
        await group.HandlePacketAsync(player, message).ConfigureAwait(false);
        Assert.That(player.Inventory.Items, Does.Not.Contain(mount));
    }

    /// <summary>When the bag can't be written, mounts, Zen and shards are as before, and nothing stays open.</summary>
    /// <param name="craft">Whether it's the craft, otherwise the salvage.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ARefusedWriteChangesNothingAsync(bool craft)
    {
        var (plugIn, player, mount, login) = await this.CreateWithMountAsync(craft).ConfigureAwait(false);
        var (shards, money, slot) = (ShardsOf(plugIn, login), player.Money, mount.ItemSlot);
        plugIn.CommitHook = (_, _) => ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Refused);

        await RunAsync(plugIn, player, craft).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory!.GetItem(slot), Is.SameAs(mount));
            Assert.That(player.Inventory.Items.Count(), Is.EqualTo(1));
            Assert.That(ShardsOf(plugIn, login), Is.EqualTo(shards));
            Assert.That(player.Money, Is.EqualTo(money));
            Assert.That(plugIn.GetEngine().GetPendingOperation(login), Is.Null);
        });
    }

    /// <summary>
    /// A stop right around the write: the shards aren't changed before the bag is written, and the next login makes the
    /// change once if the database has the receipt, and never if it doesn't.
    /// </summary>
    /// <param name="craft">Whether it's the craft, otherwise the salvage.</param>
    /// <param name="written">Whether the bag was written before the stop.</param>
    /// <returns>A task.</returns>
    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public async Task AfterAStopTheReceiptDecidesAboutTheShardsAsync(bool craft, bool written)
    {
        var (plugIn, player, _, login) = await this.CreateWithMountAsync(craft).ConfigureAwait(false);
        var shards = ShardsOf(plugIn, login);
        var log = Path.Combine(this._tempDir, "activity.json");
        if (ActivityLogPlugIn.Get(player.GameContext) is not { } activity)
        {
            activity = new ActivityLogPlugIn();
            player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(activity);
        }

        activity.Configuration = new ActivityLogConfiguration { Enabled = true, FileName = log };
        plugIn.CommitHook = async (p, request) =>
        {
            if (written)
            {
                await AssetOperationCommitter.CommitAsync(p, request).ConfigureAwait(false);
            }

            return null;
        };

        await RunAsync(plugIn, player, craft).ConfigureAwait(false);
        Assert.That(ShardsOf(plugIn, login), Is.EqualTo(shards), "no shards move before the answer is known");
        Assert.That(plugIn.GetEngine().GetPendingOperation(login), Is.Not.Null);

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        var tiers = plugIn.Configuration!.Tiers;
        var change = craft ? -tiers.Single(t => t.Id == "dinorant").ShardsRequired : tiers.Single(t => t.Id == "horn-uniria").ShardsOnSalvage;
        Assert.Multiple(() =>
        {
            Assert.That(plugIn.GetEngine().GetPendingOperation(login), Is.Null);
            Assert.That(ShardsOf(plugIn, login), Is.EqualTo(shards + (written ? change : 0)));
            Assert.That(player.Inventory!.Items.Count(i => i.Definition is { Group: 13, Number: 3 }), Is.EqualTo(craft && written ? 1 : 0));
            Assert.That(
                ActivityLogStore.Open(log).Query().Where(row => row.Kind == ActivityKind.MountShards).Select(row => row.ItemSummary),
                Is.EqualTo(written ? new[] { $"{change:+0;-0} Mount Shards" } : Array.Empty<string>()),
                "the activity log has the change once, and only when it was made");
        });
    }

    private static int ShardsOf(MountChainPlugIn plugIn, string login) =>
        plugIn.GetEngine().Store.Read(d => d.Accounts.TryGetValue(login, out var account) ? account.Shards : 0);

    private static ValueTask RunAsync(MountChainPlugIn plugIn, Player player, bool craft) =>
        craft ? plugIn.CraftTierAsync(player, "dinorant") : plugIn.SalvageDuplicateAsync(player, "horn-uniria");

    // A player with one mount of the first tier, and enough shards and Zen to craft the second one.
    private async Task<(MountChainPlugIn PlugIn, Player Player, HNMO.DataModel.Entities.Item Mount, string Login)> CreateWithMountAsync(bool craft)
    {
        var login = craft ? "bag-craft" : "bag-salvage";
        var (plugIn, player, _) = await this.CreateAsync(login).ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.TryAddMoney(100_000_000);
        plugIn.GetEngine().AwardShards(login, 50);
        return (plugIn, player, await AddMountAsync(player, 2, bound: false).ConfigureAwait(false), login);
    }

    private static async Task<HNMO.DataModel.Entities.Item> AddMountAsync(Player player, short number, bool bound)
    {
        var item = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        item.Definition = player.GameContext.Configuration.Items.First(d => d.Group == 13 && d.Number == number);
        item.Durability = 255;
        var slot = player.Inventory!.CheckInvSpace(item)!.Value;
        Assert.That(await player.Inventory.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        if (bound)
        {
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow));
        }

        return item;
    }

    private static Monster CreateMonster(IGameContext gameContext, GameConfiguration configuration)
    {
        var map = new GameMap(configuration.Maps.First(), TimeSpan.FromMinutes(1), 8);
        var definition = new MonsterDefinition { Id = Guid.NewGuid(), Number = 2, ObjectKind = NpcObjectKind.Monster };
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1_000_000 });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MinimumPhysBaseDmg, Value = 1000 });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumPhysBaseDmg, Value = 1000 });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.AttackRatePvm, Value = 100_000 });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.DefenseBase, Value = 0 });
        var area = new MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
        var monster = new Monster(area, definition, map, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();
        monster.Attributes[Stats.CurrentHealth] = 1_000_000;
        return monster;
    }

    // Total damage of the first hit which lands (a miss is tried again).
    private static async Task<long> HitAsync(IAttacker attacker, IAttackable defender)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var hit = await attacker.CalculateDamageAsync(defender, null, false).ConfigureAwait(false);
            if (hit.HealthDamage + hit.ShieldDamage > 0)
            {
                return hit.HealthDamage + hit.ShieldDamage;
            }
        }

        Assert.Fail("No hit landed in 200 tries.");
        return 0;
    }

    private async Task<(MountChainPlugIn PlugIn, Player Player, GameContext GameContext)> CreateAsync(string login)
    {
        var provider = new InMemoryPersistenceContextProvider();
        var mapInit = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._configuration, provider, mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var config = new MountChainConfiguration { FileName = Path.Combine(this._tempDir, "state.json") };
        var plugIn = new MountChainPlugIn { Configuration = config };
        var player = await this.CreatePlayerAsync(gameContext, login).ConfigureAwait(false);
        return (plugIn, player, gameContext);
    }

    private async Task<Player> CreatePlayerAsync(GameContext gameContext, string login)
    {
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        var player = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);

        // The client confirms the map: only now the player is in the world and alive, as every command here needs it.
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        player.Account!.LoginName = login;
        player.Attributes![Stats.Level] = 100;
        player.Attributes[Stats.MaximumShield] = 0;
        player.Attributes[Stats.CriticalDamageChance] = 0;
        player.Attributes[Stats.ExcellentDamageChance] = 0;
        player.Attributes[Stats.DefenseIgnoreChance] = 0;
        player.Attributes[Stats.DefenseRatePvp] = 0;
        player.Attributes[Stats.DefenseRatePvm] = 0;
        player.Attributes.AddElement(new ConstantElement(100_000), Stats.AttackRatePvp);
        player.Attributes.AddElement(new ConstantElement(100_000), Stats.AttackRatePvm);
        if (player.Attributes[Stats.DefenseDecrement] <= 0)
        {
            player.Attributes.AddElement(new ConstantElement(1), Stats.DefenseDecrement);
        }

        player.Attributes.AddElement(new ConstantElement(1000), Stats.MinimumPhysBaseDmg);
        player.Attributes.AddElement(new ConstantElement(1000), Stats.MaximumPhysBaseDmg);
        return player;
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
