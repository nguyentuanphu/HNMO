// <copyright file="AccountCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Persistence;

/// <summary>Tests for the commands which change accounts, and which tell something about characters.</summary>
[TestFixture]
internal sealed class AccountCommandTests : ChatCommandTestBase
{
    /// <summary>Stores an account whose player isn't here.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task StoreAccountAsync()
    {
        this.Bob.Account!.LoginName = "bobby";
        this.Bob.Account.Characters.Add(this.Bob.SelectedCharacter!);
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = "ghost";
        var character = context.CreateNew<Character>();
        (character.Name, character.CharacterClass, character.CurrentMap, character.PositionX, character.PositionY) = ("Casper", this.World.Class, this.World.SecondMap.Definition, 5, 6);
        character.PlayerKillCount = 7;
        account.Characters.Add(character);
        var bobby = context.CreateNew<Account>();
        bobby.LoginName = "bobby";
        var bob = context.CreateNew<Character>();
        (bob.Name, bob.CharacterClass) = ("Bob", this.World.Class);
        bobby.Characters.Add(bob);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>An account is banned by its name or by one of its characters. Its player has to leave.</summary>
    /// <param name="message">The message.</param>
    /// <param name="expected">What the game master is told.</param>
    /// <param name="isBob">If set to <c>true</c>, it's the player who is here.</param>
    /// <returns>The task.</returns>
    [TestCase("/banacc bobby", "/banacc: The account bobby has been banned.", true)]
    [TestCase("/banchar bob", "/banchar: The account of bob has been banned.", true)]
    [TestCase("/banacc ghost", "/banacc: The account ghost has been banned.", false)]
    [TestCase("/banchar Casper", "/banchar: The account of Casper has been banned.", false)]
    public async Task BanAsync(string message, string expected, bool isBob)
    {
        this.Add<BanAccChatCommandPlugIn>();
        this.Add<BanCharChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {expected}"));
        Assert.That(this.Bob.PlayerState.CurrentState, Is.EqualTo(isBob ? PlayerState.Finished : PlayerState.EnteredWorld));
        Assert.That(Log(this.Bob), isBob ? Does.StartWith("BlueNormal: A game master has disconnected you.") : Is.Empty);
        Assert.That(await this.ReadGhostAsync().ConfigureAwait(false), Has.Property(nameof(Account.State)).EqualTo(isBob ? AccountState.Normal : AccountState.Banned));
    }

    /// <summary>The player leaves first, then the ban is stored.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BanStateAsync()
    {
        this.Add<BanAccChatCommandPlugIn>();
        var account = this.Bob.Account!;
        AccountState? atEnd = null;
        this.Bob.PlayerDisconnected += _ =>
        {
            atEnd = account.State;
            return default;
        };
        await this.WriteAsync(this.Admin, "/banacc bobby").ConfigureAwait(false);
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        Assert.That((atEnd, (await context.GetAccountByLoginNameAsync("bobby").ConfigureAwait(false))!.State), Is.EqualTo((AccountState.Normal, AccountState.Banned)));
    }

    /// <summary>Nobody is banned if there is no such account.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The task.</returns>
    [TestCase("/banacc")]
    [TestCase("/banchar")]
    public async Task BanNobodyAsync(string command)
    {
        this.Add<BanAccChatCommandPlugIn>();
        this.Add<BanCharChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Admin, command + " Nobody").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no such account."));
    }

    /// <summary>An account which was deleted in the administration stays banned.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    [TestCase("/unbanacc ghost")]
    [TestCase("/unbanchar Casper")]
    public async Task UnbanDeletedAsync(string message)
    {
        this.Add<BanAccChatCommandPlugIn>();
        this.Add<UnBanAccChatCommandPlugIn>();
        this.Add<UnBanCharChatCommandPlugIn>();
        await this.WriteAsync(this.Admin, "/banacc ghost").ConfigureAwait(false);
        this.World.AccountBlocks = new DeletedAccounts("ghost");
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo("BlueNormal: This account was deleted. It can only be restored in the admin panel."));
        Assert.That((await this.ReadGhostAsync().ConfigureAwait(false)).State, Is.EqualTo(AccountState.Banned));
    }

    /// <summary>A ban ends, like every other state.</summary>
    /// <param name="message">The message.</param>
    /// <param name="old">The old state.</param>
    /// <param name="state">The new state.</param>
    /// <param name="expected">What the game master is told.</param>
    /// <returns>The task.</returns>
    [TestCase("/unbanacc ghost", AccountState.Banned, AccountState.Normal, "/unbanacc: The account ghost is no longer banned.")]
    [TestCase("/unbanchar Casper", AccountState.TemporarilyBanned, AccountState.Normal, "/unbanchar: The account of Casper is no longer banned.")]
    [TestCase("/unbanacc ghost", AccountState.GameMaster, AccountState.Normal, "/unbanacc: The account ghost is no longer banned.")]
    [TestCase("/unbanchar Casper", AccountState.Spectator, AccountState.Normal, "/unbanchar: The account of Casper is no longer banned.")]
    [TestCase("/unbanacc Nobody", AccountState.Banned, AccountState.Banned, "There is no such account.")]
    [TestCase("/unbanchar Nobody", AccountState.Banned, AccountState.Banned, "There is no such account.")]
    public async Task UnbanAsync(string message, AccountState old, AccountState state, string expected)
    {
        this.Add<UnBanAccChatCommandPlugIn>();
        this.Add<UnBanCharChatCommandPlugIn>();
        using (var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration))
        {
            (await context.GetAccountByLoginNameAsync("ghost").ConfigureAwait(false))!.State = old;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner) = (provider, this.World.PersistenceContextProvider);
        this.World.PersistenceContextProvider = proxy;
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {expected}"));
        Assert.That((await this.ReadGhostAsync().ConfigureAwait(false)).State, Is.EqualTo(state));
        Assert.That(provider.Log.Contains(nameof(IContext.SaveChangesAsync)), Is.EqualTo(old != state));
    }

    /// <summary>Somebody can't chat for a while, and then again.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The task.</returns>
    [TestCase("/chatban")]
    [TestCase("/mute")]
    public async Task BanFromChatAsync(string command)
    {
        this.Add<ChatBanCharChatCommandPlugIn>();
        this.Add<MuteChatCommandPlugIn>();
        this.Add<ChatUnbanCharChatCommandPlugIn>();
        var end = this.World.Clock.UtcNow.AddMinutes(30);
        Assert.That(await this.WriteAsync(this.Admin, $"{command} Bob 30").ConfigureAwait(false), Is.EqualTo($"BlueNormal: {command}: Bob can't chat for 30 minutes."));
        Assert.That((Log(this.Bob), this.Bob.Account!.ChatBanUntil), Is.EqualTo(("BlueNormal: You can't chat for 30 minutes.", end)));
        Assert.That(await this.WriteAsync(this.Bob, "Hello").ConfigureAwait(false), Is.EqualTo("BlueNormal: You can chat again in 30 minutes."));

        Assert.That(await this.WriteAsync(this.Admin, "/chatunban Bob").ConfigureAwait(false), Is.EqualTo("BlueNormal: /chatunban: Bob can chat again."));
        Assert.That((Log(this.Bob), this.Bob.Account.ChatBanUntil), Is.EqualTo(("BlueNormal: A game master has allowed you to chat again.", (DateTime?)null)));

        Assert.That(await this.WriteAsync(this.Admin, $"{command} Casper 5").ConfigureAwait(false), Is.EqualTo($"BlueNormal: {command}: Casper can't chat for 5 minutes."));
        Assert.That((await this.ReadGhostAsync().ConfigureAwait(false)).ChatBanUntil, Is.EqualTo(this.World.Clock.UtcNow.AddMinutes(5)));
        Assert.That(await this.WriteAsync(this.Admin, $"{command} q 5").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no character q."));
        Assert.That(await this.WriteAsync(this.Admin, $"{command} Bob 0").ConfigureAwait(false), Is.EqualTo("BlueNormal: The duration must be longer than 0."));
        Assert.That(this.Bob.Account.ChatBanUntil, Is.Null);
    }

    /// <summary>A player chooses a language.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangeLanguageAsync()
    {
        const string list = "en: English|BlueNormal: vi: Tiếng Việt";
        this.Add<ChangeLanguageChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Bob, "/language").ConfigureAwait(false), Is.EqualTo($"BlueNormal: You can choose these languages:|BlueNormal: {list}"));
        Assert.That(await this.WriteAsync(this.Bob, "/language VI").ConfigureAwait(false), Does.Contain("Tiếng Việt").And.Not.Contain("Your"));
        Assert.That((this.Bob.Account!.LanguageIsoCode, this.Bob.Culture.Name), Is.EqualTo(("vi", "vi")));
        Assert.That(await this.WriteAsync(this.Bob, "/language en").ConfigureAwait(false), Is.EqualTo("BlueNormal: Your language is now English (en)."));
        Assert.That(await this.WriteAsync(this.Bob, "/language de").ConfigureAwait(false), Is.EqualTo($"BlueNormal: There is no language de.|BlueNormal: You can choose these languages:|BlueNormal: {list}"));
        Assert.That(this.Bob.Account.LanguageIsoCode, Is.EqualTo("en"));
    }

    /// <summary>A game master sees the data of a character, with its place at the moment.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShowCharacterAsync()
    {
        this.Add<CharInfoChatCommandPlugIn>();
        this.World.FirstMap.Definition.Name = "First";
        this.World.SecondMap.Definition.Name = "Second";
        this.World.Class.Name = "Knight";
        this.Bob.SelectedCharacter!.LevelUpPoints = 12;
        await this.Bob.MoveAsync(new(110, 111)).ConfigureAwait(false);
        Log(this.Admin);
        Assert.That(await this.WriteAsync(this.Admin, "/charinfo bob").ConfigureAwait(false), Does.StartWith("BlueNormal: Account: bobby|BlueNormal: Id: ").And.Contain("name: Bob, class: Knight, slot: 0,").And.Contain("free points: 12,").And.Contain("map: First (110, 111), murders: 0,"));
        Assert.That(await this.WriteAsync(this.Admin, "/charinfo Casper").ConfigureAwait(false), Does.StartWith("BlueNormal: Account: ghost|BlueNormal: Id: ").And.Contain("map: Second (5, 6), murders: 7,"));
        Assert.That(await this.WriteAsync(this.Admin, "/charinfo Nobody").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no character Nobody."));
    }

    private async Task<Account> ReadGhostAsync()
    {
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        return (await context.GetAccountByLoginNameAsync("ghost").ConfigureAwait(false))!;
    }

    private sealed class DeletedAccounts(string deleted) : IAccountBlocks
    {
        public ValueTask<bool> IsDeletedAsync(string loginName) => new(loginName == deleted);

        public ValueTask<AccountBlock?> GetLoginBlockAsync(string loginName, string? address, string? device, DateTime now) => default;

        public ValueTask<AccountBlock?> GetCharacterBlockAsync(string characterName, DateTime now) => default;

        public ValueTask<AccountBlock?> GetMuteAsync(string loginName, string? characterName, DateTime now) => default;

        public ValueTask<bool> HasOnlyEndedAsync(BlockKind kind, string name, DateTime now) => default;

        public BlockNotice CreateNotice(AccountBlock block) => new(string.Empty, string.Empty, string.Empty);

        public ValueTask AddAsync(string name, AccountBlock block, DateTime now) => default;
    }
}
