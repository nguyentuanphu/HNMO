// <copyright file="OfflineSessionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Offline;

using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for characters which go on without their players.</summary>
[TestFixture]
internal sealed class OfflineSessionTests
{
    private const string Name = "alice";

    private static readonly int[] OneStage = [2];
    private static readonly ConstantElement HelperMark = new(1);

    private readonly HashSet<string> _accounts = [];
    private PlayerWorld _world = null!;
    private MuHelperConfiguration _settings = null!;

    private OfflinePlayerManager Manager => this._world.OfflinePlayerManager;

    /// <summary>Makes a world with a login server which knows who is connected.</summary>
    [SetUp]
    public void SetUp()
    {
        this._accounts.Clear();
        this._world = new();
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._world.StoredValues.Add((Stats.Level, 100));
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MuHelperFeaturePlugIn>();
        this._settings = new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()!.Configuration!;
        this._settings.CostPerStage = OneStage;
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = x => this._accounts.Add((string)x[0]!);
        this._world.Servers.Answers[nameof(ILoginServer.LogOffAsync)] = x => this._accounts.Remove((string)x[0]!);
    }

    /// <summary>Everybody leaves, and nothing goes on.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var player in this.Manager.OfflinePlayers)
        {
            await this.Manager.StopAsync(player.AccountLoginName!).ConfigureAwait(false);
        }

        // Whoever has died waits for its return.
        this._world.Clock.Advance(10_000);
        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(5000, 5));
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>OFF-SESS-001: the character goes on where it was, and the account and its licensed place stay taken.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HandoffAsync()
    {
        var places = new Places(this._world);
        this._world.LicensedPlaces = places;
        var (player, views) = await this.EnterAsync().ConfigureAwait(false);
        var (character, settings) = (player.SelectedCharacter!, player.MuHelperSettings);
        this._world.Servers.TakeLog();
        await new OfflineLevelingChatCommandPlugIn().HandleCommandAsync(player, "/offlevel").ConfigureAwait(false);
        var offline = await this.WaitAsync().ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished));
        Assert.That(views.TakeLog(), Has.Some.Contains("goes on playing offline"));
        Assert.That(this._world.Servers.TakeLog().Where(x => x.Contains(Name, StringComparison.Ordinal) || x.EndsWith("fer Tester", StringComparison.Ordinal)), Is.EqualTo(new[] { $"LogOffAsync {Name} 3", $"TryLoginAsync {Name} 3", "transfer Tester" }));
        Assert.That(this._accounts, Is.EqualTo(new[] { Name }));
        Assert.That((offline.AccountLoginName, offline.SelectedCharacter!.Name, offline.CurrentMap, offline.Position), Is.EqualTo((Name, character.Name, this._world.FirstMap, new Point(100, 100))));
        Assert.That((offline.HuntingOrigin, offline.StartTimestamp, offline.RespawnAndContinue), Is.EqualTo((new Point(100, 100), this._world.Clock.UtcNow, false)));
        Assert.That((offline.MuHelperSettings, offline.PersistenceContext == player.PersistenceContext), Is.EqualTo((settings, false)));
        Assert.That((this.Manager.IsActive("ALICE"), this.Manager.IsActive("bob"), this.Manager.TryGetPlayer("bob", out _)), Is.EqualTo((true, false, false)));
        Assert.That(this.Manager.OfflinePlayers, Is.EqualTo(new[] { offline }));
    }

    /// <summary>Starts an <c>/offtrade</c> store, deducts fee, ignores offlevel Hub disable, and ends when expired.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OffTradeHandoffAndExpiryAsync()
    {
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, OfflineTradePlugIn>();
        this._world.PlugInManager.ActivatePlugIn<OfflineTradePlugIn>();
        var tradePlugIn = new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<OfflineTradePlugIn>()!;
        var tradeCfg = tradePlugIn.Configuration ??= new();
        tradeCfg.SafeZoneOnly = false;
        tradeCfg.OpenFeeZen = 100;
        tradeCfg.MaxDurationHours = 2;

        var (player, views) = await this.EnterAsync().ConfigureAwait(false);
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = new Model.ItemDefinition { Number = 0, Group = 0, Width = 1, Height = 1, Durability = 1 };
        item.Durability = 1;
        ShopPrice.Set(item, new(1234));
        Assert.That(await player.ShopStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        player.ShopStorage.StoreOpen = true;
        player.SelectedCharacter!.StoreName = "Gem Shop";

        await new OfflineTradeChatCommandPlugIn().HandleCommandAsync(player, "/offtrade").ConfigureAwait(false);
        var offline = await this.WaitAsync().ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished));
        Assert.That(views.TakeLog(), Has.Some.Contains("Offline trade started"));
        Assert.That(offline.IsOffTrade, Is.True);
        Assert.That(offline.Money, Is.EqualTo(400));
        Assert.That(offline.ShopStorage!.StoreOpen, Is.True);
        Assert.That(ShopPrice.Of(offline.ShopStorage.Items.Single())?.Amount, Is.EqualTo(1234));
        Assert.That(offline.OffTradeExpiresAtUtc, Is.EqualTo(offline.StartTimestamp + TimeSpan.FromHours(2)));

        Assert.That(await this.Manager.StopDisallowedOffLevelSessionsAsync(new Gate()).ConfigureAwait(false), Is.Zero);
        Assert.That(this.Manager.IsActive(Name), Is.True);

        this._world.Clock.Advance(7_205_000);
        Assert.That(() => this.Manager.IsActive(Name), Is.False.After(5000, 5));
    }

    /// <summary>What prevents the start. The player stays connected.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <param name="expected">A part of the text.</param>
    /// <returns>The task.</returns>
    [TestCase("gate", "(/offlevel) is disabled")]
    [TestCase("template", "couldn't be started")]
    [TestCase("character", "Choose a character")]
    [TestCase("map", "on a map")]
    [TestCase("dead", "must be alive")]
    [TestCase("helper", "Start the helper")]
    public async Task RefusalAsync(string reason, string expected)
    {
        var (player, views) = await this.EnterAsync(Name, isTemplate: reason == "template").ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        switch (reason)
        {
            case "gate":
                this._world.HubFeatureGate = new Gate();
                break;
            case "character":
                await player.RemoveFromGameAsync().ConfigureAwait(false);
                break;
            case "map":
                await player.WarpToAsync(new Model.ExitGate { Map = this._world.SecondMap.Definition, X1 = 90, X2 = 90, Y1 = 90, Y2 = 90 }).ConfigureAwait(false);
                break;
            case "dead":
                await player.KillInstantlyAsync().ConfigureAwait(false);
                break;
            case "helper":
                player.Attributes!.RemoveElement(HelperMark, Stats.IsMuHelperActive);
                break;
            default:
                break;
        }

        views.TakeLog();
        await new OfflineLevelingChatCommandPlugIn().HandleCommandAsync(player, "/offlevel").ConfigureAwait(false);
        Assert.That(() => views.Lines, Has.Some.Contains(expected).After(5000, 5));
        Assert.That(await this.Manager.StartAsync(player, Name).ConfigureAwait(false), Is.False);
        Assert.That((player.PlayerState.CurrentState.IsDisconnectedOrFinished(), this.Manager.IsActive(Name)), Is.EqualTo((false, false)));
    }

    /// <summary>The character of another account can't be started.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherAccountAsync()
    {
        var (player, _) = await this.EnterAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        Assert.That(await this.Manager.StartAsync(player, "bob").ConfigureAwait(false), Is.False);
        Assert.That(player.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.False);
    }

    /// <summary>The place and the level don't matter, and the character can have no settings.</summary>
    /// <param name="reason">What doesn't matter.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoLimitsAsync([Values("safe", "low", "high", "settings")] string reason)
    {
        var (player, _) = await this.EnterAsync().ConfigureAwait(false);
        switch (reason)
        {
            case "safe":
                await player.MoveAsync(new(5, 100)).ConfigureAwait(false);
                break;
            case "low":
                this._settings.MinLevel = 101;
                break;
            case "high":
                (this._settings.MinLevel, this._settings.MaxLevel) = (1, 99);
                break;
            default:
                player.MuHelperSettings = null;
                break;
        }

        Assert.That(await this.Manager.StartAsync(player, Name).ConfigureAwait(false), Is.True);
    }

    /// <summary>If somebody else gets the account, or the character can't come back, everything is free again.</summary>
    /// <param name="isTaken">Whether somebody else gets the account.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FailedStartAsync(bool isTaken)
    {
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner) = (provider, this._world.PersistenceContextProvider);
        this._world.PersistenceContextProvider = proxy;
        var places = new Places(this._world);
        this._world.LicensedPlaces = places;
        var (player, _) = await this.EnterAsync().ConfigureAwait(false);
        if (isTaken)
        {
            this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => false;
        }
        else
        {
            player.PlayerDisconnected += _ =>
            {
                player.Account!.Characters.Single().CurrentMap = null;
                return default;
            };
        }

        this._world.Servers.TakeLog();
        Assert.That(await this.Manager.StartAsync(player, Name).ConfigureAwait(false), Is.False);
        Assert.That((this.Manager.IsActive(Name), this._accounts.Count, this.Manager.OfflinePlayers.Count), Is.EqualTo((false, 0, 0)));
        string[] expected = isTaken ? [$"LogOffAsync {Name} 3", $"TryLoginAsync {Name} 3"] : [$"LogOffAsync {Name} 3", $"TryLoginAsync {Name} 3", "transfer Tester", "release Tester", $"LogOffAsync {Name} 3"];
        Assert.That(this._world.Servers.TakeLog().Where(x => x.Contains(Name, StringComparison.Ordinal) || x.Contains("Tester", StringComparison.Ordinal)), Is.EqualTo(expected));
        await player.DisposeAsync().ConfigureAwait(false);
        Assert.That(
            () => provider.Log.Count(x => x == nameof(IDisposable.Dispose)),
            Is.EqualTo(provider.Log.Count(x => x == nameof(IPersistenceContextProvider.CreateNewPlayerContext))).After(5000, 5));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>OFF-SESS-002: the player gets the character back with everything which it has earned.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TakeBackAsync()
    {
        this._world.LicensedPlaces = new Places(this._world);
        var offline = await this.StartAsync().ConfigureAwait(false);
        Assert.That(offline.TryAddMoney(250), Is.True);
        this._world.Servers.TakeLog();
        this._world.FreePlaces = 1;
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        var context = player.PersistenceContext;
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "login Ok" }));
        Assert.That(this._world.Servers.TakeLog().Where(x => !x.StartsWith("Player", StringComparison.Ordinal)), Is.EqualTo(new[] { "release Tester", $"LogOffAsync {Name} 3", $"TryLoginAsync {Name} 3" }));
        Assert.That((player.PersistenceContext != context, player.Account!.Characters.Single().Inventory!.Money), Is.EqualTo((true, 750)));
        Assert.That((this.Manager.IsActive(Name), offline.PlayerState.CurrentState, offline.CurrentMap), Is.EqualTo((false, PlayerState.Finished, (GameMap?)null)));
    }

    /// <summary>A wrong password doesn't end the character which goes on, but requirements are only checked after its end.</summary>
    /// <param name="reason">Why the login is refused.</param>
    /// <param name="expected">The answer.</param>
    /// <param name="goesOn">Whether the character goes on.</param>
    /// <returns>The task.</returns>
    [TestCase("password", "login InvalidPassword", true)]
    [TestCase("requirement", "login NoChargeInfo", false)]
    public async Task RefusedLoginAsync(string reason, string expected, bool goesOn)
    {
        var offline = await this.StartAsync().ConfigureAwait(false);
        if (reason == "requirement")
        {
            this._world.Requirements.Add(new Model.AttributeRequirement { Id = Guid.NewGuid(), Attribute = Stats.IsVip, MinimumValue = 1 });
        }

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, reason == "password" ? "wrong" : "right").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { expected }));
        Assert.That((this.Manager.IsActive(Name), offline.PlayerState.CurrentState.IsDisconnectedOrFinished(), this._accounts.Count), Is.EqualTo((goesOn, !goesOn, goesOn ? 1 : 0)));
    }

    /// <summary>A full server doesn't end the character on another server.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullServerAsync()
    {
        await this.StoreAsync().ConfigureAwait(false);
        this._accounts.Add(Name);
        this._world.FreePlaces = 0;
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        this._world.Servers.TakeLog();
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "login ServerIsFull" }));
        Assert.That(this._world.Servers.TakeLog(), Has.None.StartsWith(nameof(IEventPublisher.StopOfflineSessionAsync)));
    }

    /// <summary>OFF-SESS-003: another server ends the character, or doesn't answer in time.</summary>
    /// <param name="isStopped">Whether there was one on the other server.</param>
    /// <param name="seconds">After how many seconds the other server answers.</param>
    /// <param name="expected">The answer.</param>
    /// <returns>The task.</returns>
    [TestCase(true, 0, "login Ok")]
    [TestCase(false, 0, "login AccountAlreadyConnected")]
    [TestCase(true, 9, "login Ok")]
    [TestCase(true, 11, "login AccountAlreadyConnected")]
    public async Task OtherServerAsync(bool isStopped, int seconds, string expected)
    {
        await this.StoreAsync().ConfigureAwait(false);
        this._accounts.Add(Name);
        var answer = new TaskCompletionSource<bool>();
        this._world.Servers.Answers[nameof(IEventPublisher.StopOfflineSessionAsync)] = _ =>
        {
            if (seconds == 0)
            {
                Answer();
            }

            return answer.Task;
        };
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        var context = player.PersistenceContext;
        var login = new LoginAction().LoginAsync(player, Name, "right").AsTask();
        if (seconds > 0)
        {
            Assert.That(() => this._world.Clock.RunningDelays, Is.Not.Zero.After(5000, 1));
            await Task.Delay(30).ConfigureAwait(false);
        }

        for (var i = 1; i <= seconds; i++)
        {
            Assert.That(login.IsCompleted, Is.EqualTo(i > 10));
            this._world.Clock.Advance(1000);
            if (i == seconds)
            {
                Answer();
            }
            else if (i == 10)
            {
                await login.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
        }

        await login.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(this._world.Clock.RunningDelays, Is.Zero, "Nobody waits any more.");
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { expected }));
        Assert.That(player.PersistenceContext != context, Is.EqualTo(expected == "login Ok"));
        Assert.That(this._world.Servers.TakeLog().Count(x => x == $"StopOfflineSessionAsync 3 {Name}"), Is.EqualTo(1));

        void Answer()
        {
            if (isStopped)
            {
                this._accounts.Remove(Name);
            }

            answer.SetResult(isStopped);
        }
    }

    /// <summary>Only a start which fails has a message about it.</summary>
    /// <param name="isFree">Whether the login server lets the account in.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FailureMessageAsync(bool isFree)
    {
        var (player, views) = await this.EnterAsync().ConfigureAwait(false);
        var isAsked = false;
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ =>
        {
            isAsked = true;
            return isFree && this._accounts.Add(Name);
        };
        await new OfflineLevelingChatCommandPlugIn().HandleCommandAsync(player, "/offlevel").ConfigureAwait(false);
        Assert.That(() => isAsked, Is.True.After(5000, 5));
        if (isFree)
        {
            await this.WaitAsync().ConfigureAwait(false);
            await Task.Delay(50).ConfigureAwait(false);
        }
        else
        {
            Assert.That(() => views.Lines, Has.Some.Contains(PlayerMessage.OfflineLevelingFailed).After(5000, 5));
        }

        Assert.That(views.Lines.Count(x => x.Contains(PlayerMessage.OfflineLevelingFailed, StringComparison.Ordinal)), Is.EqualTo(isFree ? 0 : 1));
        Assert.That(this.Manager.IsActive(Name), Is.EqualTo(isFree));
    }

    /// <summary>Whoever ends it while it's just coming waits until it's there, and then it goes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopWhileComingAsync()
    {
        var (player, _) = await this.EnterAsync().ConfigureAwait(false);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ =>
        {
            this._accounts.Add(Name);
            return answer.Task;
        };
        var start = this.Manager.StartAsync(player, Name).AsTask();
        Assert.That(() => this._accounts, Has.Count.EqualTo(1).After(5000, 1));
        var stop = this.Manager.StopAsync(Name).AsTask();
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((start.IsCompleted, stop.IsCompleted), Is.EqualTo((false, false)));
        answer.SetResult(true);
        await stop.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That((this.Manager.IsActive(Name), this._accounts.Count), Is.EqualTo((false, 0)));
        await start.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    /// <summary>Everybody who ends it waits until the account is free, not only the first one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopTwiceAsync()
    {
        await this.StartAsync().ConfigureAwait(false);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        this._world.Servers.TakeLog();
        this._world.Servers.Answers[nameof(ILoginServer.LogOffAsync)] = _ => answer.Task;
        var stops = new[] { this.Manager.StopAsync(Name).AsTask(), this.Manager.StopAsync(Name).AsTask() };
        Assert.That(() => this._world.Servers.TakeLog(), Has.Some.StartsWith("LogOffAsync").After(5000, 5));
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(stops.Select(x => x.IsCompleted), Is.EqualTo(new[] { false, false }));
        answer.SetResult();
        await Task.WhenAll(stops).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(this.Manager.IsActive(Name), Is.False);
    }

    /// <summary>If the client goes at the same moment, the offline player waits until everything is saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClientLeavesAtStartAsync()
    {
        var (player, _) = await this.EnterAsync().ConfigureAwait(false);
        using var leaving = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        player.PlayerState.StateChanging += (_, args) =>
        {
            if (args.Next == PlayerState.Disconnected)
            {
                leaving.Set();
                goOn.Wait(TimeSpan.FromSeconds(10));
            }
        };
        var disconnect = Task.CompletedTask;
        this._world.Servers.TakeLog();
        this._world.HubFeatureGate = new CallGate(() =>
        {
            this._world.HubFeatureGate = null;
            disconnect = Task.Run(() => player.DisconnectAsync().AsTask());
            leaving.Wait(TimeSpan.FromSeconds(10));
        });
        var start = Task.Run(() => this.Manager.StartAsync(player, Name).AsTask());
        Assert.That(() => leaving.IsSet && this.Manager.IsActive(Name), Is.True.After(5000, 1));
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That((start.IsCompleted, this._world.Servers.TakeLog().Any(x => x.StartsWith("TryLogin", StringComparison.Ordinal))), Is.EqualTo((false, false)));
        goOn.Set();
        await disconnect.ConfigureAwait(false);
        Assert.That(await start.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.True);
        Assert.That(this.Manager.IsActive(Name), Is.True);
    }

    /// <summary>Whom something sends to another map at the entry gets there without a client.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SentAwayAtEntryAsync()
    {
        var (player, _) = await this.EnterAsync().ConfigureAwait(false);
var games = DispatchProxy.Create<IMiniGameManager, SendAway>();
        ((SendAway)games).Target = this._world.SecondMap;
        this._world.MiniGames = games;
        Assert.That(await this.Manager.StartAsync(player, Name).ConfigureAwait(false), Is.True);
        var offline = this.Manager.OfflinePlayers.Single();
        Assert.That((offline.CurrentMap, offline.Position, offline.HuntingOrigin), Is.EqualTo((this._world.SecondMap, new Point(100, 100), new Point(100, 100))));
    }

    /// <summary>The end waits for the current step, so that nothing changes after the save.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopWithinStepAsync()
    {
        await this.StartAsync().ConfigureAwait(false);
        using var inStep = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        this._world.HubFeatureGate = new CallGate(() =>
        {
            inStep.Set();
            goOn.Wait(TimeSpan.FromSeconds(10));
        });
        Assert.That(() => this._world.Clock.IsWaiting(500), Is.True.After(5000, 1));
        var step = Task.Run(() => this._world.Clock.Advance(500));
        Assert.That(() => inStep.IsSet, Is.True.After(5000, 1));
        var stop = Task.Run(() => this.Manager.StopAsync(Name).AsTask());
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That((stop.IsCompleted, this._accounts.Count), Is.EqualTo((false, 1)));
        goOn.Set();
        await step.ConfigureAwait(false);
        await stop.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(this._accounts, Is.Empty);
    }

    /// <summary>The side of the other server.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopForOtherServerAsync()
    {
        Assert.That(await this.Manager.StopForLoginOnOtherServerAsync(Name).ConfigureAwait(false), Is.False);
        var offline = await this.StartAsync().ConfigureAwait(false);
        Assert.That(await this.Manager.StopForLoginOnOtherServerAsync(Name).ConfigureAwait(false), Is.True);
        Assert.That((this._accounts.Count, offline.PlayerState.CurrentState.IsDisconnectedOrFinished()), Is.EqualTo((0, true)));
    }

    /// <summary>OFF-SESS-005: what the hub doesn't allow any more ends, but bots go on.</summary>
    /// <param name="isTold">Whether somebody tells it. Otherwise the next step notices it.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RevocationAsync(bool isTold)
    {
        await this.StartAsync().ConfigureAwait(false);
        await this.StartAsync("robot", true).ConfigureAwait(false);
        Assert.That(await this.Manager.StopDisallowedOffLevelSessionsAsync().ConfigureAwait(false), Is.Zero);
        Assert.That(await this.Manager.StopDisallowedOffLevelSessionsAsync(new Gate { Allowed = "ultimate-autoplay:offlevel" }).ConfigureAwait(false), Is.Zero);
        this._world.HubFeatureGate = new Gate();
        if (isTold)
        {
            Assert.That(await this.Manager.StopDisallowedOffLevelSessionsAsync().ConfigureAwait(false), Is.EqualTo(1));
        }
        else
        {
            await this.TickAsync().ConfigureAwait(false);
        }

        Assert.That(() => this.Manager.OfflinePlayers.Select(x => x.AccountLoginName), Is.EqualTo(new[] { "robot" }).After(5000, 5));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this.Manager.IsActive("robot"), Is.True);
    }

    /// <summary>The death is the end. The character is stored alive.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeathAsync()
    {
        var offline = await this.StartAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this.Manager.IsActive(Name), Is.True);
        await offline.KillInstantlyAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(() => this.Manager.IsActive(Name), Is.False.After(5000, 5));
        Assert.That(this._accounts, Is.Empty);
    }

    /// <summary>The helper costs the same as usual, but only after each interval. Who can't pay ends.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PaymentAsync()
    {
        this._settings.PayInterval = TimeSpan.FromSeconds(2);
        var offline = await this.StartAsync().ConfigureAwait(false);
        var money = new List<int>();
        for (var i = 0; i < 9; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
            money.Add(offline.Money);
        }

        Assert.That(money, Is.EqualTo(new[] { 500, 500, 500, 300, 300, 300, 300, 100, 100 }));
        for (var i = 0; i < 3; i++)
        {
            await this.TickAsync(i == 2).ConfigureAwait(false);
        }

        Assert.That(() => this.Manager.IsActive(Name), Is.False.After(5000, 5));
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        Assert.That((await context.GetAccountByLoginNameAsync(Name).ConfigureAwait(false))!.Characters.Single().Inventory!.Money, Is.EqualTo(100));
    }

    /// <summary>Also the smallest price is paid.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SmallestPaymentAsync()
    {
        (this._settings.CostPerStage, this._settings.PayInterval) = ([1], TimeSpan.FromSeconds(1));
        var offline = await this.StartAsync().ConfigureAwait(false);
        offline.Attributes![Stats.Level] = 1;
        for (var i = 0; i < 2; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
        }

        Assert.That(offline.Money, Is.EqualTo(499));
    }

    /// <summary>What costs nothing goes on (unlike the helper of the client), and bots never pay.</summary>
    /// <param name="cost">The price per level.</param>
    /// <param name="seconds">The seconds between two payments.</param>
    /// <param name="isBot">Whether it's a bot.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 1, false)]
    [TestCase(2, 0, false)]
    [TestCase(2, 1, true)]
    public async Task FreeAsync(int cost, int seconds, bool isBot)
    {
        (this._settings.CostPerStage, this._settings.PayInterval) = ([cost], TimeSpan.FromSeconds(seconds));
        var offline = await this.StartAsync(Name, isBot).ConfigureAwait(false);
        for (var i = 0; i < 10; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
        }

        Assert.That((this.Manager.IsActive(Name), offline.Money), Is.EqualTo((true, 500)));
    }

    /// <summary>After 20 failures in a row, it ends. A good step in between begins the count anew.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailuresAsync()
    {
        var gate = new Gate { Allowed = "ultimate-autoplay:offlevel" };
        this._world.HubFeatureGate = gate;
        await this.StartAsync().ConfigureAwait(false);
        foreach (var count in new[] { 19, 19 })
        {
            gate.IsFailing = true;
            for (var i = 0; i < count; i++)
            {
                await this.TickAsync().ConfigureAwait(false);
            }

            gate.IsFailing = false;
            await this.TickAsync().ConfigureAwait(false);
        }

        Assert.That((this.Manager.IsActive(Name), this._world.Logger.Errors.Count), Is.EqualTo((true, 38)));
        gate.IsFailing = true;
        for (var i = 0; i < 20; i++)
        {
            await this.TickAsync(i == 19).ConfigureAwait(false);
        }

        Assert.That(() => this.Manager.IsActive(Name), Is.False.After(5000, 5));
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(58));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>If somebody else disconnects it, for example the host, the account is free, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task KickAsync()
    {
        this._world.LicensedPlaces = new Places(this._world);
        var offline = await this.StartAsync().ConfigureAwait(false);
        this._world.Servers.TakeLog();
        await offline.DisconnectAsync().ConfigureAwait(false);
        Assert.That((this.Manager.IsActive(Name), this._accounts.Count), Is.EqualTo((false, 0)));
        await this.Manager.StopAsync(Name).ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog().Where(x => !x.StartsWith("Player", StringComparison.Ordinal)), Is.EqualTo(new[] { "release Tester", $"LogOffAsync {Name} 3" }));
    }

    /// <summary>In each step it repairs first. An effect ends the step; otherwise it heals, takes what lies around, and goes back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StepsAsync()
    {
        var settings = DispatchProxy.Create<IMuHelperSettings, OfflineTestBase.Choice>();
        foreach (var (name, value) in new (string, object)[]
        {
            (nameof(IMuHelperSettings.RepairItem), true), (nameof(IMuHelperSettings.BuffSkill0Id), 27), (nameof(IMuHelperSettings.BuffOnDuration), true),
            (nameof(IMuHelperSettings.AutoHeal), true), (nameof(IMuHelperSettings.HealThresholdPercent), 101), (nameof(IMuHelperSettings.PickAllItems), true),
            (nameof(IMuHelperSettings.ObtainRange), 5), (nameof(IMuHelperSettings.ReturnToOriginalPosition), true), (nameof(IMuHelperSettings.HuntingRange), 6),
        })
        {
            ((OfflineTestBase.Choice)settings).Values[name] = value;
        }

        this._world.StoredValues.Add((Stats.CurrentMana, 100));
        var offline = await this.StartAsync(settings: settings).ConfigureAwait(false);
        foreach (var (number, type, attribute) in new[] { (27, SkillType.Buff, Stats.DefenseBase), (26, SkillType.Regeneration, Stats.CurrentHealth) })
        {
            var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = (short)number, Duration = ModelBuilder.PowerUp(attribute, 60).Boost };
            effect.PowerUpDefinitions.Add(ModelBuilder.PowerUp(attribute, 5));
            var skill = new Model.Skill { Id = Guid.NewGuid(), Number = (short)number, Name = "skill", SkillType = type, Range = 4, MagicEffectDef = effect };
            this._world.Configuration.Skills.Add(skill);
            offline.SkillList!.Learn(skill);
        }

        var kind = ModelBuilder.Definition([2]);
        (kind.Durability, kind.IsRepairable, kind.Value) = (100, true, 10);
        kind.QualifiedCharacters.Add(this._world.Class);
        var helm = ModelBuilder.Item(kind);
        helm.Durability = 50;
        Assert.That(await offline.Inventory!.AddItemAsync(2, helm).ConfigureAwait(false), Is.True);
        var potion = ModelBuilder.Definition([]);
        (potion.Width, potion.Height) = (1, 1);
        var drop = new DroppedItem(new TemporaryItem { Definition = potion, Durability = 1 }, new(105, 100), this._world.FirstMap, TimeSpan.FromHours(1), null, this._world.Clock);
        await this._world.FirstMap.AddAsync(drop).ConfigureAwait(false);
        offline.Inventory.ItemStorage.Money = 1_000_000;
        offline.Attributes![Stats.CurrentHealth] = 50;

        await this.TickAsync().ConfigureAwait(false);
        Assert.That((helm.Durability, offline.MagicEffectList.HasEffect(27), offline.Attributes[Stats.CurrentHealth], offline.IsWalking), Is.EqualTo((100d, true, 50f, false)));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((offline.Attributes[Stats.CurrentHealth], offline.IsWalking), Is.EqualTo((55f, true)));
        var farthest = 100;
        for (var i = 0; i < 40; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
            await Task.Delay(5).ConfigureAwait(false);
            farthest = Math.Max(farthest, offline.Position.X);
        }

        await this.Manager.StopAsync(Name).ConfigureAwait(false);
        Assert.That((farthest, this._world.FirstMap.GetDrop(drop.Id), MovementHandler.GetDistance(offline.Position, offline.HuntingOrigin)), Is.EqualTo((105, (MapDrop?)null, 0)));
    }

    /// <summary>In one step, it can take life from a monster and attack it. While it goes back, it doesn't fight.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FightAsync()
    {
        var settings = DispatchProxy.Create<IMuHelperSettings, OfflineTestBase.Choice>();
        foreach (var (name, value) in new (string, object)[]
        {
            (nameof(IMuHelperSettings.BasicSkillId), 1), (nameof(IMuHelperSettings.UseDrainLife), true), (nameof(IMuHelperSettings.HealThresholdPercent), 100),
            (nameof(IMuHelperSettings.HuntingRange), 6), (nameof(IMuHelperSettings.ReturnToOriginalPosition), true),
        })
        {
            ((OfflineTestBase.Choice)settings).Values[name] = value;
        }

        this._world.StoredValues.Add((Stats.CurrentMana, 100));
        var offline = await this.StartAsync(settings: settings).ConfigureAwait(false);
        foreach (var (number, cost) in new[] { (1, 1), (214, 10) })
        {
            var skill = new Model.Skill { Id = Guid.NewGuid(), Number = (short)number, Name = "skill", SkillType = SkillType.DirectHit, Range = 6, AttackDamage = 1 };
            skill.ConsumeRequirements.Add(ModelBuilder.Requirement(Stats.CurrentMana, cost));
            this._world.Configuration.Skills.Add(skill);
            offline.SkillList!.Learn(skill);
        }

        var kind = MonsterAttributeTests.CreateDefinition((Stats.Level, 1), (Stats.MaximumHealth, 1_000_000));
        (kind.MoveDelay, kind.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        using var monster = new Monster(new Model.MonsterSpawnArea { X1 = 103, X2 = 103, Y1 = 100, Y2 = 100 }, kind, this._world.FirstMap, this._world.Realm, clock: this._world.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);
        offline.Attributes![Stats.CurrentHealth] = 1;
        var mana = offline.Attributes[Stats.CurrentMana];
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(mana - offline.Attributes[Stats.CurrentMana], Is.EqualTo(11));
        await offline.MoveAsync(new(109, 100)).ConfigureAwait(false);
        offline.Attributes[Stats.CurrentHealth] = offline.Attributes[Stats.MaximumHealth];
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((mana - offline.Attributes[Stats.CurrentMana], offline.IsWalking), Is.EqualTo((11f, true)));
        await this.Manager.StopAsync(Name).ConfigureAwait(false);
    }

    /// <summary>It keeps the place in the party as long as it plays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartyAsync()
    {
        var (friend, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await using var friendGone = friend.ConfigureAwait(false);
        var (other, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await using var otherGone = other.ConfigureAwait(false);
        var (player, _) = await this.EnterAsync().ConfigureAwait(false);
        var party = this._world.PartyManager.CreateParty(player, friend)!;
        Assert.That(party.Add(other), Is.True);
        var plugIn = new PartyAutoRejoinPlugIn();
        this._world.FirstMap.ObjectAdded += e => plugIn.ObjectAddedToMapAsync(this._world.FirstMap, e.Item);
        Assert.That(await this.Manager.StartAsync(player, Name).ConfigureAwait(false), Is.True);
        Assert.That(this.Manager.TryGetPlayer(Name, out var offline), Is.True);
        Assert.That(party.PartyList, Is.EqualTo(new Player[] { offline!, friend, other }));
        Assert.That((party.PartyMaster, offline!.Party), Is.EqualTo((offline, party)));
        await this.Manager.StopAsync(Name).ConfigureAwait(false);
        Assert.That(party.PartyList, Is.EqualTo(new[] { friend, other }));
    }

    /// <summary>A running game knows it as one of its players, and ends it with everybody else. Points for the time of play need a setting.</summary>
    /// <param name="isIncluded">Whether it gets points.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task GameEndAsync(bool isIncluded)
    {
        await this.StoreAsync().ConfigureAwait(false);
        this._world.Configuration.Maps.Add((Model.GameMapDefinition)this._world.FirstMap.Definition);
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, CashShopFeaturePlugIn>();
        this._world.Configuration.CashShopConfiguration = new Model.CashShopConfiguration { Id = Guid.NewGuid() };
        var game = new ServerGame(this._world, 3, RealmKind.SeasonSix);
        await using var gone = game.ConfigureAwait(false);
        var views = new PlayerViews();
        var player = new Player(game, views);
        views.Player = player;
        Assert.That(game.TryAddPlayer(player), Is.True);
        await this.EnterAsync(player, Name).ConfigureAwait(false);
        Assert.That(await game.OfflinePlayerManager.StartAsync(player, Name).ConfigureAwait(false), Is.True);
        Assert.That(await game.GetPlayersAsync().ConfigureAwait(false), Is.EqualTo(game.OfflinePlayerManager.OfflinePlayers));
        var points = new GoblinPointsForPlayTimePlugIn { Configuration = new() { IncludeOfflineLeveling = isIncluded } };
        await points.ExecuteTaskAsync(game).ConfigureAwait(false);
        this._world.Clock.Advance(3_600_000);
        await points.ExecuteTaskAsync(game).ConfigureAwait(false);
        var account = game.OfflinePlayerManager.OfflinePlayers.Single().Account!;
        Assert.That(() => account.GoblinPoints, Is.EqualTo(isIncluded ? 10 : 0).After(isIncluded ? 5000 : 100, 5));
        await game.DisposeAsync().ConfigureAwait(false);
        Assert.That(() => game.OfflinePlayerManager.IsActive(Name), Is.False.After(5000, 5));
        Assert.That(this._accounts, Is.Empty);
    }

    /// <summary>Nobody asks who can't answer.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnattendedAsync()
    {
        var offline = await this.StartAsync().ConfigureAwait(false);
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(player, offline).ConfigureAwait(false), Is.False);
        Assert.That(this._world.DuelRules.IsUnattended(offline), Is.True);
        Assert.That(this._world.DuelRules.IsUnattended(player), Is.False);
    }

    /// <summary>Lets the time go on by one step.</summary>
    private async Task TickAsync(bool isLast = false)
    {
        Assert.That(() => this._world.Clock.IsWaiting(500), Is.True.After(5000, 1));
        this._world.Clock.Advance(500);
        if (!isLast)
        {
            Assert.That(() => this._world.Clock.IsWaiting(500) || !this.Manager.IsActive(Name), Is.True.After(5000, 1));
        }

        await Task.Yield();
    }

    private async Task<OfflinePlayer> StartAsync(string name = Name, bool isBot = false, IMuHelperSettings? settings = null)
    {
        var (player, _) = await this.EnterAsync(name, isBot).ConfigureAwait(false);
        player.MuHelperSettings = settings ?? player.MuHelperSettings;
        Assert.That(await this.Manager.StartAsync(player, name).ConfigureAwait(false), Is.True);
        Assert.That(this.Manager.TryGetPlayer(name, out var result), Is.True);
        return result!;
    }

    private async Task<OfflinePlayer> WaitAsync()
    {
        Assert.That(() => this.Manager.OfflinePlayers.Any(x => x.StartTimestamp != default), Is.True.After(5000, 5));
        await Task.Yield();
        return this.Manager.OfflinePlayers.Single();
    }

    private async Task<(Player Player, PlayerViews Views)> ConnectAsync()
    {
        var views = new PlayerViews();
        var player = new Player(this._world, views, this._world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (player, views);
    }

    private async Task<(Player Player, PlayerViews Views)> EnterAsync(string name = Name, bool isBot = false, bool isTemplate = false)
    {
        await this.StoreAsync(name, isBot, isTemplate).ConfigureAwait(false);
        var views = new PlayerViews();
        var player = new Player(this._world, views, this._world.Random);
        views.Player = player;
        await this.EnterAsync(player, name).ConfigureAwait(false);
        views.TakeLog();
        return (player, views);
    }

    private async Task EnterAsync(Player player, string name)
    {
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, name, "right").ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(await player.EnterWorldAsync(player.Account!.Characters.Single()).ConfigureAwait(false), Is.True);
        player.MuHelperSettings = DispatchProxy.Create<IMuHelperSettings, Settings>();
        player.Attributes!.AddElement(HelperMark, Stats.IsMuHelperActive);
    }

    private async Task StoreAsync(string name = Name, bool isBot = false, bool isTemplate = false)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var account = context.CreateNew<Account>();
        (account.LoginName, account.PasswordHash, account.IsBot, account.IsTemplate) = (name, BCrypt.Net.BCrypt.HashPassword("right", 4), isBot, isTemplate);
        var character = this._world.Character();
        character.Inventory!.Money = 500;
        account.Characters.Add(character);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>Settings with only default values.</summary>
    internal class Settings : DispatchProxy
    {
        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod!.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }

    /// <summary>No mini games, but whoever is asked for a running one goes to another map.</summary>
    internal class SendAway : DispatchProxy
    {
        /// <summary>Gets or sets where they go.</summary>
        public GameMap? Target { get; set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod!.Name == nameof(IMiniGameManager.TryRejoinAsync)
                ? ((Player)args![0]!).WarpToAsync(PlayerWorld.Gate(this.Target!, 100, 100, 100, 100))
                : targetMethod.Invoke(NoMiniGames.Instance, args);
    }

    private sealed class Gate : IHubFeatureGate
    {
        public string? Allowed { get; init; }

        public bool IsFailing { get; set; }

        public bool IsAllowed(string feature) => this.IsFailing ? throw new InvalidOperationException("The hub is away.") : feature == this.Allowed;
    }

    /// <summary>Allows everything, but does something before.</summary>
    private sealed class CallGate(Action before) : IHubFeatureGate
    {
        public bool IsAllowed(string feature)
        {
            before();
            return true;
        }
    }

    /// <summary>Writes into the same log as the login server.</summary>
    private sealed class Places(PlayerWorld world) : ILicensedPlaces
    {
        public void TransferToOffline(Player player, OfflinePlayer offlinePlayer) => world.Servers.Log.Add("transfer Tester");

        public void Release(Player player) => world.Servers.Log.Add("release Tester");
    }
}
