// <copyright file="Batch119SpecGapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>
/// Batch 119 Item 4 spec-gap verification tests:
/// Arena Action 1 SSO ticket behaviour (no issuer wired, EN/VI localization),
/// <see cref="IPriceBandEvaluator"/> / <see cref="PriceBandOptions.BelowBandPercent"/> actual default (85m vs stale 98m note in READINESS.md:139) and ON-mode enforcement,
/// and <see cref="PingResponseHandlerPlugIn"/> (<c>0x71</c>) handling of normal, malformed, and repeated ping packets.
/// </summary>
[TestFixture]
internal sealed class Batch119SpecGapTests
{
    /// <summary>
    /// Verifies that <see cref="HnmoArenaTravelRequestHandlerPlugIn.ActionTravel"/> (Action 1) returns an empty
    /// <c>ticket</c> and the localized EN/VI unavailable message on home realms (and already-in-Arena message inside Arena)
    /// when no SSO ticket issuer is wired.
    /// </summary>
    /// <param name="languageIsoCode">The account language code (<c>en</c> or <c>vi</c>).</param>
    /// <param name="realm">The realm kind.</param>
    /// <param name="expectedMessageFragment">Expected localized message substring.</param>
    /// <returns>The task.</returns>
    [TestCase("en", RealmKind.SeasonSix, "unavailable")]
    [TestCase("vi", RealmKind.SeasonSix, "không khả dụng")]
    [TestCase("en", RealmKind.Arena, "already in the Arena")]
    [TestCase("vi", RealmKind.Arena, "đang ở máy chủ Arena")]
    public async Task ArenaAction1ReturnsEmptyTicketAndLocalizedMessageAsync(
        string languageIsoCode,
        RealmKind realm,
        string expectedMessageFragment)
    {
        var world = new PlayerWorld { Realm = realm };
        var store = new InMemoryStateStore();
        var service = new ArenaBattleService(store, "batch119-arena.json");
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(new ArenaTeamRulesPlugIn(service));
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ArenaShopPlugIn());

        var (player, views) = await EnterWithArenaViewsAsync(world, languageIsoCode).ConfigureAwait(false);
        try
        {
            var handler = new HnmoArenaTravelRequestHandlerPlugIn();
            var packet = BuildArenaTravelPacket(HnmoArenaTravelRequestHandlerPlugIn.ActionTravel, 0);

            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);

            Assert.That(views.ArenaTravelPayloads, Has.Count.EqualTo(1));
            using var doc = JsonDocument.Parse(views.ArenaTravelPayloads[0]);
            var root = doc.RootElement;

            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("inArena").GetBoolean(), Is.EqualTo(realm == RealmKind.Arena));
                Assert.That(root.GetProperty("ticket").GetString(), Is.Empty);
                Assert.That(root.GetProperty("message").GetString(), Does.Contain(expectedMessageFragment));
                Assert.That(views.Messages, Has.Count.EqualTo(1));
                Assert.That(views.Messages[0], Is.EqualTo(root.GetProperty("message").GetString()));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that when no Arena plug-ins are registered on a home realm, Action 1 emits the disabled envelope with empty ticket.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaAction1WithoutPlugInsReturnsDisabledEmptyTicketEnvelopeAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var (player, views) = await EnterWithArenaViewsAsync(world, "en").ConfigureAwait(false);
        try
        {
            var handler = new HnmoArenaTravelRequestHandlerPlugIn();
            var packet = BuildArenaTravelPacket(HnmoArenaTravelRequestHandlerPlugIn.ActionTravel, 0);

            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);

            Assert.That(views.ArenaTravelPayloads, Has.Count.EqualTo(1));
            using var doc = JsonDocument.Parse(views.ArenaTravelPayloads[0]);
            var root = doc.RootElement;

            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("enabled").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("inArena").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("ticket").GetString(), Is.Empty);
                Assert.That(root.GetProperty("message").GetString(), Is.EqualTo("unavailable"));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Confirms the actual code default for <see cref="PriceBandOptions.BelowBandPercent"/> is <c>85m</c>
    /// (matching <c>READINESS.md:201</c>, not the stale <c>98m</c> note at <c>READINESS.md:139</c>),
    /// and verifies default-OFF and Classic-off gating.
    /// </summary>
    [Test]
    public void PriceBandOptionsActualDefaultBelowBandPercentIs85()
    {
        var defaults = new PriceBandOptions();
        Assert.Multiple(() =>
        {
            Assert.That(defaults.Enabled, Is.False);
            Assert.That(defaults.BelowBandPercent, Is.EqualTo(85m));
            Assert.That(defaults.ElevatedMaxPercent, Is.EqualTo(125m));
            Assert.That(defaults.SpikeThresholdPercent, Is.EqualTo(200m));
            Assert.That(defaults.BelowBandFeeRate, Is.EqualTo(0.05m));
            Assert.That(defaults.NormalFeeRate, Is.EqualTo(0.02m));
            Assert.That(defaults.ElevatedFeeRate, Is.EqualTo(0.08m));
            Assert.That(defaults.SpikeFeeRate, Is.EqualTo(0.15m));
            Assert.That(defaults.IsEnabledForSeason("s6"), Is.False);
            Assert.That(defaults.IsEnabledForSeason("classic"), Is.False);
        });
    }

    /// <summary>
    /// Verifies <see cref="IPriceBandEvaluator"/> ON-mode classification and <see cref="MarketPlugIn.ComputeNetPayout"/>
    /// enforcement at the exact 84% vs 85% vs 97% boundaries (proving 85% is Normal 2%, not BelowBand 5%).
    /// </summary>
    [Test]
    public void PriceBandEvaluatorAndMarketPlugInEnforceOnModeWith85PercentBoundary()
    {
        IPriceBandEvaluator evaluator = new PriceBandEvaluator();
        var options = new PriceBandOptions(Enabled: true, MinimumSamples: 5, WindowSize: 10);
        long[] recent = [1_000, 1_000, 1_000, 1_000, 1_000];

        var below = evaluator.Evaluate(849, recent, options);
        var atBoundary = evaluator.Evaluate(850, recent, options);
        var belowStale98 = evaluator.Evaluate(970, recent, options);

        Assert.Multiple(() =>
        {
            Assert.That(below.Band, Is.EqualTo(PriceBand.BelowBand));
            Assert.That(below.FeeRate, Is.EqualTo(0.05m));
            Assert.That(below.IsAnomalous, Is.True);

            Assert.That(atBoundary.Band, Is.EqualTo(PriceBand.Normal));
            Assert.That(atBoundary.FeeRate, Is.EqualTo(0.02m));
            Assert.That(atBoundary.IsAnomalous, Is.False);

            // Under the stale 98m note this would be BelowBand; under the real 85m code default it is Normal.
            Assert.That(belowStale98.Band, Is.EqualTo(PriceBand.Normal));
            Assert.That(belowStale98.FeeRate, Is.EqualTo(0.02m));
            Assert.That(belowStale98.IsAnomalous, Is.False);
        });

        var s6World = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var classicWorld = new PlayerWorld { Realm = RealmKind.Classic };
        var cfg = new MarketConfiguration { FeePercent = 10 };
        var market = new MarketPlugIn
        {
            PriceBandEvaluator = evaluator,
            PriceBandOptions = options,
            RecentPricesProvider = _ => recent,
        };

        Assert.Multiple(() =>
        {
            // 840 (84%): BelowBand 5% fee = 42 -> net 798.
            Assert.That(
                market.ComputeNetPayout(s6World, cfg, new MarketPlugIn.MarketListing { Id = "b1", Price = 840, SellerLogin = "s", Currency = "Zen" }),
                Is.EqualTo(798));

            // 850 (85%): Normal 2% fee = 17 -> net 833.
            Assert.That(
                market.ComputeNetPayout(s6World, cfg, new MarketPlugIn.MarketListing { Id = "b2", Price = 850, SellerLogin = "s", Currency = "Zen" }),
                Is.EqualTo(833));

            // 970 (97%): Normal 2% fee = 19 -> net 951.
            Assert.That(
                market.ComputeNetPayout(s6World, cfg, new MarketPlugIn.MarketListing { Id = "b3", Price = 970, SellerLogin = "s", Currency = "Zen" }),
                Is.EqualTo(951));

            // Classic stays on flat 10% FeePercent regardless of Enabled=true.
            Assert.That(
                market.ComputeNetPayout(classicWorld, cfg, new MarketPlugIn.MarketListing { Id = "b4", Price = 840, SellerLogin = "s", Currency = "Zen" }),
                Is.EqualTo(756));
        });
    }

    /// <summary>
    /// Verifies <see cref="PingResponseHandlerPlugIn"/> (<c>0x71</c>) accepts normal, empty/malformed, and repeated
    /// ping packets without throwing and advances <see cref="Player.LastSignOfLife"/> on each receipt.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PingResponseHandlerHandlesNormalMalformedAndRepeatedPingsAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var handler = new PingResponseHandlerPlugIn();
            Assert.That(handler.Key, Is.EqualTo(0x71));

            var t0 = world.Clock.UtcNow;

            // Normal ping packet.
            world.Clock.Advance(5);
            var t1 = world.Clock.UtcNow;
            await handler.HandlePacketAsync(player, new byte[] { 0xC1, 0x04, 0x71, 0x00 }).ConfigureAwait(false);
            Assert.That(player.LastSignOfLife, Is.EqualTo(t1));

            // Malformed / empty and truncated ping payloads must not throw; handler still marks player alive.
            world.Clock.Advance(5);
            var t2 = world.Clock.UtcNow;
            Assert.DoesNotThrowAsync(async () => await handler.HandlePacketAsync(player, Memory<byte>.Empty).ConfigureAwait(false));
            Assert.That(player.LastSignOfLife, Is.EqualTo(t2));

            world.Clock.Advance(5);
            var t3 = world.Clock.UtcNow;
            Assert.DoesNotThrowAsync(async () => await handler.HandlePacketAsync(player, new byte[] { 0xC1 }).ConfigureAwait(false));
            Assert.That(player.LastSignOfLife, Is.EqualTo(t3));

            // Repeated pings advance sign-of-life monotonically.
            var last = t3;
            for (var i = 0; i < 5; i++)
            {
                world.Clock.Advance(2);
                var expected = world.Clock.UtcNow;
                await handler.HandlePacketAsync(player, new byte[] { 0xC1, 0x04, 0x71, (byte)i }).ConfigureAwait(false);
                Assert.That(player.LastSignOfLife, Is.EqualTo(expected));
                Assert.That(player.LastSignOfLife, Is.GreaterThan(last));
                last = player.LastSignOfLife;
            }

            Assert.That(last, Is.GreaterThan(t0));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static byte[] BuildArenaTravelPacket(byte action, byte index)
    {
        var buffer = new byte[HnmoArenaTravelRequestRef.Length];
        var packet = new HnmoArenaTravelRequestRef(buffer);
        packet.Action = action;
        packet.Index = index;
        return buffer;
    }

    private static async Task<(Player Player, RecordingArenaViews Views)> EnterWithArenaViewsAsync(PlayerWorld world, string languageIsoCode)
    {
        var innerViews = new PlayerViews();
        var recordingViews = new RecordingArenaViews(innerViews);
        var player = new Player(world, recordingViews, world.Random);
        innerViews.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "SpecGapUser",
            LanguageIsoCode = languageIsoCode,
        };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(await player.EnterWorldAsync(world.Character()).ConfigureAwait(false), Is.True);
        innerViews.TakeLog();
        return (player, recordingViews);
    }

    private sealed class RecordingArenaViews(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoArenaTravelViewPlugIn, IShowMessagePlugIn
    {
        public List<string> ArenaTravelPayloads { get; } = [];

        public List<string> Messages { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowArenaTravelAsync(string json)
        {
            this.ArenaTravelPayloads.Add(json);
            return default;
        }

        public ValueTask ShowMessageAsync(string message, MessageType messageType)
        {
            this.Messages.Add(message);
            return default;
        }
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<(string FileName, string SectionKey), object> _data = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue((fileName ?? string.Empty, sectionKey), out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            var current = this._data.TryGetValue(key, out var existing) ? existing as T : null;
            var next = update(current);
            this._data[key] = next;
            return next;
        }
    }
}
