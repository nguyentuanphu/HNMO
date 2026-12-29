// <copyright file="LoginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for logins, logouts and the reports of the client.</summary>
[TestFixture]
internal sealed class LoginTests
{
    private const string Name = "hero01";

    private static readonly Model.ItemDefinition Kind = new() { Id = Guid.NewGuid(), Name = "thing" };

    private PlayerWorld _world = null!;

    /// <summary>Stores an account.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new();
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        await this.StoreAsync(_ => { }).ConfigureAwait(false);
    }

    /// <summary>The state of the account and the password decide. A wrong password doesn't tell about the state.</summary>
    /// <param name="state">The state of the account.</param>
    /// <param name="name">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="expected">The answer to the client.</param>
    [TestCase(AccountState.Normal, Name, "right", LoginResult.Ok)]
    [TestCase(AccountState.GameMaster, Name, "right", LoginResult.Ok)]
    [TestCase(AccountState.Normal, Name, "wrong", LoginResult.InvalidPassword)]
    [TestCase(AccountState.Normal, "nobody", "right", LoginResult.InvalidPassword)]
    [TestCase(AccountState.Banned, Name, "right", LoginResult.AccountBlocked)]
    [TestCase(AccountState.Banned, Name, "wrong", LoginResult.InvalidPassword)]
    [TestCase(AccountState.TemporarilyBanned, Name, "right", LoginResult.TemporaryBlocked)]
    public async Task PasswordAsync(AccountState state, string name, string password, LoginResult expected)
    {
        await this.StoreAsync(x => x.State = state).ConfigureAwait(false);
        var rules = new Rules();
        this._world.LoginRules = rules;
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, name, password).ConfigureAwait(false);
        var isIn = expected == LoginResult.Ok;
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {expected}" }));
        Assert.That((player.Account?.LoginName, player.PlayerState.CurrentState), Is.EqualTo((isIn ? Name : null, isIn ? PlayerState.Authenticated : PlayerState.LoginScreen)));
        Assert.That(rules.Attempts, Is.EqualTo(new[] { $"{name} {expected != LoginResult.InvalidPassword}" }));
        Assert.That(this._world.Servers.TakeLog(), Is.EqualTo(isIn ? new[] { $"TryLoginAsync {Name} 3" } : []));
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Length.EqualTo(isIn ? 0 : 1));
    }

    /// <summary>The rules of HNMO come before the password.</summary>
    /// <param name="isLocked">Whether there were too many wrong passwords.</param>
    /// <param name="expected">The answer.</param>
    [TestCase(true, LoginResult.ConnectionClosed3Fails)]
    [TestCase(false, LoginResult.ConnectionError)]
    public async Task RulesAsync(bool isLocked, LoginResult expected)
    {
        var rules = new Rules { IsClosed = isLocked, Refusal = LoginResult.ConnectionError };
        this._world.LoginRules = rules;
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {expected}" }));
        Assert.That((rules.Attempts.Count, this._world.Servers.Log.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>The server can ask for something which the account has. Whoever had it once gets another answer, and the account is free again.</summary>
    /// <param name="grants">What the account has: the value and the seconds which are left, or only the value if it has it for good.</param>
    /// <param name="state">The state of the account.</param>
    /// <param name="isTemplate">Whether it's a template.</param>
    /// <param name="expected">The answer.</param>
    [TestCase("", AccountState.Normal, false, LoginResult.NoChargeInfo)]
    [TestCase("", AccountState.Normal, true, LoginResult.NoChargeInfo)]
    [TestCase("", AccountState.GameMaster, false, LoginResult.Ok)]
    [TestCase("", AccountState.GameMasterInvisible, false, LoginResult.Ok)]
    [TestCase("1:60", AccountState.Normal, false, LoginResult.NoChargeInfo)]
    [TestCase("2:60", AccountState.Normal, false, LoginResult.Ok)]
    [TestCase("2:60", AccountState.Normal, true, LoginResult.Ok)]
    [TestCase("1:60,3:60", AccountState.Normal, false, LoginResult.Ok)]
    [TestCase("1:60,1:60", AccountState.Normal, false, LoginResult.Ok)]
    [TestCase("1:60,1:-1", AccountState.Normal, false, LoginResult.SubscriptionTermOver)]
    [TestCase("2", AccountState.Normal, false, LoginResult.Ok)]
    [TestCase("1", AccountState.Normal, false, LoginResult.NoChargeInfo)]
    [TestCase("1,1:60", AccountState.Normal, false, LoginResult.Ok)]
    [TestCase("1,1:-1", AccountState.Normal, false, LoginResult.SubscriptionTermOver)]
    [TestCase("2:-1", AccountState.Normal, false, LoginResult.SubscriptionTermOver)]
    [TestCase("2:-1,2:60", AccountState.Normal, false, LoginResult.Ok)]
    public async Task RequirementAsync(string grants, AccountState state, bool isTemplate, LoginResult expected)
    {
        var attribute = ModelBuilder.Stored(Stats.IsVip);
        this._world.Requirements.Add(new Model.AttributeRequirement { Attribute = attribute, MinimumValue = 2 });
        using (var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration))
        {
            var account = await context.GetAccountByLoginNameAsync(Name).ConfigureAwait(false);
            (account!.State, account.IsTemplate) = (state, isTemplate);
            foreach (var grant in grants.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':')))
            {
                if (grant.Length == 1)
                {
                    account.Attributes.Add(context.CreateNew<StatAttribute>(attribute, float.Parse(grant[0], System.Globalization.CultureInfo.InvariantCulture)));
                    continue;
                }

                var stored = context.CreateNew<AccountAttributeGrant>();
                (stored.Attribute, stored.Value, stored.ValidUntil) = (attribute, int.Parse(grant[0], System.Globalization.CultureInfo.InvariantCulture), this._world.Clock.UtcNow.AddSeconds(int.Parse(grant[1], System.Globalization.CultureInfo.InvariantCulture)));
                account.AttributeGrants.Add(stored);
            }

            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {expected}" }));
        Assert.That(
            this._world.Servers.TakeLog(),
            Is.EqualTo(isTemplate ? [] : expected == LoginResult.Ok ? new[] { $"TryLoginAsync {Name} 3" } : [$"TryLoginAsync {Name} 3", $"LogOffAsync {Name} 3"]));
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog(), Has.Length.EqualTo(!isTemplate && expected == LoginResult.Ok ? 1 : 0));
    }

    /// <summary>Without a free place nobody gets in. The place which was kept for the login is free again afterwards.</summary>
    /// <param name="places">The free places.</param>
    /// <param name="password">The password.</param>
    /// <param name="expected">The answer.</param>
    [TestCase(0, "right", LoginResult.ServerIsFull)]
    [TestCase(0, "wrong", LoginResult.InvalidPassword)]
    [TestCase(1, "right", LoginResult.Ok)]
    public async Task PlaceAsync(int places, string password, LoginResult expected)
    {
        this._world.FreePlaces = places;
        var during = -1;
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => (during = this._world.FreePlaces) >= 0;
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, password).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {expected}" }));
        Assert.That((during, this._world.FreePlaces), Is.EqualTo((expected == LoginResult.Ok ? 0 : -1, places)));
    }

    /// <summary>A blocked account can't log in until the end of the block. A second block changes nothing before that.</summary>
    [Test]
    public async Task BlockAsync()
    {
        var now = this._world.Clock.UtcNow;
        await this._world.AccountBlocks.AddAsync("HERO01", new("Reason", "Lý do", "Host", now.AddMinutes(5)), now).ConfigureAwait(false);
        await this._world.AccountBlocks.AddAsync(Name, new("Other", "Khác", "Host", null), now).ConfigureAwait(false);
        Assert.That(await LogInAsync().ConfigureAwait(false), Is.EqualTo("notice|login TemporaryBlocked"));
        this._world.Clock.Advance(299_999);
        Assert.That(await LogInAsync().ConfigureAwait(false), Is.EqualTo("notice|login TemporaryBlocked"));
        this._world.Clock.Advance(1);
        Assert.That(await LogInAsync().ConfigureAwait(false), Is.EqualTo("login Ok"));
        await this._world.AccountBlocks.AddAsync(Name, new("Other", "Khác", "Host", null), this._world.Clock.UtcNow).ConfigureAwait(false);
        Assert.That(await LogInAsync().ConfigureAwait(false), Is.EqualTo("notice|login AccountBlocked"));

        async Task<string> LogInAsync()
        {
            var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
            await using var gone = player.ConfigureAwait(false);
            await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
            return string.Join('|', views.TakeLog().Select(x => x.StartsWith("notice", StringComparison.Ordinal) ? "notice" : x));
        }
    }

    /// <summary>The account comes before the address, and that before the device. The notice belongs to the first one.</summary>
    /// <param name="kinds">What is blocked.</param>
    /// <param name="expected">The kind in the notice.</param>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    [TestCase(new[] { BlockKind.Device, BlockKind.Address, BlockKind.Account }, "Account", LoginResult.TemporaryBlocked)]
    [TestCase(new[] { BlockKind.Device, BlockKind.Address }, "Address", LoginResult.AccountBlocked)]
    [TestCase(new[] { BlockKind.Device }, "Device", LoginResult.TemporaryBlocked)]
    [TestCase(new[] { BlockKind.AccountMute, BlockKind.Character, BlockKind.CharacterMute }, null, LoginResult.Ok)]
    public async Task BlockOrderAsync(BlockKind[] kinds, string? expected, LoginResult result)
    {
        var now = this._world.Clock.UtcNow;
        foreach (var kind in kinds)
        {
            var name = kind switch { BlockKind.Address => "1.2.3.4", BlockKind.Device => "PC", _ => Name };
            await this._world.AccountBlocks.AddAsync(name, new("Reason", "Lý do", "Host", kind == BlockKind.Address ? null : now.AddMinutes(5)) { Kind = kind }, now).ConfigureAwait(false);
        }

        var views = new PlayerViews();
        var player = new ComputerPlayer(this._world, views);
        await using var gone = player.ConfigureAwait(false);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        var log = views.TakeLog();
        Assert.That(log[^1], Is.EqualTo($"login {result}"));
        Assert.That(log[..^1], expected is null ? Is.Empty : Has.One.StartsWith($$"""notice {"kind":"{{expected}}","reasonEn":"Reason","reasonVi":"Lý do","end":"""));
    }

    /// <summary>A stored ban for some time ends with the last block. One for ever doesn't.</summary>
    /// <param name="state">The stored state.</param>
    /// <param name="minutes">The minutes until the end of the block; 0 if there is none, and -1 if there is no block.</param>
    /// <param name="expected">What the client gets.</param>
    /// <returns>The task.</returns>
    [TestCase(AccountState.TemporarilyBanned, -1, "login TemporaryBlocked")]
    [TestCase(AccountState.TemporarilyBanned, 5, "login Ok")]
    [TestCase(AccountState.TemporarilyBanned, 6, "notice|login TemporaryBlocked")]
    [TestCase(AccountState.TemporarilyBanned, 0, "notice|login AccountBlocked")]
    [TestCase(AccountState.Banned, 5, "login AccountBlocked")]
    [TestCase(AccountState.Banned, 6, "notice|login AccountBlocked")]
    public async Task StoredStateAsync(AccountState state, int minutes, string expected)
    {
        await this.StoreAsync(x => x.State = state).ConfigureAwait(false);
        var now = this._world.Clock.UtcNow;
        if (minutes >= 0)
        {
            await this._world.AccountBlocks.AddAsync(Name, new("Reason", "Lý do", "Host", minutes == 0 ? null : now.AddMinutes(minutes)), now).ConfigureAwait(false);
        }

        this._world.Clock.Advance(5 * 60_000);
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        Assert.That(string.Join('|', views.TakeLog().Select(x => x.StartsWith("notice", StringComparison.Ordinal) ? "notice" : x)), Is.EqualTo(expected));
    }

    /// <summary>Nobody gets in if the list of the blocks can't be read.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoBlockListAsync()
    {
        this._world.AccountBlocks = null!;
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "login ConnectionError" }));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>The account is taken at the login server until the player is saved.</summary>
    [Test]
    public async Task SessionAsync()
    {
        var (player, _) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        this._world.Servers.TakeLog();
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog(), Is.EqualTo(new[] { $"LogOffAsync {Name} 3" }));
    }

    /// <summary>A second login waits for one which is just leaving, but only 10 seconds.</summary>
    /// <param name="isLeaving">Whether the other one is leaving.</param>
    /// <param name="attempts">After how many attempts the account is free.</param>
    /// <param name="expected">The answer.</param>
    /// <param name="waits">How often the login waits.</param>
    [TestCase(false, 2, LoginResult.AccountAlreadyConnected, 0)]
    [TestCase(true, 3, LoginResult.Ok, 2)]
    [TestCase(true, 51, LoginResult.Ok, 50)]
    [TestCase(true, 52, LoginResult.AccountAlreadyConnected, 50)]
    public async Task OtherSessionAsync(bool isLeaving, int attempts, LoginResult expected, int waits)
    {
        var (other, _) = await this.ConnectAsync().ConfigureAwait(false);
        await using var otherGone = other.ConfigureAwait(false);
        await new LoginAction().LoginAsync(other, Name, "right").ConfigureAwait(false);
        this._world.Players.Add(other);
        if (isLeaving)
        {
            await other.DisconnectAsync().ConfigureAwait(false);
        }

        var asked = 0;
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ =>
        {
            if (asked == 1)
            {
                this._world.Players.Remove(other);
            }

            return ++asked >= attempts;
        };
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        this._world.Players.Add(player);
        this._world.Clock.Delays.Clear();
        var login = new LoginAction().LoginAsync(player, Name, "right").AsTask();
        for (var i = 0; i < 1000 && !login.IsCompleted; i++)
        {
            this._world.Clock.Advance(200);
            await Task.WhenAny(login, Task.Delay(1)).ConfigureAwait(false);
        }

        await login.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {expected}" }));
        Assert.That(this._world.Clock.Delays, Is.EqualTo(Enumerable.Repeat(200d, waits)));
    }

    /// <summary>If the client goes while its account is being taken, the account is free again.</summary>
    [Test]
    public async Task GoneMeanwhileAsync()
    {
        var (player, _) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = names =>
        {
            // The client goes at this moment.
            _ = Task.Run(async () => await player.DisconnectAsync().ConfigureAwait(false));
            Assert.That(() => player.PlayerState.CurrentState != PlayerState.LoginScreen, Is.True.After(10000, 5));
            return true;
        };
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        await player.DisposeAsync().ConfigureAwait(false);
        Assert.That(this._world.Servers.TakeLog().Count(x => x == $"LogOffAsync {Name} 3"), Is.EqualTo(1));
        Assert.That(player.Account, Is.Null);
    }

    /// <summary>When the persisted account changes between initial lookup and login-server reservation, the session reloads it unconditionally.</summary>
    [Test]
    public async Task ReloadsAccountAfterSessionReservationAsync()
    {
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ =>
        {
            using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
            var stored = context.GetAccountByLoginNameAsync(Name).AsTask().GetAwaiter().GetResult()!;
            stored.Characters.Single().Inventory!.Money = 999;
            Assert.That(context.SaveChangesAsync().AsTask().GetAwaiter().GetResult(), Is.True);
            return true;
        };

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "login Ok" }));
        Assert.That(player.Account!.Characters.Single().Inventory!.Money, Is.EqualTo(999));
    }

    /// <summary>A ticket counts once and only for its account.</summary>
    [Test]
    public async Task TicketAsync()
    {
        var store = new WebLoginTicketStore();
        var (ticket, _) = store.Issue("Hero01");
        Assert.That(await LogInAsync(Name, "nothing").ConfigureAwait(false), Is.EqualTo("login InvalidPassword"));
        Assert.That(await LogInAsync(Name, ticket).ConfigureAwait(false), Is.EqualTo("login Ok"));
        Assert.That(await LogInAsync(Name, ticket).ConfigureAwait(false), Is.EqualTo("login InvalidPassword"));
        Assert.That(await LogInAsync("other", store.Issue(Name).Ticket).ConfigureAwait(false), Is.EqualTo("login InvalidPassword"));

        async Task<string> LogInAsync(string name, string value)
        {
            var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
            await using var gone = player.ConfigureAwait(false);
            await new LoginAction().LoginWithTicketAsync(player, name, value, store).ConfigureAwait(false);
            return views.TakeLog().Single();
        }
    }

    /// <summary>LOGIN-TICKET-001 and LOGIN-TICKET-002 of the vectors, and the end of a ticket.</summary>
    [Test]
    public void ScopedTicket()
    {
        var time = new Time();
        var store = new WebLoginTicketStore(time);
        var (ticket, end) = store.IssueScoped(Name, "s9", "9", TimeSpan.FromSeconds(120));
        Assert.That((ticket.Length, end - time.GetUtcNow()), Is.EqualTo((64, TimeSpan.FromSeconds(60))));
        Assert.That(store.TryRedeemScoped(Name, ticket, "s9", "9"), Is.EqualTo(new ScopedTicketRedeemResult(Name, null)));
        Assert.That(store.TryRedeemScoped(Name, ticket, "s9", "9").ErrorCode, Is.EqualTo("TicketInvalidOrExpired"));
        (ticket, _) = store.IssueScoped(Name, "arena", "6");
        Assert.That(store.TryRedeemScoped(Name, ticket, "s6", "6").ErrorCode, Is.EqualTo("ServerNotAllowed"));
        Assert.That(store.TryRedeemScoped(Name, ticket, "arena", "6").ErrorCode, Is.EqualTo("TicketInvalidOrExpired"));
        Assert.That(store.TryRedeemScoped(Name, " ", "arena", "6").ErrorCode, Is.EqualTo("TicketEmpty"));
        (ticket, end) = store.IssueScoped(Name, "s6", "6", TimeSpan.Zero);
        Assert.That(end - time.GetUtcNow(), Is.EqualTo(TimeSpan.FromSeconds(1)));
        time.Now += TimeSpan.FromSeconds(1);
        Assert.That(store.TryRedeemScoped(Name, ticket, "s6", "6").ErrorCode, Is.EqualTo("TicketInvalidOrExpired"));
        Assert.That(store.TryRedeem(Name, store.IssueScoped(Name, "s6", "6").Ticket), Is.False);
    }

    /// <summary>Each player of a template gets an own copy, which is never saved and not known to the login server.</summary>
    [Test]
    public async Task TemplateAsync()
    {
        await this.StoreAsync(x => x.IsTemplate = true).ConfigureAwait(false);
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner) = (provider, this._world.PersistenceContextProvider);
        this._world.PersistenceContextProvider = proxy;
        var names = new HashSet<string>();
        for (var i = 0; i < 2; i++)
        {
            var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
            await using var gone = player.ConfigureAwait(false);
            await new LoginAction().LoginAsync(player, Name, "right").ConfigureAwait(false);
            Assert.That(views.TakeLog(), Is.EqualTo(new[] { "login Ok" }));
            Assert.That((player.IsTemplatePlayer, this._world.Servers.Log.Count), Is.EqualTo((true, 0)));
            var character = player.Account!.Characters.Single();
            Assert.That(character.Name, Does.Match("^Tester_[0-9]+$"));
            names.Add(character.Name);
            var item = character.Inventory!.Items.Single();
            Assert.That((character.CharacterClass, character.Inventory.Money, item.Definition, item.ItemSlot, item.ItemOptions.Single().Level), Is.EqualTo((this._world.Class, 5, Kind, (byte)12, 3)));
            Assert.That((character.Attributes.Single().Definition, character.Attributes.Single().Value), Is.EqualTo((Stats.BaseStrength, 28f)));
            item.ItemOptions.Clear();
            character.Attributes.Single().Value++;
            character.KeyConfiguration![0]++;
            character.Inventory.Money++;
            character.LevelUpPoints = 77;
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(names, Has.Count.EqualTo(2));
        Assert.That(provider.Log, Does.Not.Contain(nameof(IContext.SaveChangesAsync)));
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var stored = await context.GetAccountByLoginNameAsync(Name).ConfigureAwait(false);
        Assert.That((stored!.Characters.Single().Name, stored.Characters.Single().LevelUpPoints), Is.EqualTo(("Tester", 0)));
        var original = stored.Characters.Single();
        Assert.That((original.Inventory!.Money, original.Attributes.Single().Value, original.KeyConfiguration![0], original.Inventory.Items.Single().ItemOptions.Count), Is.EqualTo((5, 28f, (byte)1, 1)));
    }

    /// <summary>The three ways of leaving.</summary>
    /// <param name="type">Where the player wants to go.</param>
    /// <param name="state">The state afterwards.</param>
    [TestCase(LogoutType.CloseGame, "Finished")]
    [TestCase(LogoutType.BackToCharacterSelection, "Authenticated")]
    [TestCase(LogoutType.BackToServerSelection, "EnteredWorld")]
    public async Task LogoutAsync(LogoutType type, string state)
    {
        var (player, views) = await this._world.EnterAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        await new LogoutAction().LogoutAsync(player, type).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Does.Contain($"logout {type}"));
        Assert.That((player.SelectedCharacter, player.PlayerState.CurrentState.Name), Is.EqualTo(((Character?)null, state)));
        if (type == LogoutType.BackToCharacterSelection)
        {
            await new RequestCharacterListAction().RequestCharacterListAsync(player).ConfigureAwait(false);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.CharacterSelection));
        }
    }

    /// <summary>The report of the client is noted, and a plug-in gets it.</summary>
    [Test]
    public async Task PingAsync()
    {
        var plugIn = new Listener();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPingCheckPlugIn>(plugIn);
        var (player, _) = await this.ConnectAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        var start = this._world.Clock.UtcNow;
        this._world.Clock.Advance(5000);
        Assert.That(player.LastSignOfLife, Is.EqualTo(start));
        await new PingAction().PingAsync(player, 123456, 78).ConfigureAwait(false);
        Assert.That((player.LastSignOfLife, plugIn.Report), Is.EqualTo((start.AddSeconds(5), (123456u, (ushort)78))));
    }

    private async Task<(Player Player, PlayerViews Views)> ConnectAsync()
    {
        var views = new PlayerViews();
        var player = new Player(this._world, views, this._world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (player, views);
    }

    private async Task StoreAsync(Action<Account> change)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var account = await context.GetAccountByLoginNameAsync(Name).ConfigureAwait(false);
        if (account is null)
        {
            account = context.CreateNew<Account>();
            (account.LoginName, account.PasswordHash) = (Name, BCrypt.Net.BCrypt.HashPassword("right", 4));
            var character = context.CreateNew<Character>();
            character.Name = "Tester";
            (character.CharacterClass, character.KeyConfiguration) = (this._world.Class, [1, 2]);
            character.Inventory = context.CreateNew<ItemStorage>();
            character.Inventory.Money = 5;
            var item = context.CreateNew<Item>();
            (item.Definition, item.ItemSlot) = (Kind, 12);
            var option = context.CreateNew<ItemOptionLink>();
            option.Level = 3;
            item.ItemOptions.Add(option);
            character.Inventory.Items.Add(item);
            character.Attributes.Add(context.CreateNew<StatAttribute>(Stats.BaseStrength, 28f));
            account.Characters.Add(character);
        }

        change(account);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private sealed class Rules : ILoginRules
    {
        public bool IsClosed { get; init; }

        public LoginResult? Refusal { get; init; }

        public List<string> Attempts { get; } = [];

        public bool IsLocked(Player player, string loginName) => this.IsClosed;

        public void RecordAttempt(Player player, string loginName, bool isRight) => this.Attempts.Add($"{loginName} {isRight}");

        public ValueTask<LoginResult?> RefuseAsync(Player player, string loginName) => new(this.Refusal);
    }

    private sealed class Time : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    [System.Runtime.InteropServices.Guid("0C6B7E55-0E4B-4C56-9D1C-7F9B8B7B7A10")]
    private sealed class Listener : IPingCheckPlugIn
    {
        public (uint Time, ushort Speed) Report { get; private set; }

        public ValueTask PingCheatCheckAsync(Player player, uint tickCount, ushort attackSpeed)
        {
            this.Report = (tickCount, attackSpeed);
            return default;
        }
    }

    private sealed class ComputerPlayer(IGameContext gameContext, PlayerViews views) : Player(gameContext, views), IHasIpAddress, IHasClientMachineId
    {
        public string? IpAddress => "1.2.3.4";

        public string? ClientMachineId => "PC";
    }
}
