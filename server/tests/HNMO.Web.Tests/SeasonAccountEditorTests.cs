// <copyright file="SeasonAccountEditorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The account editor of a season's panel opens the account of that season. What belongs to all seasons (login name,
/// password, e-mail, state, coins) is shown from the shared account and changed only there. In memory; the same with
/// real databases is in <see cref="SharedAccountAuthorityPostgresTests"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonAccountEditorTests
{
    private static readonly string[] OtherSeasons = [HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];

    private static readonly SharedAccountDetails Shown = new("hero@example.test", "en", null, null);

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly Mock<IToastService> _toast = new();
    private readonly Dictionary<string, byte> _online = new();
    private CultureInfo _previousUiCulture = null!;
    private ISharedAccountStore? _previousStore;
    private InMemoryPersistenceContextProvider _sharedDb = null!;
    private InMemoryPersistenceContextProvider _seasonDb = null!;
    private GameConfiguration _sharedConfig = null!;
    private GameConfiguration _seasonConfig = null!;
    private string _save = null!;

    /// <summary>Makes a shared database with a Season 6.3 character, and one of another season.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._previousStore = SharedAccountStore.Current;
        SharedAccountStore.Current = null;
        this._toast.Reset();
        this._save = System.IO.Directory.CreateTempSubdirectory("hnmo-season-account-").FullName;
        this._online.Clear();
        this._sharedDb = new InMemoryPersistenceContextProvider();
        this._seasonDb = new InMemoryPersistenceContextProvider();
        this._sharedConfig = await CreateConfigAsync(this._sharedDb).ConfigureAwait(false);
        this._seasonConfig = await CreateConfigAsync(this._seasonDb).ConfigureAwait(false);
        await AddAccountAsync(this._sharedDb, this._sharedConfig, "hero", "SixHero", 111).ConfigureAwait(false);
        await AddAccountAsync(this._sharedDb, this._sharedConfig, "newbie", "SixNewbie", 0).ConfigureAwait(false);
        await AddAccountAsync(this._seasonDb, this._seasonConfig, "hero", "OwnHero", 222).ConfigureAwait(false);
    }

    /// <summary>Restores the static state.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousStore;
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        System.IO.Directory.Delete(this._save, recursive: true);
    }

    /// <summary>The panel of another season edits the season's own character and vault, not those of Season 6.3.</summary>
    /// <param name="season">The season of the panel.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(OtherSeasons))]
    public async Task OtherSeasonOpensItsOwnAccountAsync(string season)
    {
        using var ui = this.CreateUi(season, out var source);
        var ownId = await source.FindSeasonAccountIdAsync("hero").ConfigureAwait(false);
        Assert.That(ownId, Is.Not.Null);
        Assert.That(ownId, Is.Not.EqualTo(await this.SharedIdAsync("hero").ConfigureAwait(false)), "each season's database has its own ids");

        var cut = RenderAccount(ui, ownId!.Value);
        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("OwnHero"));
            Assert.That(cut.Markup, Does.Not.Contain("SixHero"));
            Assert.That(cut.Find("#shared-login").TextContent, Is.EqualTo("hero"));
            Assert.That(cut.Find("#account-login-name-value").TextContent, Is.EqualTo("hero"));
            Assert.That(cut.FindAll("#account-login-name-change"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("#shared-coins").TextContent, Does.Contain("500"));
            Assert.That(cut.Find("#shared-coins-change").GetAttribute("href"), Is.EqualTo("accounts/hero/cash-shop"));
            Assert.That(cut.FindComponent<AutoFields>().Instance.HiddenProperties, Is.SupersetOf(new[] { "LoginName", "PasswordHash", "EMail", "State", "WCoinC", "WCoinP", "GoblinPoints" }));
            Assert.That(cut.FindComponents<ItemTable<Character>>(), Has.Count.EqualTo(1));
        });
    }

    /// <summary>State, password and details are saved in the shared account, and the season's copy follows.</summary>
    /// <param name="season">The season of the panel.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(OtherSeasons))]
    public async Task SharedValuesAreSavedInTheSharedAccountAsync(string season)
    {
        using var ui = this.CreateUi(season, out var source);
        var ownId = (await source.FindSeasonAccountIdAsync("hero").ConfigureAwait(false))!.Value;
        var cut = RenderAccount(ui, ownId);

        // No reason, no change.
        await cut.Find("#shared-state").ChangeAsync(nameof(AccountState.Banned)).ConfigureAwait(false);
        await cut.Find("#shared-state-save").ClickAsync().ConfigureAwait(false);
        Assert.That((await source.FindSharedAccountAsync("hero").ConfigureAwait(false))!.State, Is.EqualTo(AccountState.Normal));

        await cut.Find("#shared-reason").ChangeAsync("Support ticket").ConfigureAwait(false);
        await cut.Find("#shared-state-save").ClickAsync().ConfigureAwait(false);
        cut.WaitForAssertion(() => this._toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Exactly(1)), Patience);
        await cut.Find("#shared-password").ChangeAsync("NewPass1").ConfigureAwait(false);
        await cut.Find("#shared-password-save").ClickAsync().ConfigureAwait(false);
        cut.WaitForAssertion(() => this._toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Exactly(2)), Patience);
        await cut.Find("#shared-email").ChangeAsync("new@example.test").ConfigureAwait(false);
        await cut.Find("#shared-language").ChangeAsync("vi").ConfigureAwait(false);
        await cut.Find("#shared-chat-ban").ChangeAsync("2027-01-02T03:04:05").ConfigureAwait(false);
        await cut.Find("#shared-details-save").ClickAsync().ConfigureAwait(false);
        cut.WaitForAssertion(() => this._toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Exactly(3)), Patience);

        var shared = (await source.FindSharedAccountAsync("hero").ConfigureAwait(false))!;
        using var context = await source.CreateSeasonContextAsync().ConfigureAwait(false);
        var own = (await context.GetAccountByLoginNameAsync("hero").ConfigureAwait(false))!;
        Assert.Multiple(() =>
        {
            Assert.That(shared.State, Is.EqualTo(AccountState.Banned));
            Assert.That(BCrypt.Net.BCrypt.Verify("NewPass1", shared.PasswordHash), Is.True);
            Assert.That(shared.EMail, Is.EqualTo("new@example.test"));
            Assert.That(shared.LanguageIsoCode, Is.EqualTo("vi"));
            Assert.That(shared.ChatBanUntil, Is.EqualTo(new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc)));
            Assert.That(shared.SecurityCode, Is.EqualTo("1234"), "an empty security code keeps the old one");
            Assert.That(own.State, Is.EqualTo(AccountState.Banned));
            Assert.That(own.EMail, Is.EqualTo("new@example.test"));
            Assert.That(own.Characters.Single().Name, Is.EqualTo("OwnHero"));
        });
    }

    /// <summary>Saving one part keeps the reason and what is typed into the other fields.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavingOnePartKeepsWhatIsTypedAsync()
    {
        using var ui = this.CreateUi(HnmoSeasonInstance.SeasonNine, out var source);
        var cut = RenderAccount(ui, (await source.FindSeasonAccountIdAsync("hero").ConfigureAwait(false))!.Value);
        await cut.Find("#shared-reason").ChangeAsync("Support ticket").ConfigureAwait(false);
        await cut.Find("#shared-email").ChangeAsync("typed@example.test").ConfigureAwait(false);
        await cut.Find("#shared-state").ChangeAsync(nameof(AccountState.Banned)).ConfigureAwait(false);
        await cut.Find("#shared-state-save").ClickAsync().ConfigureAwait(false);
        cut.WaitForAssertion(() => this._toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Once()), Patience);
        cut.WaitForState(() => cut.FindAll("#shared-account fieldset[disabled]").Count == 0, Patience);
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#shared-reason").GetAttribute("value"), Is.EqualTo("Support ticket"));
            Assert.That(cut.Find("#shared-email").GetAttribute("value"), Is.EqualTo("typed@example.test"));
            Assert.That(cut.Find("#shared-state").GetAttribute("value"), Is.EqualTo(nameof(AccountState.Banned)));
        });
    }

    /// <summary>Saving the e-mail keeps a chat ban which was set after the page was opened.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyWhatTheHostChangedIsSavedAsync()
    {
        using var ui = this.CreateUi(HnmoSeasonInstance.SeasonNine, out var source);
        var cut = RenderAccount(ui, (await source.FindSeasonAccountIdAsync("hero").ConfigureAwait(false))!.Value);
        var until = new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        await ui.Services.GetRequiredService<AccountWriteOperations>().SetSharedDetailsAsync("hero", Shown with { ChatBanUntil = until }, Shown, "test", default).ConfigureAwait(false);

        await cut.Find("#shared-reason").ChangeAsync("Support ticket").ConfigureAwait(false);
        await cut.Find("#shared-email").ChangeAsync("new@example.test").ConfigureAwait(false);
        await cut.Find("#shared-details-save").ClickAsync().ConfigureAwait(false);
        cut.WaitForAssertion(() => this._toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Once()), Patience);

        var shared = (await source.FindSharedAccountAsync("hero").ConfigureAwait(false))!;
        Assert.Multiple(() =>
        {
            Assert.That(shared.EMail, Is.EqualTo("new@example.test"));
            Assert.That(shared.ChatBanUntil, Is.EqualTo(until));
        });
    }

    /// <summary>The refusal of a wrong value is in the language of the page.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="text">A part of the message.</param>
    /// <returns>The task.</returns>
    [TestCase("en", "valid e-mail")]
    [TestCase("vi", "e-mail hợp lệ")]
    public async Task RefusalIsInTheLanguageOfThePageAsync(string culture, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var ui = this.CreateUi(HnmoSeasonInstance.SeasonNine, out var source);
        var cut = RenderAccount(ui, (await source.FindSeasonAccountIdAsync("hero").ConfigureAwait(false))!.Value);
        await cut.Find("#shared-reason").ChangeAsync("Support ticket").ConfigureAwait(false);
        await cut.Find("#shared-email").ChangeAsync("not-an-address").ConfigureAwait(false);
        await cut.Find("#shared-details-save").ClickAsync().ConfigureAwait(false);
        this._toast.Verify(t => t.ShowError(It.Is<string>(m => m.Contains(text)), It.IsAny<string?>()), Times.Once());
        Assert.That((await source.FindSharedAccountAsync("hero").ConfigureAwait(false))!.EMail, Is.EqualTo("hero@example.test"));
    }

    /// <summary>Wrong details and an online account are refused, and nothing changes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WrongDetailsAreRefusedAsync()
    {
        using var ui = this.CreateUi(HnmoSeasonInstance.SeasonNine, out var source);
        var operations = ui.Services.GetRequiredService<AccountWriteOperations>();
        foreach (var details in new[]
                 {
                     new SharedAccountDetails("not-an-address", "en", null, null),
                     new SharedAccountDetails("a@example.test", "e", null, null),
                     new SharedAccountDetails("a@example.test", "en", null, "12"),
                 })
        {
            Assert.That(async () => await operations.SetSharedDetailsAsync("hero", details, Shown, "test", default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        }

        this._online["hero"] = 0;
        Assert.That(async () => await operations.SetSharedDetailsAsync("hero", new SharedAccountDetails("a@example.test", "en", null, null), Shown, "test", default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        Assert.That((await source.FindSharedAccountAsync("hero").ConfigureAwait(false))!.EMail, Is.EqualTo("hero@example.test"));
    }

    /// <summary>An operator sees the shared values, but can't change them here.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OperatorCanOnlyReadAsync()
    {
        using var ui = this.CreateUi(HnmoSeasonInstance.SeasonNine, out var source, administrator: false);
        var cut = RenderAccount(ui, (await source.FindSeasonAccountIdAsync("hero").ConfigureAwait(false))!.Value);
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#shared-account button"), Is.Empty);
            Assert.That(cut.FindAll("#shared-password"), Is.Empty);
            Assert.That(cut.FindAll("#shared-account fieldset[disabled]"), Has.Count.EqualTo(1));
        });
    }

    /// <summary>The list opens the season by login name; an account which never entered it is told so in both languages.</summary>
    /// <param name="season">The season of the panel.</param>
    /// <param name="culture">The language.</param>
    /// <param name="text">A part of the notice.</param>
    /// <returns>The task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonNine, "en", "has never entered")]
    [TestCase(HnmoSeasonInstance.Arena, "en", "has never entered")]
    [TestCase(HnmoSeasonInstance.Classic, "en", "has never entered")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "vi", "chưa từng vào")]
    [TestCase(HnmoSeasonInstance.Arena, "vi", "chưa từng vào")]
    [TestCase(HnmoSeasonInstance.Classic, "vi", "chưa từng vào")]
    public async Task AccountWhichNeverEnteredIsToldSoAsync(string season, string culture, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var ui = this.CreateUi(season, out var source);
        var name = HnmoSeasonInstance.Describe(season).DisplayName;

        var cut = ui.Render<SeasonAccount>(p => p.Add(a => a.LoginName, "newbie"));
        cut.WaitForElement("#account-not-in-season", Patience);
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#account-not-in-season").TextContent, Does.Contain(text).And.Contain(name).And.Contain("newbie"));
            Assert.That(cut.Markup, Does.Not.Contain("SixNewbie"));
            Assert.That(cut.FindAll("#shared-account"), Has.Count.EqualTo(1), "it can still be banned here");
            Assert.That(cut.FindAll("#account-login-name-change"), Has.Count.EqualTo(1), "and get another login name");
        });

        // An old link holds the id of the shared database.
        var byId = ui.Render<EditAccount>(p => p
            .Add(e => e.AccountId, this.SharedIdAsync("newbie").GetAwaiter().GetResult())
            .Add(e => e.TypeString, typeof(Account).FullName!)
            .Add(e => e.Id, this.SharedIdAsync("newbie").GetAwaiter().GetResult()));
        byId.WaitForElement("#account-not-in-season", Patience);
        Assert.That(byId.Markup, Does.Contain(name).And.Not.Contain("SixNewbie"));

        // One which entered goes on to the editor with the season's own id.
        var entered = ui.Render<SeasonAccount>(p => p.Add(a => a.LoginName, "hero"));
        var ownId = (await source.FindSeasonAccountIdAsync("hero").ConfigureAwait(false))!.Value;
        entered.WaitForState(() => ui.Services.GetRequiredService<NavigationManager>().Uri.EndsWith(AdminRoutes.EditAccount(ownId), StringComparison.Ordinal), Patience);
    }

    /// <summary>When the shared accounts can't be read, the season's part stays usable and the shared values aren't editable.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreachableSharedAccountsAreToldAsync()
    {
        using var ui = this.CreateUi(HnmoSeasonInstance.SeasonNine, out var source, failingStore: true);
        var cut = RenderAccount(ui, (await source.FindSeasonAccountIdAsync("hero").ConfigureAwait(false))!.Value);
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#shared-account-unavailable"), Has.Count.EqualTo(1));
            Assert.That(cut.FindComponent<AutoFields>().Instance.HiddenProperties, Does.Contain("PasswordHash"));
            Assert.That(cut.Markup, Does.Contain("OwnHero"));
        });
    }

    /// <summary>The panel of Season 6.3 is as it was: one form with everything, opened by the id.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonSixStaysAsItIsAsync()
    {
        using var ui = this.CreateUi(HnmoSeasonInstance.SeasonSix, out var source);
        var id = await this.SharedIdAsync("hero").ConfigureAwait(false);
        var cut = RenderAccount(ui, id);
        var service = ui.Services.GetRequiredService<AccountService>();
        var listed = (await service.GetAsync(0, 20).ConfigureAwait(false)).Single(a => a.LoginName == "hero");
        Assert.Multiple(() =>
        {
            Assert.That(source.HasSeparateSharedAccounts, Is.False);
            Assert.That(cut.Markup, Does.Contain("SixHero"));
            Assert.That(cut.FindAll("#shared-account"), Is.Empty);
            Assert.That(cut.FindComponent<AutoFields>().Instance.HiddenProperties, Is.EqualTo(new[] { "LoginName" }), "it is changed at the top, in all seasons");
            Assert.That(cut.Find("#account-login-name-value").TextContent, Is.EqualTo("hero"));
            Assert.That(service.GetEditRoute(listed), Is.EqualTo($"edit-account/{id}/{typeof(Account).FullName}/{id}"));
        });
    }

    /// <summary>The list shows the shared accounts; its search also finds this season's characters.</summary>
    /// <param name="season">The season of the panel.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(OtherSeasons))]
    public async Task ListFindsTheSeasonsCharactersAsync(string season)
    {
        using var ui = this.CreateUi(season, out _);
        var service = ui.Services.GetRequiredService<AccountService>();
        var all = await service.GetAsync(0, 20).ConfigureAwait(false);
        service.SearchFilter = "OwnHero";
        var found = await service.GetAsync(0, 20).ConfigureAwait(false);
        var beyond = await service.GetAsync(20, 20).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(all.Select(a => a.LoginName), Is.EqualTo(new[] { "hero", "newbie" }));
            Assert.That(found.Select(a => a.LoginName), Is.EqualTo(new[] { "hero" }));
            Assert.That(found.Single().EMail, Is.EqualTo("hero@example.test"), "the shared values, not the season's copy");
            Assert.That(beyond, Has.Count.EqualTo(1));
            Assert.That(service.GetEditRoute(found.Single()), Is.EqualTo("accounts/hero/season"));
        });
    }

    private static async Task<GameConfiguration> CreateConfigAsync(InMemoryPersistenceContextProvider provider)
    {
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();
        await context.SaveChangesAsync().ConfigureAwait(false);
        return config;
    }

    private static async Task AddAccountAsync(InMemoryPersistenceContextProvider provider, GameConfiguration config, string login, string characterName, int vaultMoney)
    {
        using var context = provider.CreateNewPlayerContext(config);
        var account = context.CreateNew<Account>();
        account.LoginName = login;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPass1", 4);
        account.SecurityCode = "1234";
        account.EMail = characterName.StartsWith("Six", StringComparison.Ordinal) ? $"{login}@example.test" : "copy@example.test";
        account.WCoinC = 500;
        account.Vault = context.CreateNew<ItemStorage>();
        account.Vault.Money = vaultMoney;
        var character = context.CreateNew<Character>();
        character.Name = characterName;
        character.Inventory = context.CreateNew<ItemStorage>();
        account.Characters.Add(character);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private static IRenderedComponent<EditAccount> RenderAccount(BunitContext ui, Guid id)
    {
        var cut = ui.Render<EditAccount>(p => p
            .Add(e => e.AccountId, id)
            .Add(e => e.TypeString, typeof(Account).FullName!)
            .Add(e => e.Id, id));
        cut.WaitForState(() => cut.FindAll("form").Count == 1, Patience);
        return cut;
    }

    private async Task<Guid> SharedIdAsync(string login)
    {
        using var context = this._sharedDb.CreateNewPlayerContext(this._sharedConfig);
        return (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.GetId();
    }

    private BunitContext CreateUi(string season, out AccountDataSource source, bool administrator = true, bool failingStore = false)
    {
        var isSix = season == HnmoSeasonInstance.SeasonSix;
        var database = isSix ? this._sharedDb : this._seasonDb;
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                // Like a real database: the page is drawn while it waits.
                await Task.Yield();
                return isSix ? this._sharedConfig : this._seasonConfig;
            });
        ISharedPersistenceContextProvider? shared = null;
        if (!isSix)
        {
            var mock = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
            var setup = mock.Setup(s => s.CreateNewPlayerContext(It.IsAny<GameConfiguration>()));
            if (failingStore)
            {
                setup.Throws(new InvalidOperationException("no connection"));
            }
            else
            {
                setup.Returns((GameConfiguration config) => this._sharedDb.CreateNewPlayerContext(config));
            }

            shared = mock.Object;
        }

        source = new AccountDataSource(NullLogger<AccountDataSource>.Instance, database, configSource.Object, shared);
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(this._online);
        var executor = AdminOperationTestServices.CreateExecutor(actor: () => new AdminActor("id", "admin", "panel", [administrator ? AdminRoles.Administrator : AdminRoles.Operator]));

        var ui = new BunitContext();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        if (administrator)
        {
            ui.AddAdministratorAuthorization();
        }
        else
        {
            var authorization = ui.AddAuthorization();
            authorization.SetAuthorized("operator");
            authorization.SetRoles(AdminRoles.Viewer, AdminRoles.Operator);
            authorization.SetPolicies(AdminPolicies.Viewer, AdminPolicies.Operator);
            ui.Services.AddScoped<AdminPolicyGuard>();
        }

        ui.Services.AddLogging();
        ui.Services.AddSingleton<IDataSource<Account>>(source);
        ui.Services.AddSingleton(configSource.Object);
        ui.Services.AddSingleton<IPersistenceContextProvider>(database);
        ui.Services.AddSingleton(this._toast.Object);
        ui.Services.AddSingleton<IModalService>(new TestModalService(true));
        ui.Services.AddSingleton<LoadingOverlayService>();
        ui.Services.AddSingleton<NavigationHistory>();
        ui.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        ui.Services.AddSingleton(Mock.Of<ILookupController>());
        ui.Services.AddSingleton(executor);
        ui.Services.AddSingleton(s => new LoginRenameOperations(executor, s) { SaveDirectory = this._save });
        ui.Services.AddSingleton(new AccountWriteOperations(database, configSource.Object, login.Object, executor, shared));
        ui.Services.AddSingleton<AccountService>();
        ui.Services.AddSingleton(new AdminPanelSeason(season));
        ui.ComponentFactories.AddStub<AccountVipStatus>();
        ui.ComponentFactories.AddStub<Breadcrumb>();
        return ui;
    }
}
