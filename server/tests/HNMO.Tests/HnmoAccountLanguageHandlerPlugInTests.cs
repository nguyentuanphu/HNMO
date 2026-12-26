// <copyright file="HnmoAccountLanguageHandlerPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests for <see cref="HnmoAccountLanguageHandlerPlugIn"/>, <see cref="AccountLanguagePreferences"/>,
/// and bilingual per-player event notices and answers.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HnmoAccountLanguageHandlerPlugInTests
{
    private ISharedAccountStore? _previousStore;

    /// <summary>Saves the active shared account store before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousStore = SharedAccountStore.Current;

    /// <summary>Restores the active shared account store after each test.</summary>
    [TearDown]
    public void TearDown() => SharedAccountStore.Current = this._previousStore;

    private static byte[] BuildAccountLanguagePacket(string code)
    {
        var packet = new byte[12];
        packet[0] = 0xC1;
        packet[1] = 12;
        packet[2] = 0xF5;
        packet[3] = HnmoAccountLanguage.SubCode;
        var bytes = Encoding.ASCII.GetBytes(code);
        Array.Copy(bytes, 0, packet, 4, Math.Min(bytes.Length, 8));
        return packet;
    }

    private static GameContext CreateGameContext(IPersistenceContextProvider? provider = null)
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(
            gameConfig,
            provider ?? new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(null, new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    /// <summary>
    /// Verifies that receiving <see cref="HnmoAccountLanguage"/> updates session culture, local account,
    /// and shared account store across locales such as <c>vi</c>, <c>vi-VN</c>, and <c>en</c>.
    /// </summary>
    [Test]
    public async ValueTask PacketUpdatesSessionCultureLocalAccountAndSharedStoreAsync()
    {
        var sharedStore = new Mock<ISharedAccountStore>();
        sharedStore
            .Setup(s => s.SetAccountLanguageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        SharedAccountStore.Current = sharedStore.Object;

        await using var gameContext = CreateGameContext();
        var handler = new HnmoAccountLanguageHandlerPlugIn();

        var vnPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        vnPlayer.Account!.LoginName = "vnplayer";
        vnPlayer.Account.LanguageIsoCode = "en";
        vnPlayer.Culture = CultureInfo.GetCultureInfo("en");

        await handler.HandlePacketAsync(vnPlayer, BuildAccountLanguagePacket("vi-VN")).ConfigureAwait(false);
        Assert.That(vnPlayer.Culture.TwoLetterISOLanguageName, Is.EqualTo("vi"));
        Assert.That(vnPlayer.Account.LanguageIsoCode, Is.EqualTo("vi"));
        sharedStore.Verify(s => s.SetAccountLanguageAsync("vnplayer", "vi", It.IsAny<CancellationToken>()), Times.Once);

        // Switching back to English on a distinct account persists immediately.
        var enPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        enPlayer.Account!.LoginName = "enplayer";
        enPlayer.Account.LanguageIsoCode = "vi";
        enPlayer.Culture = CultureInfo.GetCultureInfo("vi");

        await handler.HandlePacketAsync(enPlayer, BuildAccountLanguagePacket("en")).ConfigureAwait(false);
        Assert.That(enPlayer.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));
        Assert.That(enPlayer.Account.LanguageIsoCode, Is.EqualTo("en"));
        sharedStore.Verify(s => s.SetAccountLanguageAsync("enplayer", "en", It.IsAny<CancellationToken>()), Times.Once);

        // Unsupported language codes leave state unchanged.
        await handler.HandlePacketAsync(enPlayer, BuildAccountLanguagePacket("xx")).ConfigureAwait(false);
        Assert.That(enPlayer.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));
        Assert.That(enPlayer.Account.LanguageIsoCode, Is.EqualTo("en"));

        // When ISharedAccountStore.SetAccountLanguageAsync returns false, IPersistenceContextProvider fallback updates only language.
        var sharedProvider = new InMemoryPersistenceContextProvider();
        using (var seedCtx = sharedProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var seeded = seedCtx.CreateNew<HNMO.DataModel.Entities.Account>();
            seeded.LoginName = "fallbackuser";
            seeded.LanguageIsoCode = "en";
            await seedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var fallbackStore = new Mock<ISharedAccountStore>();
        fallbackStore.Setup(s => s.SetAccountLanguageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var fallbackComposite = fallbackStore.As<IPersistenceContextProvider>();
        fallbackComposite.Setup(p => p.CreateNewPlayerContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>()))
            .Returns(() => sharedProvider.CreateNewPlayerContext(gameContext.Configuration));
        SharedAccountStore.Current = fallbackStore.Object;

        var fbPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        fbPlayer.Account!.LoginName = "fallbackuser";
        fbPlayer.Account.LanguageIsoCode = "en";
        fbPlayer.Culture = CultureInfo.GetCultureInfo("en");

        await handler.HandlePacketAsync(fbPlayer, BuildAccountLanguagePacket("vi")).ConfigureAwait(false);
        using (var verifyCtx = sharedProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var sharedAcc = await verifyCtx.GetAccountByLoginNameAsync("fallbackuser").ConfigureAwait(false);
            Assert.That(sharedAcc!.LanguageIsoCode, Is.EqualTo("vi"));
        }
    }

    /// <summary>
    /// Verifies that language updates do not save <see cref="Player.PersistenceContext"/> while still
    /// persisting the language column across local and shared contexts.
    /// </summary>
    [Test]
    public async ValueTask LanguageChangeDoesNotFlushPlayerPersistenceContextAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await using var gameContext = CreateGameContext(provider);

        using (var seed = provider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var acc = seed.CreateNew<HNMO.DataModel.Entities.Account>();
            acc.LoginName = "isolated";
            acc.LanguageIsoCode = "en";
            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var sharedStore = new Mock<ISharedAccountStore>();
        sharedStore
            .Setup(s => s.SetAccountLanguageAsync("isolated", "vi", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        SharedAccountStore.Current = sharedStore.Object;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account!.LoginName = "isolated";
        player.Account.LanguageIsoCode = "en";
        player.DisableSavesForTests();

        var handler = new HnmoAccountLanguageHandlerPlugIn();
        await handler.HandlePacketAsync(player, BuildAccountLanguagePacket("vi")).ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("vi"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("vi"));
        sharedStore.Verify(s => s.SetAccountLanguageAsync("isolated", "vi", It.IsAny<CancellationToken>()), Times.Once);

        using var verifyCtx = provider.CreateNewPlayerContext(gameContext.Configuration);
        var persisted = await verifyCtx.GetAccountByLoginNameAsync("isolated").ConfigureAwait(false);
        Assert.That(persisted!.LanguageIsoCode, Is.EqualTo("vi"));
    }

    /// <summary>
    /// Verifies that repeated language changes within 5 seconds perform at most one DB write during the window,
    /// flush the final selected language once the 5-second cooldown elapses, flush pending changes on shutdown,
    /// and dispose active timers cleanly.
    /// </summary>
    [Test]
    public async ValueTask RapidChangesWithinFiveSecondsCoalesceAndPersistLastValueAsync()
    {
        var written = new List<(string Login, string Iso)>();
        var sync = new object();
        var secondWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var sharedStore = new Mock<ISharedAccountStore>();
        sharedStore
            .Setup(s => s.SetAccountLanguageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string login, string iso, CancellationToken _) =>
            {
                int count;
                lock (sync)
                {
                    written.Add((login, iso));
                    count = written.Count;
                }

                if (count >= 2 && iso == "en")
                {
                    secondWrite.TrySetResult();
                }

                return ValueTask.FromResult(true);
            });
        SharedAccountStore.Current = sharedStore.Object;

        var clock = new ManualClock();
        var gameContext = CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account!.LoginName = "throttled";
        player.Account.LanguageIsoCode = "en";
        player.Culture = CultureInfo.GetCultureInfo("en");

        // t = 0.0s: initial change writes immediately.
        await AccountLanguagePreferences.ApplyAsync(player, "vi", clock).ConfigureAwait(false);
        Assert.That(written, Has.Count.EqualTo(1));
        Assert.That(written[0], Is.EqualTo(("throttled", "vi")));

        // t = 0.5s, 1.5s, 3.0s: bursts inside 5s update memory immediately with zero extra DB writes.
        clock.Advance(TimeSpan.FromSeconds(0.5));
        await AccountLanguagePreferences.ApplyAsync(player, "en", clock).ConfigureAwait(false);

        clock.Advance(TimeSpan.FromSeconds(1.0));
        await AccountLanguagePreferences.ApplyAsync(player, "vi", clock).ConfigureAwait(false);

        clock.Advance(TimeSpan.FromSeconds(1.5));
        await Task.WhenAll(
            Enumerable.Range(0, 6).Select(i => AccountLanguagePreferences.ApplyAsync(player, i % 2 == 0 ? "vi" : "en", clock).AsTask()))
            .ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("en"));
        lock (sync)
        {
            Assert.That(written, Has.Count.EqualTo(1), "burst within 5s must perform at most 1 DB write");
        }

        // Advancing to t = 5.0s fires the trailing flush for the final value ("en").
        clock.Advance(TimeSpan.FromSeconds(2.0));
        await secondWrite.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        lock (sync)
        {
            Assert.That(written, Has.Count.EqualTo(2));
            Assert.That(written[1], Is.EqualTo(("throttled", "en")));
        }

        // Shutdown flushes a pending change within the next 5s window and cleans up timers.
        clock.Advance(TimeSpan.FromSeconds(0.5));
        await AccountLanguagePreferences.ApplyAsync(player, "vi", clock).ConfigureAwait(false);
        lock (sync)
        {
            Assert.That(written, Has.Count.EqualTo(2));
        }

        await gameContext.DisposeAsync().ConfigureAwait(false);
        Assert.That(clock.ActiveTimerCount, Is.Zero);
        lock (sync)
        {
            Assert.That(written, Has.Count.EqualTo(3));
            Assert.That(written[2], Is.EqualTo(("throttled", "vi")));
        }
    }

    /// <summary>
    /// Verifies that unauthenticated sessions cannot mutate culture or database state via <see cref="HnmoAccountLanguage"/>.
    /// </summary>
    [Test]
    public async ValueTask UnauthenticatedSessionIsIgnoredAsync()
    {
        await using var gameContext = CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account = null;
        player.Culture = CultureInfo.GetCultureInfo("en");

        var handler = new HnmoAccountLanguageHandlerPlugIn();
        await handler.HandlePacketAsync(player, BuildAccountLanguagePacket("vi")).ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));
    }

    /// <summary>
    /// Verifies that event announcements (e.g. Chaos Castle open notice) and gameplay answers reach
    /// English and Vietnamese players simultaneously in each player's own account language.
    /// </summary>
    [Test]
    public async ValueTask EventNoticesAndAnswersUseEachPlayersCultureAsync()
    {
        await using var gameContext = CreateGameContext();
        var enPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var viPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(enPlayer).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(viPlayer).ConfigureAwait(false);
        enPlayer.Culture = CultureInfo.GetCultureInfo("en");
        viPlayer.Culture = CultureInfo.GetCultureInfo("vi");

        await gameContext.SendGlobalNotificationAsync(ChaosCastleStartConfiguration.Default.EntranceOpenedMessage, 5).ConfigureAwait(false);

        var enView = Mock.Get(enPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        var viView = Mock.Get(viPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        enView.Verify(v => v.ShowMessageAsync("Chaos Castle entrance is open and closes in 5 minute(s).", MessageType.GoldenCenter), Times.Once);
        viView.Verify(v => v.ShowMessageAsync("Cổng Hỗn Nguyên Lâu đang mở và sẽ đóng sau 5 phút.", MessageType.GoldenCenter), Times.Once);

        // Verify GuildLimitsPlugIn per-player answers.
        var guildPlugIn = new GuildLimitsPlugIn { Configuration = new GuildLimitsConfiguration { MinimumCreateLevel = 200 } };
        viPlayer.Attributes![Stats.Level] = 100;
        var cancel = new CancelEventArgs();
        await guildPlugIn.GuildCreatingAsync(viPlayer, cancel).ConfigureAwait(false);
        Assert.That(cancel.Cancel, Is.True);
        viView.Verify(v => v.ShowMessageAsync("Cần cấp 200 để lập bang hội.", MessageType.BlueNormal), Times.Once);

        enPlayer.Attributes![Stats.Level] = 100;
        var cancelEn = new CancelEventArgs();
        await guildPlugIn.GuildCreatingAsync(enPlayer, cancelEn).ConfigureAwait(false);
        Assert.That(cancelEn.Cancel, Is.True);
        enView.Verify(v => v.ShowMessageAsync("A guild can be created from level 200.", MessageType.BlueNormal), Times.Once);

        // Verify ServerAnnouncementsPlugIn produces bilingual defaults regardless of host OS culture.
        var previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var cfg = (ServerAnnouncementsConfiguration)new ServerAnnouncementsPlugIn().CreateDefaultConfig();
            Assert.That(cfg.Messages.First().Text.GetTranslation(CultureInfo.GetCultureInfo("en")), Is.EqualTo("Our team will never ask you for your password."));
            Assert.That(cfg.Messages.First().Text.GetTranslation(CultureInfo.GetCultureInfo("vi")), Is.EqualTo("Đội ngũ quản trị sẽ không bao giờ hỏi mật khẩu của bạn."));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private readonly object _sync = new();
        private readonly List<FakeTimer> _timers = [];
        private DateTimeOffset _utcNow = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

        public int ActiveTimerCount
        {
            get
            {
                lock (this._sync)
                {
                    return this._timers.Count;
                }
            }
        }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow()
        {
            lock (this._sync)
            {
                return this._utcNow;
            }
        }

        public override long GetTimestamp() => this.GetUtcNow().UtcTicks;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, callback, state, dueTime, period);
            lock (this._sync)
            {
                this._timers.Add(timer);
            }

            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            List<(TimerCallback Callback, object? State)> due = [];
            lock (this._sync)
            {
                this._utcNow += delta;
                foreach (var timer in this._timers)
                {
                    if (timer.TryTakeDue(this._utcNow))
                    {
                        due.Add((timer.Callback, timer.State));
                    }
                }
            }

            foreach (var (callback, state) in due)
            {
                callback(state);
            }
        }

        private void Remove(FakeTimer timer)
        {
            lock (this._sync)
            {
                this._timers.Remove(timer);
            }
        }

        private sealed class FakeTimer : ITimer
        {
            private readonly ManualClock _clock;
            private DateTimeOffset? _dueAt;
            private TimeSpan _period;
            private bool _disposed;

            public FakeTimer(ManualClock clock, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            {
                this._clock = clock;
                this.Callback = callback;
                this.State = state;
                this.Update(dueTime, period);
            }

            public TimerCallback Callback { get; }

            public object? State { get; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (this._clock._sync)
                {
                    if (this._disposed)
                    {
                        return false;
                    }

                    this.Update(dueTime, period);
                    return true;
                }
            }

            public bool TryTakeDue(DateTimeOffset now)
            {
                if (this._disposed || this._dueAt is not { } due || now < due)
                {
                    return false;
                }

                this._dueAt = this._period == Timeout.InfiniteTimeSpan || this._period < TimeSpan.Zero
                    ? null
                    : now + this._period;
                return true;
            }

            public void Dispose()
            {
                lock (this._clock._sync)
                {
                    this._disposed = true;
                    this._dueAt = null;
                }

                this._clock.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                this.Dispose();
                return ValueTask.CompletedTask;
            }

            private void Update(TimeSpan dueTime, TimeSpan period)
            {
                this._period = period;
                this._dueAt = dueTime == Timeout.InfiniteTimeSpan || dueTime < TimeSpan.Zero
                    ? null
                    : this._clock._utcNow + dueTime;
            }
        }
    }
}
