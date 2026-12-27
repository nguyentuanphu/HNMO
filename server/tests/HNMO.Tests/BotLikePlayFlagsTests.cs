// <copyright file="BotLikePlayFlagsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using Moq;

/// <summary>
/// Tests for the four bot-like play checks (i224). Every check has a true positive, players who must not be flagged, and
/// the promise that a flagged player stays connected and unbanned: the host decides.
/// </summary>
[TestFixture]
public class BotLikePlayFlagsTests
{
    private const double AttackMs = 500;

    private static readonly DateTimeOffset Start = new(2026, 12, 22, 1, 0, 0, TimeSpan.Zero);

    /// <summary>Whom the game itself plays.</summary>
    public enum GamePlayed
    {
        /// <summary>A player whose auto play is on.</summary>
        AutoPlay,

        /// <summary>An offline levelling character.</summary>
        Offline,

        /// <summary>A server bot.</summary>
        Bot,
    }

    private string _statePath = string.Empty;
    private ManualClock _clock = null!;
    private IGameContext _context = null!;
    private AntiCheatPlugIn _plugIn = null!;

    private AntiCheatConfiguration Configuration => this._plugIn.Configuration!;

    private AntiCheatAuditStore Store => AntiCheatAuditStore.Open(this._statePath, this._clock);

    /// <summary>Sets up a game with the check's default settings and its own state file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-i224-{Guid.NewGuid():N}.json");
        this._clock = new ManualClock(Start);
        this._context = GameContextTestHelper.CreateGameContext();
        ((GameContext)this._context).StopPeriodicTasks();
        this._plugIn = this.CreatePlugIn();
    }

    /// <summary>Deletes the state file.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        await ((GameContext)this._context).DisposeAsync().ConfigureAwait(false);
        File.Delete(this._statePath);
    }

    /// <summary>Check 1: attacks at a machine's rhythm are flagged once per cooldown; nothing happens to the player or the attacks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RoboticCadenceIsFlaggedAsync()
    {
        var player = await this.CreatePlayerAsync("cadence").ConfigureAwait(false);
        var window = this.Configuration.BotLikeSampleWindow;

        await this.AttackAsync(player, window, _ => AttackMs).ConfigureAwait(false);
        Assert.That(this.Store.ListPlayFlags(), Is.Empty, "one interval is still missing");
        await this.AttackAsync(player, window, _ => AttackMs).ConfigureAwait(false);

        var flag = this.Store.ListPlayFlags().Single();
        Assert.That(flag.Signal, Is.EqualTo(AntiCheatSignal.RoboticCadence));
        Assert.That(flag.Account, Is.EqualTo("cadence"));
        Assert.That(flag.Character, Is.EqualTo("cadence1"));
        Assert.That(flag.HitCount, Is.EqualTo(1), "once per cooldown");
        Assert.That(flag.Details, Does.StartWith("Robotic attack cadence"));
        Assert.That(flag.DetailsVi, Does.StartWith("Nhịp đánh như máy"));
        Assert.That(this.Store.ListRecent().Single().ActionTaken, Is.EqualTo(AntiCheatEngine.LoggedOnlyAction));

        this._clock.Advance(TimeSpan.FromMinutes(this.Configuration.BotLikeCooldownMinutes));
        await this.AttackAsync(player, window + 1, _ => AttackMs).ConfigureAwait(false);
        var again = this.Store.ListPlayFlags().Single();
        Assert.That(again.HitCount, Is.EqualTo(2), "counted on the same record");
        Assert.That(again.Id, Is.EqualTo(flag.Id));
        Assert.That(again.FirstFlaggedAtUtc, Is.EqualTo(flag.FirstFlaggedAtUtc));
        Assert.That(again.LastFlaggedAtUtc, Is.GreaterThan(flag.LastFlaggedAtUtc));
        this.AssertConnectedAndUnbanned(player);
    }

    /// <summary>
    /// Check 1: the game repeats the attack on one target at a steady rhythm until it dies, so 40 exact attacks in a row,
    /// then the walk to the next monster, are ordinary play. So is a hand which clicks.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OrdinaryAttacksAreNotFlaggedAsRoboticAsync()
    {
        var hunter = await this.CreatePlayerAsync("hunter").ConfigureAwait(false);
        for (var monster = 0; monster < 30; monster++)
        {
            await this.AttackAsync(hunter, 40, i => i == 0 ? 1700 + (monster * 13) : AttackMs).ConfigureAwait(false);
        }

        var random = new Random(224);
        var clicker = await this.CreatePlayerAsync("clicker").ConfigureAwait(false);
        await this.AttackAsync(clicker, 2000, _ => 450 + (random.NextDouble() * 120)).ConfigureAwait(false);

        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
    }

    /// <summary>Checks 1 and 3: the game's own auto play, offline levelling and server bots attack like a machine and are never flagged.</summary>
    /// <param name="kind">Who plays.</param>
    /// <returns>The task.</returns>
    [TestCase(GamePlayed.AutoPlay)]
    [TestCase(GamePlayed.Offline)]
    [TestCase(GamePlayed.Bot)]
    public async Task WhatTheGamePlaysIsNeverFlaggedForItsRhythmAsync(GamePlayed kind)
    {
        Player player;
        switch (kind)
        {
            case GamePlayed.AutoPlay:
                player = await this.CreatePlayerAsync("auto").ConfigureAwait(false);
                player.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.IsMuHelperActive);
                break;
            case GamePlayed.Offline:
                player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(this._context).ConfigureAwait(false);
                break;
            default:
                player = await this.CreatePlayerAsync("bot").ConfigureAwait(false);
                player.Account!.IsBot = true;
                break;
        }

        await this.AttackAsync(player, AttacksIn(TimeSpan.FromMinutes(130)), _ => AttackMs).ConfigureAwait(false);

        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
    }

    /// <summary>Checks 1 and 3: the attacks of auto play don't count when the player goes on by hand.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AttacksOfAutoPlayDontCountAfterItStopsAsync()
    {
        var player = await this.CreatePlayerAsync("stopped").ConfigureAwait(false);
        var autoPlay = new SimpleElement(1, AggregateType.AddRaw);
        player.Attributes!.AddElement(autoPlay, Stats.IsMuHelperActive);
        await this.AttackAsync(player, AttacksIn(TimeSpan.FromMinutes(125)), _ => AttackMs).ConfigureAwait(false);

        player.Attributes.RemoveElement(autoPlay, Stats.IsMuHelperActive);
        await this.AttackAsync(player, this.Configuration.BotLikeSampleWindow - 1, _ => AttackMs).ConfigureAwait(false);

        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
    }

    /// <summary>Check 2: a client which keeps sending far more than play needs is flagged; it stays connected.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SustainedPacketFloodIsFlaggedAsync()
    {
        var player = await this.CreatePlayerAsync("flood").ConfigureAwait(false);

        await this.SendPacketsAsync(player, 100, TimeSpan.FromSeconds(9)).ConfigureAwait(false);
        Assert.That(this.Store.ListPlayFlags(), Is.Empty, "two windows aren't sustained yet");
        await this.SendPacketsAsync(player, 100, TimeSpan.FromSeconds(8)).ConfigureAwait(false);

        var flag = this.Store.ListPlayFlags().Single();
        Assert.That(flag.Signal, Is.EqualTo(AntiCheatSignal.PacketFlood));
        Assert.That(flag.Account, Is.EqualTo("flood"));
        Assert.That(flag.DetailsVi, Does.StartWith("Gửi gói tin dồn dập"));
        this.AssertConnectedAndUnbanned(player);
    }

    /// <summary>Check 2: the fastest combat, a burst of clicks and bursts with a quiet time between them aren't a flood.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OrdinaryPacketsAreNotFlaggedAsAFloodAsync()
    {
        var fighter = await this.CreatePlayerAsync("fighter").ConfigureAwait(false);
        await this.SendPacketsAsync(fighter, 35, TimeSpan.FromMinutes(2)).ConfigureAwait(false);

        var trader = await this.CreatePlayerAsync("trader").ConfigureAwait(false);
        await this.SendPacketsAsync(trader, 150, TimeSpan.FromSeconds(6)).ConfigureAwait(false);
        await this.SendPacketsAsync(trader, 10, TimeSpan.FromSeconds(20)).ConfigureAwait(false);

        var bursts = await this.CreatePlayerAsync("bursts").ConfigureAwait(false);
        for (var i = 0; i < 6; i++)
        {
            await this.SendPacketsAsync(bursts, 100, TimeSpan.FromSeconds(9)).ConfigureAwait(false);
            this._clock.Advance(TimeSpan.FromSeconds(30));
        }

        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
    }

    /// <summary>Check 2: counting a packet allocates (nearly) nothing and finishes at once: it runs before every packet is handled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CountingAPacketIsCheapAsync()
    {
        var player = await this.CreatePlayerAsync("cheap").ConfigureAwait(false);
        this.UsePlugInInTheGame();
        await AntiCheatPlugIn.NotifyClientPacketAsync(player).ConfigureAwait(false);

        const int packets = 20_000;
        var allCompleted = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < packets; i++)
        {
            allCompleted &= AntiCheatPlugIn.NotifyClientPacketAsync(player).IsCompletedSuccessfully;
        }

        var perPacket = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)packets;
        Assert.That(allCompleted, Is.True, "never waits for a file");
        Assert.That(perPacket, Is.LessThan(1), "bytes per packet");
    }

    /// <summary>Check 2: packets which arrive on several threads are all counted, and the player is flagged once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PacketsOfSeveralThreadsFlagOnceAsync()
    {
        this.Configuration.PacketFloodSustainedWindows = 1;
        var player = await this.CreatePlayerAsync("threads").ConfigureAwait(false);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < 250; i++)
            {
                await this._plugIn.RecordClientPacketAsync(player).ConfigureAwait(false);
            }
        }))).ConfigureAwait(false);

        this._clock.Advance(TimeSpan.FromSeconds(5));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => this._plugIn.RecordClientPacketAsync(player).AsTask()))).ConfigureAwait(false);

        var flag = this.Store.ListPlayFlags().Single();
        Assert.That(flag.HitCount, Is.EqualTo(1));
        Assert.That(flag.Details, Does.Contain("last window: 2000"), "no packet is lost");
    }

    /// <summary>Check 3: two hours of the same attack rhythm without auto play are flagged, also with a slow moment now and then.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnattendedLoopIsFlaggedAsync()
    {
        this.Configuration.DetectBotLikePlay = false;
        var player = await this.CreatePlayerAsync("loop").ConfigureAwait(false);
        double Interval(int i) => i % 50 == 0 ? 900 : AttackMs;

        await this.AttackAsync(player, AttacksIn(TimeSpan.FromMinutes(115)), Interval).ConfigureAwait(false);
        Assert.That(this.Store.ListPlayFlags(), Is.Empty, "not two hours yet");
        await this.AttackAsync(player, AttacksIn(TimeSpan.FromMinutes(6)), Interval).ConfigureAwait(false);

        var flag = this.Store.ListPlayFlags().Single();
        Assert.That(flag.Signal, Is.EqualTo(AntiCheatSignal.UnattendedLoop));
        Assert.That(flag.DetailsVi, Does.Contain("không bật Tự động chơi"));
        this.AssertConnectedAndUnbanned(player);
    }

    /// <summary>Check 3: a long evening by hand, or a steady one with breaks, isn't an unattended loop.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LongOrdinaryPlayIsNotAnUnattendedLoopAsync()
    {
        this.Configuration.DetectBotLikePlay = false;
        var random = new Random(224);
        var byHand = await this.CreatePlayerAsync("byhand").ConfigureAwait(false);
        await this.AttackAsync(byHand, AttacksIn(TimeSpan.FromHours(5)), _ => 430 + (random.NextDouble() * 140)).ConfigureAwait(false);

        var withBreaks = await this.CreatePlayerAsync("breaks").ConfigureAwait(false);
        for (var round = 0; round < 4; round++)
        {
            await this.AttackAsync(withBreaks, AttacksIn(TimeSpan.FromMinutes(100)), i => i == 0 ? 90_000 : AttackMs).ConfigureAwait(false);
        }

        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
    }

    /// <summary>
    /// Check 4: the window over the host's limit per computer is flagged, with how many windows there are; the windows within
    /// the limit aren't, and everybody stays connected. In "log" mode the login limit itself refuses nobody either.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TooManyWindowsOfOneComputerAreFlaggedAsync()
    {
        var limits = new LoginLimitsSettings { MaxWindowsPerIp = 10, MaxWindowsPerPc = 2, OverLimitMode = "log" };
        var players = new List<Player>();
        foreach (var name in new[] { "window1", "window2", "window3" })
        {
            var player = await this.CreatePlayerAsync(name, "203.0.113.40", "computer-a").ConfigureAwait(false);
            await this.CheckWindowsAsync(player, limits).ConfigureAwait(false);
            players.Add(player);
        }

        var flag = this.Store.ListPlayFlags().Single();
        Assert.That(flag.Signal, Is.EqualTo(AntiCheatSignal.MultiWindow));
        Assert.That(flag.Account, Is.EqualTo("window3"));
        Assert.That(flag.ClientMachineId, Is.EqualTo("computer-a"));
        Assert.That((flag.PcWindows, flag.PcMaxWindows, flag.PcFlaggedPeers), Is.EqualTo((3, 2, 0)));
        foreach (var player in players)
        {
            this.AssertConnectedAndUnbanned(player);
        }
    }

    /// <summary>
    /// Check 4 at the login itself, with a settings file from before the limit per computer had its own mode: its "block"
    /// was meant for addresses, so the fourth window of one computer stays connected and is marked.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FourthWindowWithOldSettingsStaysAndIsFlaggedAsync()
    {
        const string oldSettings = """{"MaxWindowsPerIp":3,"MaxWindowsPerPc":3,"OverLimitMode":"block","ExemptHostPc":true,"Exceptions":[]}""";
        await this.LogInFourAsync(oldSettings, i => ($"203.0.113.{100 + i}", "computer-old")).ConfigureAwait(false);

        var flag = this.Store.ListPlayFlags().Single();
        Assert.That((flag.Account, flag.Signal), Is.EqualTo(("login4", AntiCheatSignal.MultiWindow)));
        Assert.That((flag.PcWindows, flag.PcMaxWindows), Is.EqualTo((4, 3)));
    }

    /// <summary>
    /// Four people of one house with four computers, with the settings the Login limits page offers a host who never chose:
    /// the fourth stays connected and is marked in the anti-cheat log. They are no review case: an address is no computer.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FourthPersonOfOneHouseStaysAndIsMarkedAsync()
    {
        // The older cap of the Connection limits page: off on every server until the host switches it on, but on in this test game.
        this._context.PlugInManager.DeactivatePlugIn<MaximumConnectionsPerIpPlugIn>();

        await this.LogInFourAsync(JsonSerializer.Serialize(new LoginLimitsSettings()), i => ("203.0.113.110", $"computer-house-{i}")).ConfigureAwait(false);

        var entry = this.Store.ListRecent().Single();
        Assert.That((entry.Account, entry.ViolationType, entry.ActionTaken), Is.EqualTo(("login4", "IpLimit", AntiCheatEngine.LoggedOnlyAction)));
        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
    }

    /// <summary>
    /// Check 4: a family or a dormitory behind one address, clients which don't say their computer, and a second window
    /// within the limit are never flagged, also not when the other window was flagged for its attacks.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedAddressAndAllowedWindowsAreNotFlaggedAsync()
    {
        var limits = new LoginLimitsSettings { MaxWindowsPerIp = 3, MaxWindowsPerPc = 2 };
        for (var i = 0; i < 6; i++)
        {
            var neighbour = await this.CreatePlayerAsync($"home{i}", "203.0.113.50", $"computer-{i}").ConfigureAwait(false);
            var unknown = await this.CreatePlayerAsync($"unknown{i}", "203.0.113.50", null).ConfigureAwait(false);
            await this.CheckWindowsAsync(neighbour, limits).ConfigureAwait(false);
            await this.CheckWindowsAsync(unknown, limits).ConfigureAwait(false);
        }

        Assert.That(this.Store.ListPlayFlags(), Is.Empty, "an address is no computer");

        var robotic = await this.CreatePlayerAsync("robotic", "203.0.113.51", "computer-b").ConfigureAwait(false);
        await this.AttackAsync(robotic, this.Configuration.BotLikeSampleWindow + 1, _ => AttackMs).ConfigureAwait(false);
        var sibling = await this.CreatePlayerAsync("sibling", "203.0.113.51", "computer-b").ConfigureAwait(false);
        await this.CheckWindowsAsync(sibling, limits).ConfigureAwait(false);
        Assert.That(this.Store.ListPlayFlags().Select(f => f.Account), Is.EqualTo(new[] { "robotic" }));

        // Over the limit, the flag tells the host about the flagged window next to it.
        var third = await this.CreatePlayerAsync("third", "203.0.113.51", "computer-b").ConfigureAwait(false);
        await this.CheckWindowsAsync(third, limits).ConfigureAwait(false);
        Assert.That(this.Store.ListPlayFlags().Single(f => f.Account == "third").PcFlaggedPeers, Is.EqualTo(1));
    }

    /// <summary>Check 4: the host's own computer, an address exception and "no limit" are never over the limit.</summary>
    /// <param name="address">The address.</param>
    /// <param name="maxWindowsPerPc">The limit per computer.</param>
    /// <returns>The task.</returns>
    [TestCase("127.0.0.1", 1)]
    [TestCase("203.0.113.60", 1)]
    [TestCase("203.0.113.61", 0)]
    public async Task ExemptComputersAreNotFlaggedAsync(string address, int maxWindowsPerPc)
    {
        var limits = new LoginLimitsSettings
        {
            MaxWindowsPerPc = maxWindowsPerPc,
            ExemptHostPc = true,
            Exceptions = [new() { Ip = "203.0.113.60", Limit = 8 }],
        };
        for (var i = 0; i < 4; i++)
        {
            var player = await this.CreatePlayerAsync($"exempt{i}", address, "computer-c").ConfigureAwait(false);
            await this.CheckWindowsAsync(player, limits).ConfigureAwait(false);
        }

        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
    }

    /// <summary>Check 4: the windows of one computer count on every game server of the realm.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WindowsCountOnEveryGameServerAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        var loginServer = new Mock<ILoginServer>().Object;
        using var first = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), loginServer, serverId: 1);
        using var second = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), loginServer, serverId: 2);
        var limits = new LoginLimitsSettings { MaxWindowsPerPc = 1 };

        await this.CheckWindowsAsync(await CreatePlayerAsync(first, "server1", "203.0.113.70", "computer-d").ConfigureAwait(false), limits).ConfigureAwait(false);
        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
        await this.CheckWindowsAsync(await CreatePlayerAsync(second, "server2", "203.0.113.70", "computer-d").ConfigureAwait(false), limits).ConfigureAwait(false);

        Assert.That(this.Store.ListPlayFlags().Single().Account, Is.EqualTo("server2"));
    }

    /// <summary>Every check can be switched off, and all of them with the plug-in's own switch.</summary>
    /// <param name="wholePlugIn">Whether the plug-in's own switch is used.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SwitchedOffChecksFlagNobodyAsync(bool wholePlugIn)
    {
        this.Configuration.Enabled = !wholePlugIn;
        this.Configuration.DetectBotLikePlay = this.Configuration.DetectPacketFlood = wholePlugIn;
        this.Configuration.DetectUnattendedLoop = this.Configuration.DetectMultiWindowCorrelation = wholePlugIn;
        var limits = new LoginLimitsSettings { MaxWindowsPerPc = 1 };
        await this.CreatePlayerAsync("off1", "203.0.113.80", "computer-e").ConfigureAwait(false);
        var player = await this.CreatePlayerAsync("off2", "203.0.113.80", "computer-e").ConfigureAwait(false);

        await this.CheckWindowsAsync(player, limits).ConfigureAwait(false);
        await this.SendPacketsAsync(player, 200, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        await this.AttackAsync(player, AttacksIn(TimeSpan.FromMinutes(125)), _ => AttackMs).ConfigureAwait(false);

        Assert.That(this.Store.ListPlayFlags(), Is.Empty);
    }

    /// <summary>The game masters online are told in their language what happened, and that nobody was disconnected.</summary>
    /// <param name="culture">The game master's language.</param>
    /// <param name="signal">The signal's name.</param>
    /// <param name="note">The note.</param>
    /// <returns>The task.</returns>
    [TestCase("en", "Robotic attack rhythm", "not disconnected")]
    [TestCase("vi", "Nhịp đánh như máy", "không ngắt kết nối")]
    public async Task GameMastersAreToldInTheirLanguageAsync(string culture, string signal, string note)
    {
        var gameMaster = await PlayerTestHelper.CreatePlayerAsync(this._context).ConfigureAwait(false);
        gameMaster.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        gameMaster.Culture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        await this._context.AddPlayerAsync(gameMaster).ConfigureAwait(false);
        var messages = new List<string>();
        Mock.Get(gameMaster.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(m => m.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback<string, MessageType>((text, _) => messages.Add(text))
            .Returns(ValueTask.CompletedTask);

        var player = await this.CreatePlayerAsync("told").ConfigureAwait(false);
        await this.AttackAsync(player, this.Configuration.BotLikeSampleWindow + 1, _ => AttackMs).ConfigureAwait(false);

        // Besides "told1 entered the game", exactly one message.
        Assert.That(messages.Single(m => m.StartsWith('[')), Does.Contain("told1 (told)").And.Contain(signal).And.Contain(note));
    }

    /// <summary>A state file which can't be written doesn't stop the attack or the packet which raised the flag.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AFlagWhichCantBeSavedDoesntReachThePlayerAsync()
    {
        Directory.CreateDirectory(this._statePath);
        try
        {
            var player = await this.CreatePlayerAsync("nosave").ConfigureAwait(false);
            await this.AttackAsync(player, this.Configuration.BotLikeSampleWindow + 1, _ => AttackMs).ConfigureAwait(false);
            await this.SendPacketsAsync(player, 100, TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            this.AssertConnectedAndUnbanned(player);
        }
        finally
        {
            Directory.Delete(this._statePath, true);
        }
    }

    /// <summary>The review list keeps the newest flags up to its limit, drops what's older than 90 days, and survives a restart.</summary>
    [Test]
    public void TheReviewListIsBoundedAndSaved()
    {
        var now = Start.UtcDateTime;
        this.Store.RecordPlayFlag(CreateFlag("ancient", now.AddDays(-91)), 100);
        for (var i = 0; i < 25; i++)
        {
            this.Store.RecordPlayFlag(CreateFlag($"player{i}", now.AddMinutes(i)), 100);
        }

        Assert.That(this.Store.ListPlayFlags(), Has.Count.EqualTo(25), "the one of 91 days ago is gone");
        this.Store.RecordPlayFlag(CreateFlag("newest", now.AddHours(1)), 20);
        var flags = this.Store.ListPlayFlags();
        Assert.That(flags, Has.Count.EqualTo(20));
        Assert.That(flags[0].Account, Is.EqualTo("newest"));

        Assert.That(this.Store.DismissPlayFlag(flags[0].Id), Is.True);
        Assert.That(this.Store.DismissPlayFlag(flags[0].Id), Is.False);

        // What another start of the program reads.
        var saved = new HnmoStateStore(this._statePath).ReadSection<List<AntiCheatPlayFlagEntry>>("antiCheatPlayFlags", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.That(saved.Select(f => f.Account), Is.EquivalentTo(flags.Skip(1).Select(f => f.Account)));
    }

    /// <summary>A player who is flagged again after more than 90 days starts anew: the old flag doesn't come back.</summary>
    [Test]
    public void AnOldFlagDoesNotComeBackWithANewOne()
    {
        this.Store.RecordPlayFlag(CreateFlag("again", Start.UtcDateTime), 100);
        this.Store.RecordPlayFlag(CreateFlag("again", Start.UtcDateTime.AddDays(200)), 100);

        var flag = this.Store.ListPlayFlags().Single();
        Assert.That(flag.HitCount, Is.EqualTo(1));
        Assert.That(flag.FirstFlaggedAtUtc, Is.EqualTo(Start.UtcDateTime.AddDays(200)));
    }

    /// <summary>A flag older than 90 days is gone from the list and the file, also when nobody was flagged since.</summary>
    [Test]
    public void OldFlagsAreGoneWithoutANewOne()
    {
        this.Store.RecordPlayFlag(CreateFlag("early", Start.UtcDateTime), 100);
        this.Store.RecordPlayFlag(CreateFlag("late", Start.UtcDateTime.AddDays(1)), 100);

        this._clock.Advance(TimeSpan.FromDays(90));
        Assert.That(this.Store.ListPlayFlags(), Has.Count.EqualTo(2), "90 days are kept");

        this._clock.Advance(TimeSpan.FromHours(1));
        Assert.That(this.Store.ListPlayFlags().Select(f => f.Account), Is.EqualTo(new[] { "late" }));
        var saved = new HnmoStateStore(this._statePath).ReadSection<List<AntiCheatPlayFlagEntry>>("antiCheatPlayFlags", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.That(saved.Select(f => f.Account), Is.EqualTo(new[] { "late" }));
    }

    /// <summary>Flags raised at the same moment by several players are all kept.</summary>
    [Test]
    public void FlagsOfSeveralThreadsAreAllKept()
    {
        Parallel.For(0, 60, i => this.Store.RecordPlayFlag(CreateFlag($"player{i % 30}", Start.UtcDateTime), 100));

        var flags = this.Store.ListPlayFlags();
        Assert.That(flags, Has.Count.EqualTo(30));
        Assert.That(flags.Select(f => f.HitCount), Is.All.EqualTo(2));
    }

    /// <summary>Every realm keeps its own list, in its own save folder.</summary>
    [Test]
    public void EveryRealmHasItsOwnList()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-i224");
        var folder = new HnmoSaveFolder(Path.Combine(root, "save"), [Path.Combine(root, "server")], Path.Combine(root, "server"));
        var file = new AntiCheatConfiguration().FileName;
        var paths = HnmoSeasonInstance.AllSeasons.Select(s => HnmoStateStore.ResolveStateFilePath(file, folder, s.Key)).ToList();

        Assert.That(paths, Has.Count.EqualTo(4));
        Assert.That(paths, Is.Unique);
        Assert.That(paths.Select(Path.GetFileName), Is.All.EqualTo(HnmoStateStore.StateFileName));
    }

    private static int AttacksIn(TimeSpan time) => (int)(time.TotalMilliseconds / AttackMs);

    private static AntiCheatPlayFlagEntry CreateFlag(string account, DateTime utc) => new()
    {
        Account = account,
        Character = account,
        Signal = AntiCheatSignal.PacketFlood,
        LastFlaggedAtUtc = utc,
    };

    private static async Task<TestPlayFlagPlayer> CreatePlayerAsync(IGameContext context, string account, string address, string? machineId)
    {
        var player = new TestPlayFlagPlayer(context, address, machineId);
        var character = PlayerTestHelper.CreateCharacter(context);
        character.Name = account + "1";
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        player.Account = new Persistence.BasicModel.Account { LoginName = account };
        await context.AddPlayerAsync(player).ConfigureAwait(false);
        return player;
    }

    private AntiCheatPlugIn CreatePlugIn() => new(this._clock)
    {
        // The other anti-cheat checks are off: only the flags write into the file.
        Configuration = new AntiCheatConfiguration { Enabled = true, FileName = this._statePath, EnableAttackFrequencyCheck = false, EnableHitHackAgilityCheck = false },
    };

    private Task<TestPlayFlagPlayer> CreatePlayerAsync(string account, string address = "203.0.113.10", string? machineId = null)
        => CreatePlayerAsync(this._context, account, address, machineId);

    private void UsePlugInInTheGame()
    {
        var active = this._context.PlugInManager.GetActivePlugInsOf<IAttackSpeedCheckPlugIn>().OfType<AntiCheatPlugIn>().FirstOrDefault();
        if (active is null)
        {
            this._context.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackSpeedCheckPlugIn>(this._plugIn);
        }
        else
        {
            active.Configuration = this.Configuration;
        }
    }

    private async Task AttackAsync(Player player, int attacks, Func<int, double> intervalMs)
    {
        for (var i = 0; i < attacks; i++)
        {
            this._clock.Advance(TimeSpan.FromMilliseconds(intervalMs(i)));
            var args = new SpeedHackCheckEventArgs();
            await this._plugIn.AttackCheatCheckAsync(player, null, args).ConfigureAwait(false);
            if (args.IsCheatDetected)
            {
                Assert.Fail("A flag never drops an attack.");
            }
        }
    }

    private async Task SendPacketsAsync(Player player, int perSecond, TimeSpan duration)
    {
        for (var i = 0; i < perSecond * duration.TotalSeconds; i++)
        {
            await this._plugIn.RecordClientPacketAsync(player).ConfigureAwait(false);
            this._clock.Advance(TimeSpan.FromSeconds(1.0 / perSecond));
        }
    }

    /// <summary>Logs four players in, one after the other, with a login limits file; everybody has to stay connected.</summary>
    private async Task LogInFourAsync(string settings, Func<int, (string Address, string MachineId)> client)
    {
        var path = LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var before = File.Exists(path) ? await File.ReadAllTextAsync(path).ConfigureAwait(false) : null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, settings).ConfigureAwait(false);
            for (var i = 1; i <= 4; i++)
            {
                Assert.That(this.Store.ListRecent(), Is.Empty, $"before login {i}");
                var (address, machineId) = client(i);
                var player = await this.CreatePlayerAsync($"login{i}", address, machineId).ConfigureAwait(false);
                await this._plugIn.PlayerStateChangedAsync(player, PlayerState.LoginScreen, PlayerState.Authenticated).ConfigureAwait(false);
                this.AssertConnectedAndUnbanned(player);
            }
        }
        finally
        {
            File.Delete(path);
            if (before is not null)
            {
                await File.WriteAllTextAsync(path, before).ConfigureAwait(false);
            }
        }
    }

    private async Task CheckWindowsAsync(Player player, LoginLimitsSettings limits)
    {
        var usage = await this._plugIn.GetPcUsageAsync(player, limits).ConfigureAwait(false);
        await this._plugIn.EvaluateMultiWindowCorrelationAsync(player, usage).ConfigureAwait(false);
    }

    private void AssertConnectedAndUnbanned(Player player)
    {
        Assert.That(player.PlayerState.CurrentState.IsLoggedIn(), Is.True, "stays connected");
        Assert.That(player.Account!.State, Is.EqualTo(AccountState.Normal), "isn't banned");
        Assert.That(player.SelectedCharacter!.CharacterStatus, Is.EqualTo(CharacterStatus.Normal));
        var bans = new BanManagerService(HnmoPlayerStateRowStoreRegistry.GetBackend(this._statePath));
        Assert.That(bans.Search(null, null, activeOnly: false, Start.UtcDateTime).Total, Is.Zero, "no ban or mute was written");
    }

    private sealed class TestPlayFlagPlayer : Player, IHasIpAddress, IHasClientMachineId
    {
        public TestPlayFlagPlayer(IGameContext gameContext, string ipAddress, string? clientMachineId)
            : base(gameContext)
        {
            this.IpAddress = ipAddress;
            this.ClientMachineId = clientMachineId;
        }

        public string? IpAddress { get; }

        public string? ClientMachineId { get; }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private long _ticks = start.UtcTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref this._ticks), TimeSpan.Zero);

        public override long GetTimestamp() => Interlocked.Read(ref this._ticks);

        public void Advance(TimeSpan delta) => Interlocked.Add(ref this._ticks, delta.Ticks);
    }
}
