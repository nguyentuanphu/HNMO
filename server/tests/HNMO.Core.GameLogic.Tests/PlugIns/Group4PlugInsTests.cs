// <copyright file="Group4PlugInsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GameLogic.Tests.PlugIns;

using System.ComponentModel;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests for Group 4 plug-ins: <see cref="AntiCheatPlugIn"/> and <see cref="AccountSafetyPlugIn"/>.</summary>
[TestFixture]
internal sealed class Group4PlugInsTests : GameContextTestBase
{
    [Test]
    public async Task AntiCheat_EvaluatesLimitsCancelsFastAttacksAndNeverDisconnectsOnStrikesAsync()
    {
        var (ipEx, pcEx, ipCnt, _) = LoginLimitsStore.Evaluate(
            [("::ffff:10.0.0.1", "PC1"), ("10.0.0.1", "PC1"), ("10.0.0.1", "PC2")],
            "10.0.0.1",
            "PC1",
            maxPerIp: 2,
            exemptLoopback: true);
        Assert.That(ipEx, Is.True);
        Assert.That(pcEx, Is.False);
        Assert.That(ipCnt, Is.EqualTo(3));

        var store = new InMemoryStore();
        var antiCheat = new AntiCheatPlugIn
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = "mem",
                BaseMinAttackIntervalMs = 420,
                LatencyToleranceFactor = 0.7,
                StrikesBeforeDisconnect = 3,
            },
            StateStore = store,
        };

        Assert.That(typeof(AntiCheatPlugIn).GUID, Is.EqualTo(Guid.Parse("7A18C4E9-5D3B-4B8F-9C21-38D6B9E10F44")));

        var player = new Player(this.Game, new PlayerViews());
        await this.EnterAsync(player, "FastHero").ConfigureAwait(false);

        for (var i = 0; i < 4; i++)
        {
            var args = new CancelEventArgs();
            await antiCheat.AttackCheatCheckAsync(player, null, args).ConfigureAwait(false);
            if (i > 0)
            {
                Assert.That(args.Cancel, Is.True);
            }

            this.World.Clock.Advance(50);
        }

        // LoggedOnly, player remains connected.
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        var audits = AntiCheatAuditStore.ReadAll(store, "mem");
        Assert.That(audits.Any(a => a.Kind == "AttackFrequency" && a.ActionTaken == "LoggedOnly"), Is.True);

        antiCheat.RecordSafeZoneAttempt(player, null);
        Assert.That(AntiCheatAuditStore.ReadAll(store, "mem").Any(a => a.Kind == "SafeZoneAttack"), Is.True);
    }

    [Test]
    public async Task AccountSafety_PinLockoutAndItemLockProtectDropAndWaitHoursAsync()
    {
        var store = new InMemoryStore();
        var safety = new AccountSafetyPlugIn
        {
            Configuration = new AccountSafetyConfiguration
            {
                FileName = "mem",
                MaxWrongTries = 2,
                LockoutMinutes = 30,
                UnlockWaitHours = 24,
            },
            StateStore = store,
        };

        Assert.That(typeof(AccountSafetyPlugIn).GUID, Is.EqualTo(Guid.Parse("8E4C1B27-6A3D-4F95-B0D2-73C9E15A4F68")));

        var views = new SafetyViews(new PlayerViews());
        var player = new Player(this.Game, views);
        await this.EnterAsync(player, "SafeHero").ConfigureAwait(false);
        player.Account!.LoginName = "safeacc";

        Assert.That(safety.SetPin(player, "1234", out _), Is.True);
        Assert.That(safety.IsSessionUnlocked(player), Is.True);

        // Lock item at slot 12 -> drop is cancelled.
        Assert.That(safety.TryLockItem(player, "inventory", 12, "Sword", out _), Is.True);
        var item = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        item.ItemSlot = 12;
        var dropArgs = new IItemDropPlugIn.ItemDropArguments();
        await safety.HandleItemDropAsync(player, item, new Point(100, 100), dropArgs).ConfigureAwait(false);
        Assert.That(dropArgs.Cancel, Is.True);

        // Unlock item with valid PIN -> scheduled for +24h.
        Assert.That(safety.TryUnlockItem(player, "inventory", 12, "1234", out _), Is.True);
        Assert.That(safety.IsItemLocked(player, "inventory", 12), Is.True);
        this.World.Clock.Advance(TimeSpan.FromHours(25).TotalMilliseconds);
        Assert.That(safety.IsItemLocked(player, "inventory", 12), Is.False);

        // Wrong PIN twice -> locked out.
        Assert.That(safety.TryUnlockSession(player, "0000", out _), Is.False);
        Assert.That(safety.TryUnlockSession(player, "0000", out _), Is.False);
        Assert.That(safety.TryUnlockSession(player, "1234", out _), Is.False);

        await safety.SendStateAsync(player, requested: true).ConfigureAwait(false);
        var json = JsonNode.Parse(views.Payloads.Last().Json)!.AsObject();
        Assert.That(json["hasPin"]?.GetValue<bool>(), Is.True);
        Assert.That(json["lockedOutUntil"]?.GetValue<string>(), Is.Not.Null);
    }

    private sealed class SafetyViews(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoAccountSafetyViewPlugIn
    {
        public List<(string Json, bool Requested)> Payloads { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowAccountSafetyAsync(string json, bool requested)
        {
            this.Payloads.Add((json, requested));
            return default;
        }
    }

    private sealed class InMemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue(sectionKey, out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[sectionKey] = next;
            return next;
        }
    }
}
