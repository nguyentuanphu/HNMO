// <copyright file="Batch54FollowUpATests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic regression tests for Batch #54 Group 1 Follow-Up Track F1A (Points 3, 6, and 7).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54FollowUpATests
{
    private ISharedAccountStore? _previousStore;

    /// <summary>Captures shared registries before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousStore = SharedAccountStore.Current;
        SharedCoinRecoveryStatus.ResetForTests();
    }

    /// <summary>Restores shared registries after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousStore;
        SharedCoinRecoveryStatus.ResetForTests();
    }

    /// <summary>
    /// Point 3: Replacing a player's account without a load-time baseline refuses pair save instead of adopting the new
    /// balance as the baseline, and sends localized EN/VI <see cref="PlayerMessage.SharedCoinsMustSyncBeforeTrade"/> to both players.
    /// </summary>
    /// <param name="language">The viewer language code (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task Point3_MissingBaselineRefusesPairSaveAndSendsLocalizedMessageAsync(string language)
    {
        var pairCommits = 0;
        var world = new PlayerWorld();
        world.PersistenceContextProvider = PairHookProvider.Create(() =>
        {
            pairCommits++;
            return true;
        });

        var store = new InMemorySharedAccountStore();
        SharedAccountStore.Current = store;

        var (first, views1) = await world.EnterAsync(CreateNamedCharacter(world, "BaseOne")).ConfigureAwait(false);
        var (second, views2) = await world.EnterAsync(CreateNamedCharacter(world, "BaseTwo")).ConfigureAwait(false);
        await using var d1 = first.ConfigureAwait(false);
        await using var d2 = second.ConfigureAwait(false);

        first.Account!.LoginName = "base1";
        first.Account.LanguageIsoCode = language;
        first.Account = first.Account;
        second.Account!.LoginName = "base2";
        second.Account.LanguageIsoCode = language;
        second.Account = second.Account;
        SharedCoinCoordinator.SetBaseline(second.Account, CoinBalances.Of(second.Account));

        // Swap in a new account instance for player 1 after Load() with a different balance -> missing load baseline must refuse.
        first.Account = new Model.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "base1_new",
            LanguageIsoCode = language,
            WCoinC = 500,
        };

        views1.TakeLog();
        views2.TakeLog();
        var result = await new TradeSaver().SaveAsync(first, second, [], []).ConfigureAwait(false);

        var expectedFragment = language == "vi" ? "xu dùng chung" : "shared coins";
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(TradeSaveResult.NotSaved));
            Assert.That(pairCommits, Is.Zero);
            Assert.That(views1.TakeLog().Any(x => x.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase)), Is.True);
            Assert.That(views2.TakeLog().Any(x => x.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase)), Is.False);
        });
    }

    /// <summary>
    /// Point 6: Warping away via <see cref="TeleportNpcPlugIn"/> holds the single persistence turn across clearing the
    /// dialog and returning temporary items, and sends the client NPC-dialog-closed notice explicitly.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point6_TeleportClosesClientDialogAndReturnsItemsUnderSingleTurnAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.Maps.Add(world.SecondMap.Definition);
        var (player, views) = await world.EnterAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Durability = 1, Width = 1, Height = 1 };
        var item = new Model.Item { Id = Guid.NewGuid(), ItemSlot = 12, Durability = 1, Definition = def };
        Assert.That(await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false), Is.True);

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 368, NpcWindow = NpcWindow.ElphisRefinery };
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef }, npcDef, world.FirstMap)
        {
            Position = player.Position,
        };
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        views.TakeLog();
        var plugIn = new TeleportNpcPlugIn
        {
            Configuration = new TeleportNpcConfiguration
            {
                CloseAfterWarp = true,
                Destinations =
                [
                    new TeleportDestinationConfiguration
                    {
                        Id = "go2",
                        Enabled = true,
                        MapNumber = (ushort)world.SecondMap.Definition.Number,
                        TargetX = 100,
                        TargetY = 100,
                        MinLevel = 0,
                        NameEn = "Second Map",
                        NameVi = "Bản đồ 2",
                    },
                ],
            },
        };

        var (ok, _) = await plugIn.WarpAsync(player, "go2").ConfigureAwait(false);
        var log = views.TakeLog();

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(player.Inventory.GetItem(12), Is.SameAs(item));
            Assert.That(log, Has.Some.EqualTo("closed 368"));
        });
    }

    /// <summary>
    /// Point 7: <see cref="SharedCoinRecoveryStatus"/> records waiting prepared transactions from other seasons and builds
    /// localized English and Vietnamese warning messages for the host admin panel.
    /// </summary>
    [Test]
    public void Point7_SharedCoinRecoveryStatusReportsOtherRealmTransactionsInEnAndVi()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SharedCoinRecoveryStatus.WaitingFromOtherRealmsCount, Is.Zero);
            Assert.That(SharedCoinRecoveryStatus.BuildOtherRealmWarning(), Is.Null);
        });

        SharedCoinRecoveryStatus.Record(
            "s9",
            new SharedCoinRecoveryReport(
                LockAcquired: true,
                FoundCount: 1,
                CommittedCount: 1,
                RolledBackCount: 0,
                SkippedActiveCount: 0,
                IndeterminateCount: 0,
                OtherRealmFoundCount: 3),
            new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc));

        var warning = SharedCoinRecoveryStatus.BuildOtherRealmWarning();
        var snapshots = SharedCoinRecoveryStatus.GetSnapshots();

        Assert.Multiple(() =>
        {
            Assert.That(SharedCoinRecoveryStatus.WaitingFromOtherRealmsCount, Is.EqualTo(3));
            Assert.That(snapshots, Has.Count.EqualTo(1));
            Assert.That(snapshots[0].RealmId, Is.EqualTo("s9"));
            Assert.That(warning, Is.Not.Null);
            Assert.That(warning!.Value.TextEn, Does.Contain("3").And.Contain("another season"));
            Assert.That(warning.Value.TextVi, Does.Contain("3").And.Contain("mùa khác"));
        });
    }

    private static Character CreateNamedCharacter(PlayerWorld world, string name)
    {
        var character = world.Character();
        character.Name = name;
        return character;
    }

    private class PairHookProvider : DispatchProxy
    {
        private InMemoryPersistenceContextProvider _inner = null!;
        private Func<bool> _onPairSave = null!;

        public static IPersistenceContextProvider Create(Func<bool> onPairSave)
        {
            var proxy = Create<IPersistenceContextProvider, PairHookProvider>();
            var instance = (PairHookProvider)(object)proxy;
            instance._inner = new InMemoryPersistenceContextProvider();
            instance._onPairSave = onPairSave;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
            {
                var innerCtx = (IPlayerContext)targetMethod.Invoke(this._inner, args)!;
                return PairHookContext.Wrap(innerCtx, this._onPairSave);
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }

    private class PairHookContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Func<bool> _onPairSave = null!;

        public static IPlayerContext Wrap(IPlayerContext inner, Func<bool> onPairSave)
        {
            var proxy = Create<IPlayerContext, PairHookContext>();
            var instance = (PairHookContext)(object)proxy;
            instance._inner = inner;
            instance._onPairSave = onPairSave;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPlayerContext.SavePairAtomicallyAsync))
            {
                return new ValueTask<bool>(this._onPairSave());
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
