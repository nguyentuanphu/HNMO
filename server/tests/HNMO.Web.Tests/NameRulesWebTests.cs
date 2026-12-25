// <copyright file="NameRulesWebTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Failing-first tests covering account ASCII pre-gate, admin creation opt-in override,
/// character creation form validation, /banned-words mode UI + live preview + Migrated flag,
/// and one-time migration notice dismissal.
/// </summary>
[TestFixture]
[NonParallelizable]
public class NameRulesWebTests
{
    private CultureInfo _previousCulture = null!;

    /// <summary>Pins UI culture to English for deterministic assertions.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores UI culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary>AccountRegistration and AccountWriteOperations enforce ^[A-Za-z0-9]{3,10}$ before folding and enforce reserved names.</summary>
    /// <param name="loginName">Candidate account login.</param>
    /// <param name="expectedValid">Whether registration should succeed.</param>
    [TestCase("user_1", false)]
    [TestCase("test!1", false)]
    [TestCase("foo-bar", false)]
    [TestCase("adm.1", false)]
    [TestCase("ădmin", false)]
    [TestCase("аdmin", false)]
    [TestCase("björn", false)]
    [TestCase("tên123", false)]
    [TestCase("Admin01", false)]
    [TestCase("HostHN", false)]
    [TestCase("MyHnmo", false)]
    [TestCase("heeenryn", false)]
    [TestCase("GM01", false)]
    [TestCase("Player01", true)]
    [TestCase("Hostel", true)]
    [TestCase("Moody", true)]
    [TestCase("Deev", true)]
    [TestCase("Serverus", true)]
    public async Task AccountRegistrationAndWriteOperations_EnforceAsciiGateAndReservedWordsAsync(string loginName, bool expectedValid)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        var plugInCfg = setup.CreateNew<PlugInConfiguration>();
        plugInCfg.TypeId = typeof(BannedWordsPlugIn).GUID;
        plugInCfg.IsActive = true;
        config.PlugInConfigurations.Add(plugInCfg);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var ops = new AccountWriteOperations(provider, source.Object, Mock.Of<ILoginServer>(), AdminOperationTestServices.CreateExecutor("api"));

        if (!expectedValid)
        {
            Assert.ThrowsAsync<AdminOperationException>(async () =>
                await ops.CreateAsync(loginName, "secret1", null, CancellationToken.None).ConfigureAwait(false),
                $"Expected rejection for '{loginName}'");
        }
        else
        {
            var result = await ops.CreateAsync(loginName, "secret1", null, CancellationToken.None).ConfigureAwait(false);
            Assert.That(result["status"]?.GetValue<string>(), Is.EqualTo("created"));
        }

        var isAsciiAlnum = System.Text.RegularExpressions.Regex.IsMatch(loginName, "^[A-Za-z0-9]{3,10}$");
        var reg = new AccountRegistration { LoginName = loginName, Password = "secret1" };
        Assert.That(Validator.TryValidateObject(reg, new ValidationContext(reg), new List<ValidationResult>(), true), Is.EqualTo(isAsciiAlnum), loginName);
    }

    /// <summary>AccountWriteOperations catches case-insensitive account duplicates.</summary>
    [Test]
    public async Task AccountWriteOperations_RejectsCaseInsensitiveDuplicateAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var ops = new AccountWriteOperations(provider, source.Object, Mock.Of<ILoginServer>(), AdminOperationTestServices.CreateExecutor("api"));

        var first = await ops.CreateAsync("PlayerOne", "secret1", null, CancellationToken.None).ConfigureAwait(false);
        var second = await ops.CreateAsync("playerone", "secret1", null, CancellationToken.None).ConfigureAwait(false);

        Assert.That(first["status"]?.GetValue<string>(), Is.EqualTo("created"));
        Assert.That(second["status"]?.GetValue<string>(), Is.EqualTo("already_exists"));
    }

    /// <summary>AccountService modal rejects invalid/reserved login names unless admin opts into AllowReservedName.</summary>
    [Test]
    public async Task AccountServiceModal_EnforcesAsciiAndReservedWithOptInCheckboxAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            var plugInCfg = setup.CreateNew<PlugInConfiguration>();
            plugInCfg.TypeId = typeof(BannedWordsPlugIn).GUID;
            plugInCfg.IsActive = true;
            config.PlugInConfigurations.Add(plugInCfg);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var dataSource = new AccountDataSource(NullLogger<DataSourceBase<Account>>.Instance, provider, configSource.Object);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        var modals = new ModalService();
        bunit.Services.AddSingleton(modals);
        bunit.Services.AddSingleton<IModalService>(modals);
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var container = bunit.Render<ModalContainer>();

        var service = new AccountService(dataSource, modals, AdminOperationTestServices.CreateExecutor(), Mock.Of<IToastService>());
        Task dialog = null!;
        await container.InvokeAsync(() => { dialog = service.CreateNewInModalDialogAsync(); }).ConfigureAwait(false);

        container.WaitForAssertion(() => Assert.That(container.FindAll("input#LoginName"), Has.Count.EqualTo(1)));
        Assert.That(container.FindAll("input#AllowReservedName"), Has.Count.EqualTo(1), "Admin creation must expose Allow reserved name checkbox.");

        foreach (var blocked in new[] { "user_1", "björn", "аdmin", "Admin01" })
        {
            container.Find("input#LoginName").Change(blocked);
            container.Find("input#Password").Change("secret1");
            container.Find("input#SecurityCode").Change("sec01");
            container.Find("form").Submit();
            Assert.That(dialog.IsCompleted, Is.False, $"'{blocked}' should keep modal open");
        }

        container.Find("input#AllowReservedName").Change(true);
        container.Find("input#LoginName").Change("Admin01");
        container.Find("form").Submit();
        await dialog.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        using var verify = provider.CreateNewPlayerContext(config);
        Assert.That(await verify.GetAccountByLoginNameAsync("Admin01").ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>The host can't make a new account with the name of one which was deleted for good, in no spelling.</summary>
    [Test]
    public async Task NameOfADeletedAccountStaysTakenAsync()
    {
        var name = "Gone" + Guid.NewGuid().ToString("N")[..6];
        AccountDeletionStore.RecordPurgedTombstone(name, DateTime.UtcNow);
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var dataSource = new AccountDataSource(NullLogger<DataSourceBase<Account>>.Instance, provider, configSource.Object);
        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        var modals = new ModalService();
        bunit.Services.AddSingleton(modals);
        bunit.Services.AddSingleton<IModalService>(modals);
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var container = bunit.Render<ModalContainer>();
        var toast = new Mock<IToastService>();
        var service = new AccountService(dataSource, modals, AdminOperationTestServices.CreateExecutor(), toast.Object);
        Task dialog = null!;
        await container.InvokeAsync(() => { dialog = service.CreateNewInModalDialogAsync(); }).ConfigureAwait(false);
        container.WaitForAssertion(() => Assert.That(container.FindAll("input#LoginName"), Has.Count.EqualTo(1)));

        container.Find("input#LoginName").Change(name.ToUpperInvariant());
        container.Find("input#Password").Change("secret1");
        container.Find("input#SecurityCode").Change("sec01");
        container.Find("form").Submit();
        await dialog.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        toast.Verify(t => t.ShowError(It.Is<string>(m => m.Contains(name.ToUpperInvariant())), It.IsAny<string?>()), Times.Once);
        using var verify = provider.CreateNewPlayerContext(config);
        Assert.That(await verify.GetAccountByLoginNameAsync(name.ToUpperInvariant()).ConfigureAwait(false), Is.Null);
    }

    /// <summary>CharacterCreationForm validates CharacterNameRegex and BannedWords with GM and admin opt-in exemptions.</summary>
    [Test]
    public async Task CharacterCreationForm_EnforcesNameRulesAndExemptionsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        CharacterClass dk;
        Account account;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            config.MaximumCharactersPerAccount = 5;
            config.CharacterNameRegex = "^[a-zA-Z0-9]{3,10}$";
            var plugInCfg = setup.CreateNew<PlugInConfiguration>();
            plugInCfg.TypeId = typeof(BannedWordsPlugIn).GUID;
            plugInCfg.IsActive = true;
            config.PlugInConfigurations.Add(plugInCfg);
            var lorencia = setup.CreateNew<GameMapDefinition>();
            lorencia.Number = 0;
            config.Maps.Add(lorencia);
            dk = setup.CreateNew<CharacterClass>();
            dk.Number = 16;
            dk.CanGetCreated = true;
            dk.HomeMap = lorencia;
            config.CharacterClasses.Add(dk);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var playerCtx = provider.CreateNewPlayerContext(config);
        account = playerCtx.CreateNew<Account>();
        account.LoginName = "ValidAcc";
        await playerCtx.SaveChangesAsync().ConfigureAwait(false);

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddSingleton(configSource.Object);
        bunit.Services.AddSingleton(Mock.Of<ILookupController>());
        bunit.Services.AddSingleton(Mock.Of<IToastService>());
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        bunit.Services.AddSingleton<ILogger<CharacterCreationForm>>(NullLogger<CharacterCreationForm>.Instance);

        var submitted = 0;
        var model = playerCtx.CreateNew<Character>();
        model.CharacterClass = dk;
        var cut = bunit.Render<CharacterCreationForm>(ps => ps
            .Add(p => p.Character, model)
            .Add(p => p.Account, account)
            .Add(p => p.PersistenceContext, playerCtx)
            .Add(p => p.OnValidSubmit, Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, () => { submitted++; })));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("input#allow-reserved-character-name"), Has.Count.EqualTo(1)));

        cut.Find("input#Name").Change("HostHN");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(0), "Reserved name must be blocked for normal character when Allow reserved name is unchecked.");

        // GameMaster status exemption preserved.
        model.CharacterStatus = CharacterStatus.GameMaster;
        cut.Find("input#Name").Change("Admin01");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(1), () => $"CharacterStatus.GameMaster remains exempt. Validation: {string.Join(" | ", cut.FindAll(".validation-message").Select(v => v.TextContent))}");

        // Admin opt-in checkbox overrides reserved restriction for normal character too.
        model.CharacterStatus = CharacterStatus.Normal;
        cut.Find("input#allow-reserved-character-name").Change(true);
        cut.Find("input#Name").Change("Admin02");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(2));

        // Customized host CharacterNameRegex allows underscore names while still checking BannedWords when opt-in unchecked.
        cut.Find("input#allow-reserved-character-name").Change(false);
        config.CharacterNameRegex = "^[a-zA-Z0-9_]{3,12}$";
        cut.Find("input#Name").Change("Admin_1");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(2), "BannedWords must still catch Admin_1 on custom underscore regex.");

        cut.Find("input#Name").Change("Hero_01");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(3));
    }

    /// <summary>/banned-words exposes per-entry match mode UI, shows matched rule and mode in live preview, preserves Migrated=true, and shows one-time notice until dismissed.</summary>
    [Test]
    public async Task BannedWordsPage_ExposesModesPreviewAndOneTimeNoticeAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            var plugInCfg = setup.CreateNew<PlugInConfiguration>();
            plugInCfg.TypeId = typeof(BannedWordsPlugIn).GUID;
            plugInCfg.IsActive = true;
            plugInCfg.CustomConfiguration = """{"Migrated":true,"MigrationNoticeDismissed":false}""";
            config.PlugInConfigurations.Add(plugInCfg);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, BannedWordsPlugIn>();
        var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddSingleton<IPersistenceContextProvider>(provider);
        bunit.Services.AddSingleton(source.Object);
        bunit.Services.AddSingleton(writes);
        bunit.Services.AddSingleton(Mock.Of<IToastService>());
        bunit.Services.AddSingleton<ILogger<BannedWords>>(NullLogger<BannedWords>.Instance);
        bunit.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = bunit.Render<BannedWords>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("select.bw-entry-mode"), Is.Not.Empty));

        // One-time notice displayed until dismissed, and reserved terms live strictly in dedicated name-only inputs.
        Assert.That(cut.FindAll("#bw-migration-notice"), Has.Count.EqualTo(1));
        var enText = cut.Find("#bw-en").GetAttribute("value") ?? string.Empty;
        var reservedEnText = cut.Find("#bw-reserved-en").GetAttribute("value") ?? string.Empty;
        var reservedViText = cut.Find("#bw-reserved-vi").GetAttribute("value") ?? string.Empty;
        Assert.That(enText, Does.Not.Contain("admin").And.Not.Contain("server").And.Not.Contain("support"));
        Assert.That(reservedEnText, Does.Contain("admin").And.Contain("gm").And.Contain("hnmo").And.Contain("server").And.Contain("support"));
        Assert.That(reservedViText, Does.Contain("hotro").And.Contain("quantrivien"));

        // Chat preview ignores reserved name terms while still matching profanity.
        foreach (var safeChat in new[] { "server admin support", "server lag ask admin need support" })
        {
            cut.Find("#bw-preview-input").Change(safeChat);
            cut.Find("#bw-preview-btn").Click();
            Assert.That(cut.Find("#bw-preview-result").TextContent, Does.Contain("Allowed").IgnoreCase, safeChat);
        }

        cut.Find("#bw-preview-input").Change("what the fuck");
        cut.Find("#bw-preview-btn").Click();
        Assert.That(cut.Find("#bw-preview-result").TextContent, Does.Contain("fuck").IgnoreCase);

        // Name preview shows matched rule AND how the word was found, in plain words.
        cut.Find("#bw-preview-name").Change(true);
        cut.Find("#bw-preview-input").Change("HostHN");
        cut.Find("#bw-preview-btn").Click();
        var hostPreview = cut.Find("#bw-preview-result").TextContent;
        Assert.That(hostPreview, Does.Contain("host").IgnoreCase.And.Contain("as a word"));

        cut.Find("#bw-preview-input").Change("MyHnmo");
        cut.Find("#bw-preview-btn").Click();
        var hnmoPreview = cut.Find("#bw-preview-result").TextContent;
        Assert.That(hnmoPreview, Does.Contain("hnmo").IgnoreCase.And.Contain("anywhere"));

        cut.Find("#bw-preview-input").Change("admin");
        cut.Find("#bw-preview-btn").Click();
        Assert.That(cut.Find("#bw-preview-result").TextContent, Does.Contain("admin").IgnoreCase.And.Contain("as a word"));

        // Save preserves Migrated=true and separates EnglishWords from ReservedEnglishWords/ReservedVietnameseWords.
        cut.Find("#bw-save").Click();
        using var verifyCtx = provider.CreateNewContext();
        var savedJson = (await verifyCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
            .First(r => r.TypeId == typeof(BannedWordsPlugIn).GUID).CustomConfiguration!;
        using (var doc = JsonDocument.Parse(savedJson))
        {
            Assert.That(doc.RootElement.GetProperty("Migrated").GetBoolean(), Is.True);
            var savedEn = doc.RootElement.GetProperty("EnglishWords").EnumerateArray().Select(e => e.GetString()).ToArray();
            var savedReservedEn = doc.RootElement.GetProperty("ReservedEnglishWords").EnumerateArray().Select(e => e.GetString()).ToArray();
            var savedReservedVi = doc.RootElement.GetProperty("ReservedVietnameseWords").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(savedEn, Does.Contain("fuck").And.Not.Contain("admin").And.Not.Contain("gm").And.Not.Contain("server").And.Not.Contain("support").And.Not.Contain("hnmo"));
            Assert.That(savedReservedEn, Does.Contain("admin").And.Contain("gm").And.Contain("hnmo").And.Contain("server").And.Contain("support"));
            Assert.That(savedReservedVi, Does.Contain("hotro").And.Contain("quantrivien"));
        }

        // Dismissing the one-time notice hides it cleanly.
        cut.Find("#bw-dismiss-notice").Click();
        Assert.That(cut.FindAll("#bw-migration-notice"), Is.Empty);
    }

    /// <summary>Dashboard Overview shows the one-time 1.0.8 BannedWords notice to Administrators until dismissed.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DashboardOverview_ShowsAndDismissesOneTimeNoticeAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            var plugInCfg = setup.CreateNew<PlugInConfiguration>();
            plugInCfg.TypeId = typeof(BannedWordsPlugIn).GUID;
            plugInCfg.IsActive = true;
            plugInCfg.CustomConfiguration = """{"Migrated":true,"MigrationNoticeDismissed":false}""";
            config.PlugInConfigurations.Add(plugInCfg);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, BannedWordsPlugIn>();
        var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);

        var mockProvider = new Mock<IMigratableDatabaseContextProvider>();
        mockProvider.Setup(p => p.CreateNewContext()).Returns(() => provider.CreateNewContext());
        mockProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns((GameConfiguration gc) => provider.CreateNewPlayerContext(gc));
        mockProvider.Setup(p => p.CreateNewGuildContext()).Returns(() => provider.CreateNewGuildContext());
        mockProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddSingleton(mockProvider.Object);
        bunit.Services.AddSingleton<IPersistenceContextProvider>(provider);
        bunit.Services.AddSingleton(source.Object);
        bunit.Services.AddSingleton(manager);
        bunit.Services.AddSingleton(servers.Object);
        bunit.Services.AddSingleton(Mock.Of<ILoginServer>());
        bunit.Services.AddSingleton<IAdminReadModel>(Mock.Of<IAdminReadModel>());
        bunit.Services.AddAdminReadOperations();
        bunit.Services.AddSingleton(writes);
        bunit.Services.AddSingleton(new OnlinePlayerHistory(servers.Object, NullLogger<OnlinePlayerHistory>.Instance));
        bunit.Services.AddSingleton(new DataUpdateService(mockProvider.Object, manager));
        bunit.Services.AddSingleton(new CastleSiegeManagementService(servers.Object));
        bunit.Services.AddSingleton<NavigationHistory>();
        bunit.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        bunit.AddAdministratorAuthorization();
        bunit.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        bunit.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.Dashboard.SeasonChooser>();
        bunit.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.Dashboard.HostOverviewPanel>();

        var page = bunit.Render<HNMO.Web.AdminPanel.Pages.Index>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#dashboard-banned-words-notice"), Has.Count.EqualTo(1)));

        page.Find("#dashboard-dismiss-bw-notice").Click();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#dashboard-banned-words-notice"), Is.Empty));

        using var verifyCtx = provider.CreateNewContext();
        var updatedJson = (await verifyCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
            .First(r => r.TypeId == typeof(BannedWordsPlugIn).GUID).CustomConfiguration;
        Assert.That(BannedWordsPlugIn.DeserializeConfiguration(updatedJson).MigrationNoticeDismissed, Is.True);
    }

    /// <summary>AdminPanel EditAccount validates new/renamed accounts and characters while leaving untouched legacy reserved names editable.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task EditAccount_ValidatesRenamesWhilePreservingLegacyNamesAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            config.CharacterNameRegex = "^[a-zA-Z0-9]{3,10}$";
            var plugInCfg = setup.CreateNew<PlugInConfiguration>();
            plugInCfg.TypeId = typeof(BannedWordsPlugIn).GUID;
            plugInCfg.IsActive = true;
            config.PlugInConfigurations.Add(plugInCfg);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        using var ctx = provider.CreateNewPlayerContext(config);
        var other = ctx.CreateNew<Account>();
        other.LoginName = "PlayerTwo";
        var otherChar = ctx.CreateNew<Character>();
        otherChar.Name = "HeroTwo";
        other.Characters.Add(otherChar);

        var account = ctx.CreateNew<Account>();
        account.LoginName = "AdminOld";
        var ch = ctx.CreateNew<Character>();
        ch.Name = "GmLegacy";
        account.Characters.Add(ch);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        var before = EditAccount.AccountSnapshot.Take(account);

        // Editing unrelated properties on legacy AdminOld / GmLegacy passes cleanly.
        account.EMail = "legacy@example.test";
        await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false);

        // Renaming character to reserved or duplicate is rejected.
        ch.Name = "HostHN";
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false));
        ch.Name = "herotwo";
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false));

        // Clean rename succeeds; GM status exemption preserved; invalid/reserved account rename rejected.
        ch.Name = "Hostel";
        await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false);

        account.LoginName = "user_1";
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false));
        account.LoginName = "playertwo";
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false));
        account.LoginName = "HostHN";
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false));
        account.LoginName = "Moody";
        await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false);
    }
}
