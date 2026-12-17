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
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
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
        bunit.Services.AddSingleton<IModalService>(modals);
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var container = bunit.Render<ModalContainer>();

        var service = new AccountService(dataSource, modals, AdminOperationTestServices.CreateExecutor(), Mock.Of<IToastService>());
        Task dialog = null!;
        await container.InvokeAsync(() => dialog = service.CreateNewInModalDialogAsync()).ConfigureAwait(false);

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
            dk = setup.CreateNew<CharacterClass>();
            dk.Number = 16;
            dk.CanGetCreated = true;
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
        bunit.Services.AddSingleton(Mock.Of<IToastService>());
        bunit.Services.AddSingleton<ILogger<CharacterCreationForm>>(NullLogger<CharacterCreationForm>.Instance);

        var submitted = 0;
        var model = playerCtx.CreateNew<Character>();
        var cut = bunit.Render<CharacterCreationForm>(ps => ps
            .Add(p => p.Character, model)
            .Add(p => p.Account, account)
            .Add(p => p.PersistenceContext, playerCtx)
            .Add(p => p.OnValidSubmit, Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, () => { submitted++; })));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("input#allow-reserved-character-name"), Has.Count.EqualTo(1)));
        var nameInput = cut.Find("input[type='text']");

        nameInput.Change("HostHN");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(0), "Reserved name must be blocked for normal character when Allow reserved name is unchecked.");

        // GameMaster status exemption preserved.
        model.CharacterStatus = CharacterStatus.GameMaster;
        nameInput.Change("Admin01");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(1), "CharacterStatus.GameMaster remains exempt.");

        // Admin opt-in checkbox overrides reserved restriction for normal character too.
        model.CharacterStatus = CharacterStatus.Normal;
        cut.Find("input#allow-reserved-character-name").Change(true);
        nameInput.Change("Admin02");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(2));

        // Customized host CharacterNameRegex allows underscore names while still checking BannedWords when opt-in unchecked.
        cut.Find("input#allow-reserved-character-name").Change(false);
        config.CharacterNameRegex = "^[a-zA-Z0-9_]{3,12}$";
        nameInput.Change("Admin_1");
        cut.Find("form").Submit();
        Assert.That(submitted, Is.EqualTo(2), "BannedWords must still catch Admin_1 on custom underscore regex.");

        nameInput.Change("Hero_01");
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

        // One-time notice displayed until dismissed.
        Assert.That(cut.FindAll("#bw-migration-notice"), Has.Count.EqualTo(1));

        // Preview shows matched rule AND match mode for both WholeOrPrefix and Substring.
        cut.Find("#bw-preview-name").Change(true);
        cut.Find("#bw-preview-input").Change("HostHN");
        cut.Find("#bw-preview-btn").Click();
        var hostPreview = cut.Find("#bw-preview-result").TextContent;
        Assert.That(hostPreview, Does.Contain("host").IgnoreCase.And.Contain("WholeOrPrefix").IgnoreCase);

        cut.Find("#bw-preview-input").Change("MyHnmo");
        cut.Find("#bw-preview-btn").Click();
        var hnmoPreview = cut.Find("#bw-preview-result").TextContent;
        Assert.That(hnmoPreview, Does.Contain("hnmo").IgnoreCase.And.Contain("Substring").IgnoreCase);

        // Save preserves Migrated=true.
        cut.Find("#bw-save").Click();
        using var verifyCtx = provider.CreateNewContext();
        var savedJson = (await verifyCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
            .First(r => r.TypeId == typeof(BannedWordsPlugIn).GUID).CustomConfiguration!;
        using (var doc = JsonDocument.Parse(savedJson))
        {
            Assert.That(doc.RootElement.GetProperty("Migrated").GetBoolean(), Is.True);
        }

        // Dismissing the one-time notice hides it cleanly.
        cut.Find("#bw-dismiss-notice").Click();
        Assert.That(cut.FindAll("#bw-migration-notice"), Is.Empty);
    }
}
