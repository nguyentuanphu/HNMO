// <copyright file="WelcomeCoinsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The welcome coins of a new account (i393): the server gives them itself, once, in the save which makes the account.
/// </summary>
[TestFixture]
[NonParallelizable]
public class WelcomeCoinsTests
{
    private readonly GameConfiguration _configuration = new();
    private DirectoryInfo _folder = null!;
    private string? _previousPath;
    private InMemoryPersistenceContextProvider _shared = null!;
    private AccountController _accounts = null!;
    private WebsiteAccountController _website = null!;

    private string SettingsPath => Path.Combine(this._folder.FullName, "hnmo-settings.json");

    /// <summary>Makes an empty database and settings with 1000 WCoin (C).</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-welcome-");
        this._previousPath = AdminGiftAuthorityService.HostSettingsPathOverride;
        AdminGiftAuthorityService.HostSettingsPathOverride = this.SettingsPath;
        this.Offer(1000);
        this._shared = new InMemoryPersistenceContextProvider();
        this.UseRealm(this._shared, null);
    }

    /// <summary>Puts the settings path back.</summary>
    [TearDown]
    public void TearDown()
    {
        AdminGiftAuthorityService.HostSettingsPathOverride = this._previousPath;
        this._folder.Delete(true);
    }

    /// <summary>A new account gets the host's amount and coin type, with the reference the website used before.</summary>
    /// <param name="coinType">The coin type of the settings.</param>
    /// <param name="amount">The amount of the settings.</param>
    [TestCase(CashShopCoinType.WCoinC, 1000)]
    [TestCase(CashShopCoinType.WCoinP, 250)]
    [TestCase(CashShopCoinType.GoblinPoints, 7)]
    public async Task NewAccountGetsTheHostsWelcomeCoinsAsync(CashShopCoinType coinType, int amount)
    {
        this.Offer(amount, coinType.ToString());

        var answer = await this.RegisterAsync("Newbie").ConfigureAwait(false);

        Assert.That(answer.Status, Is.EqualTo(StatusCodes.Status201Created));
        Assert.That(answer.Coins, Is.EqualTo($"{amount} {coinType}"));
        Assert.That(answer.CoinsFailed, Is.False);
        var grant = (await this.GrantsAsync(this._shared, "Newbie").ConfigureAwait(false)).Single();
        Assert.That((grant.CoinType, grant.Amount, grant.Reference, grant.AppliedAt), Is.EqualTo((coinType, amount, "welcome-newbie", (DateTime?)null)));
    }

    /// <summary>In every season the coins go to the shared account, never to a season's own copy.</summary>
    /// <param name="season">The season whose program makes the account.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task EverySeasonGivesThemOnTheSharedAccountAsync(string season)
    {
        var realm = season == "s6" ? this._shared : new InMemoryPersistenceContextProvider();
        this.UseRealm(realm, season == "s6" ? null : new SharedProvider(this._shared));

        Assert.That((await this.RegisterAsync("newbie").ConfigureAwait(false)).Coins, Is.EqualTo("1000 WCoinC"));
        Assert.That((await this.RegisterAsync("newbie").ConfigureAwait(false)).Status, Is.EqualTo(StatusCodes.Status409Conflict));

        Assert.That(await this.GrantsAsync(this._shared, "newbie").ConfigureAwait(false), Has.Count.EqualTo(1));
        if (season != "s6")
        {
            using var context = realm.CreateNewPlayerContext(this._configuration);
            Assert.That(await context.GetAccountByLoginNameAsync("newbie").ConfigureAwait(false), Is.Null);
        }
    }

    /// <summary>An amount of 0 gives nothing, and that isn't a failure.</summary>
    /// <param name="amount">The amount of the settings.</param>
    [TestCase(0)]
    [TestCase(-5)]
    public async Task NoAmountGivesNothingAsync(int amount)
    {
        this.Offer(amount);

        var answer = await this.RegisterAsync("newbie").ConfigureAwait(false);

        Assert.That((answer.Status, answer.Coins, answer.CoinsFailed), Is.EqualTo((StatusCodes.Status201Created, string.Empty, false)));
        Assert.That(await this.GrantsAsync(this._shared, "newbie").ConfigureAwait(false), Is.Empty);
    }

    /// <summary>When the settings can't be read the account is still made, the answer says so, and a second try gives the coins once.</summary>
    [Test]
    public async Task SecondTryGivesMissedCoinsOnceAsync()
    {
        await File.WriteAllTextAsync(this.SettingsPath, "{ broken").ConfigureAwait(false);
        var answer = await this.RegisterAsync("newbie").ConfigureAwait(false);
        Assert.That((answer.Status, answer.Coins, answer.CoinsFailed), Is.EqualTo((StatusCodes.Status201Created, string.Empty, true)));
        Assert.That(await this.GrantsAsync(this._shared, "newbie").ConfigureAwait(false), Is.Empty);

        this.Offer(1000);
        for (var i = 0; i < 3; i++)
        {
            var again = await this.AskAgainAsync("newbie", "secret1").ConfigureAwait(false);
            Assert.That((again.Status, again.Coins, again.CoinsFailed), Is.EqualTo((StatusCodes.Status200OK, "1000 WCoinC", false)));
        }

        Assert.That(await this.GrantsAsync(this._shared, "newbie").ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>The second try needs the player's password: the website's key alone gives nobody coins.</summary>
    [Test]
    public async Task SecondTryNeedsThePasswordAsync()
    {
        this.Offer(0);
        await this.RegisterAsync("newbie").ConfigureAwait(false);
        this.Offer(1000);

        Assert.That((await this.AskAgainAsync("newbie", "wrong12").ConfigureAwait(false)).Status, Is.EqualTo(StatusCodes.Status401Unauthorized));
        Assert.That(await this.GrantsAsync(this._shared, "newbie").ConfigureAwait(false), Is.Empty);
    }

    /// <summary>An account from before, a bot and a test account can't get welcome coins by signing up again.</summary>
    /// <param name="kind">The kind of the account.</param>
    [TestCase("old")]
    [TestCase("bot")]
    [TestCase("template")]
    [TestCase("gamemaster")]
    public async Task SecondTryIsOnlyForNewPlayersAsync(string kind)
    {
        using (var context = this._shared.CreateNewPlayerContext(this._configuration))
        {
            var account = context.CreateNew<Account>();
            account.LoginName = "someone";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret1");
            account.RegistrationDate = kind == "old" ? DateTime.UtcNow.AddDays(-2) : DateTime.UtcNow;
            account.IsBot = kind == "bot";
            account.IsTemplate = kind == "template";
            account.State = kind == "gamemaster" ? AccountState.GameMaster : AccountState.Normal;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var answer = await this.AskAgainAsync("someone", "secret1").ConfigureAwait(false);

        Assert.That(answer.Coins, Is.Empty);
        Assert.That(await this.GrantsAsync(this._shared, "someone").ConfigureAwait(false), Is.Empty);
    }

    private void Offer(int amount, string coinType = "WCoinC") => File.WriteAllText(this.SettingsPath, JsonSerializer.Serialize(new { WelcomeCoins = amount, WelcomeCoinType = coinType }));

    private void UseRealm(IPersistenceContextProvider realm, ISharedPersistenceContextProvider? shared)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._configuration);
        this._accounts = new AccountController(new AccountWriteOperations(realm, source.Object, Mock.Of<ILoginServer>(), AdminOperationTestServices.CreateExecutor("api"), shared))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        this._website = new WebsiteAccountController(realm, source.Object, Mock.Of<ILoginServer>(), Mock.Of<IServerProvider>(), NullLogger<WebsiteAccountController>.Instance, shared)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private async Task<Answer> RegisterAsync(string loginName)
        => Read(await this._accounts.RegisterAsync(new AccountRegistration { LoginName = loginName, Password = "secret1" }, CancellationToken.None).ConfigureAwait(false));

    private async Task<Answer> AskAgainAsync(string loginName, string password)
        => Read(await this._website.WelcomeCoinsAsync(new WebsiteAccountRequest(loginName, password)).ConfigureAwait(false));

    private static Answer Read(IActionResult result)
    {
        var status = ((Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)result).StatusCode ?? 0;
        return result is ObjectResult { Value: WelcomeCoinResult value } ? new(status, value.Coins, value.CoinsFailed) : new(status, string.Empty, false);
    }

    private async Task<IReadOnlyList<CashShopCoinGrant>> GrantsAsync(IPersistenceContextProvider provider, string loginName)
    {
        using var context = provider.CreateNewPlayerContext(this._configuration);
        var account = await context.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
        return await context.GetLatestCashShopCoinGrantsAsync(account!.GetId(), 10).ConfigureAwait(false);
    }

    private sealed record Answer(int Status, string Coins, bool CoinsFailed);

    private sealed class SharedProvider(InMemoryPersistenceContextProvider shared) : ISharedPersistenceContextProvider
    {
        public IHnmoPlayerStateRowBackend RowBackend { get; } = new InMemoryHnmoPlayerStateRowBackend();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => shared.CreateNewPlayerContext(gameConfiguration);
    }
}
