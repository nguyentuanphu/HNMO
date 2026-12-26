// <copyright file="HostErrorTextsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Services;

using System;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Discord;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.ServerImporter;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Verifies EN/VI bilingual host-facing error messages, preserved exception base types with
/// <see cref="IHostVisibleException"/>, and safe generic fallbacks in UI handlers.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostErrorTextsTests
{
    private CultureInfo? _previousCulture;
    private bool _previousTestTools;
    private string? _savedStateFile;
    private string _savedMachineId = string.Empty;
    private string? _tempDir;

    /// <summary>Captures static environment state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        this._savedStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-host-err-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Restores static environment state and removes temporary directories.</summary>
    [TearDown]
    public void TearDown()
    {
        if (this._previousCulture is not null)
        {
            CultureInfo.CurrentUICulture = this._previousCulture;
        }

        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._savedStateFile;
        DeveloperHub.MachineId = this._savedMachineId;

        if (this._tempDir is { Length: > 0 } dir && Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Verifies new host-visible exception types preserve base exception types and pass through <see cref="AdminHostError.ForHost"/>.</summary>
    [Test]
    public void HostVisibleExceptions_PreserveBaseTypes_AndPassThroughAdminHostError()
    {
        var argEx = new HostVisibleArgumentException("Bad input", "param");
        var ioEx = new HostVisibleIOException("Disk full");
        var platEx = new HostVisiblePlatformNotSupportedException("Windows only");
        var rawEx = new InvalidOperationException("NpgsqlException: password authentication failed for user postgres");

        Assert.That(argEx, Is.InstanceOf<ArgumentException>().And.InstanceOf<IHostVisibleException>());
        Assert.That(ioEx, Is.InstanceOf<IOException>().And.InstanceOf<IHostVisibleException>());
        Assert.That(platEx, Is.InstanceOf<PlatformNotSupportedException>().And.InstanceOf<IHostVisibleException>());

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        Assert.That(AdminHostError.ForHost(argEx, NullLogger.Instance, "test"), Is.EqualTo("Bad input"));
        Assert.That(AdminHostError.ForHost(ioEx, NullLogger.Instance, "test"), Is.EqualTo("Disk full"));
        Assert.That(AdminHostError.ForHost(platEx, NullLogger.Instance, "test"), Is.EqualTo("Windows only"));
        var enFallback = AdminHostError.ForHost(rawEx, NullLogger.Instance, "test");
        Assert.That(enFallback, Is.EqualTo("That action could not be completed. Check the server logs and try again."));
        Assert.That(enFallback, Does.Not.Contain("NpgsqlException"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        Assert.That(AdminHostError.ForHost(argEx, NullLogger.Instance, "test"), Is.EqualTo("Bad input"));
        var viFallback = AdminHostError.ForHost(rawEx, NullLogger.Instance, "test");
        Assert.That(viFallback, Is.EqualTo("Không thể thực hiện thao tác này. Vui lòng kiểm tra nhật ký server và thử lại."));
        Assert.That(viFallback, Does.Not.Contain("NpgsqlException"));
    }

    /// <summary>Verifies <see cref="TestToolsService"/> and <see cref="TestModeSpeedController"/> produce EN and VI host messages.</summary>
    [Test]
    public void TestToolsServiceAndSpeedController_ProduceEnAndViMessages()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = false;
        using var service = new TestToolsService(new InMemoryPersistenceContextProvider());
        var speedController = new TestModeSpeedController();

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enServiceEx = Assert.Catch<InvalidOperationException>(() => service.SetTestSpeed(10, false, isHostCaller: true));
        Assert.That(enServiceEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(enServiceEx!.Message, Is.EqualTo("Test tools are only available when Test mode is enabled."));

        Assert.That(speedController.TryUpdate(10, false, true, "host", out var enOffErr), Is.False);
        Assert.That(enOffErr, Does.Contain("Test mode"));

        speedController.ConfigureTestMode(true);
        Assert.That(speedController.Reset(isHostCaller: false, "remote", out var enHostErr), Is.False);
        Assert.That(enHostErr, Is.EqualTo("Host computer only."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viServiceEx = Assert.Catch<InvalidOperationException>(() => service.SetTestSpeed(10, false, isHostCaller: true));
        Assert.That(viServiceEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(viServiceEx!.Message, Is.EqualTo("Công cụ thử nghiệm chỉ hoạt động khi đã bật chế độ thử."));

        speedController.ConfigureTestMode(false);
        Assert.That(speedController.TryUpdate(10, false, true, "host", out var viOffErr), Is.False);
        Assert.That(viOffErr, Does.Contain("Chế độ thử nghiệm"));

        speedController.ConfigureTestMode(true);
        Assert.That(speedController.Reset(isHostCaller: false, "remote", out var viHostErr), Is.False);
        Assert.That(viHostErr, Does.Contain("máy chạy HNMO"));
    }

    /// <summary>Verifies <see cref="TestTools"/> UI never exposes raw system exception messages to the host.</summary>
    [Test]
    public void TestToolsUi_HidesRawSystemErrors_InEnAndVi()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = true;
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewContext()).Throws(new InvalidOperationException("NpgsqlException: 127.0.0.1:5432 secret-stack"));

        using var bunit = new BunitContext();
        bunit.Services.AddSingleton(provider.Object);
        bunit.ComponentFactories.AddStub<Breadcrumb>();
        bunit.AddAuthorization().SetAuthorized("admin").SetRoles(AdminRoles.Administrator);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var page = bunit.Render<TestTools>();
        page.Find("#test-tools-create-accounts").Click();
        var enMessage = page.Find("#test-tools-message").TextContent;
        Assert.That(enMessage, Is.EqualTo("That action could not be completed. Check the server logs and try again."));
        Assert.That(enMessage, Does.Not.Contain("NpgsqlException").And.Not.Contain("127.0.0.1"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        page.Find("#test-tools-create-accounts").Click();
        var viMessage = page.Find("#test-tools-message").TextContent;
        Assert.That(viMessage, Is.EqualTo("Không thể thực hiện thao tác này. Vui lòng kiểm tra nhật ký server và thử lại."));
        Assert.That(viMessage, Does.Not.Contain("NpgsqlException").And.Not.Contain("127.0.0.1"));
    }

    /// <summary>Verifies <see cref="ItemTable{TItem}"/> shows EN/VI host-visible errors and hides raw exceptions.</summary>
    [Test]
    public void ItemTable_ShowsHostVisibleMessages_AndHidesRawExceptions()
    {
        var inMemory = new InMemoryPersistenceContextProvider();
        ItemStorage storage;
        Item item;
        using (var setup = inMemory.CreateNewContext())
        {
            var sword = setup.CreateNew<ItemDefinition>();
            sword.Name = "Short Sword";
            storage = setup.CreateNew<ItemStorage>();
            item = setup.CreateNew<Item>();
            item.Definition = sword;
            storage.Items.Add(item);
        }

        string? capturedModalMessage = null;
        var modalRef = new Mock<IModalReference>();
        modalRef.SetupGet(r => r.Result).Returns(Task.FromResult(ModalResult.Ok(true)));
        var modalService = new Mock<IModalService>();
        modalService
            .Setup(m => m.Show<ModalMessage>(It.IsAny<string>(), It.IsAny<ModalParameters?>(), It.IsAny<ModalOptions?>()))
            .Callback<string, ModalParameters?, ModalOptions?>((_, parameters, _) =>
            {
                capturedModalMessage = parameters?.FirstOrDefault(p => p.Key == nameof(ModalMessage.Text)).Value as string;
            })
            .Returns(modalRef.Object);

        var nextSaveBehavior = () => ValueTask.FromResult(false);
        var persistence = new Mock<IContext>();
        persistence.Setup(c => c.IsSupporting(It.IsAny<Type>())).Returns(true);
        persistence.Setup(c => c.DeleteAsync(It.IsAny<Item>())).Returns(ValueTask.FromResult(true));
        persistence.Setup(c => c.RestoreDeleted(It.IsAny<object>()));
        persistence.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(() => nextSaveBehavior());

        using var bunit = new BunitContext();
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        bunit.Services.AddSingleton(modalService.Object);
        bunit.Services.AddSingleton(new Mock<ILookupController>().Object);

        var table = bunit.Render<CascadingValue<IContext>>(outer => outer
            .Add(c => c.Value, persistence.Object)
            .AddChildContent<CascadingValue<bool>>(ro => ro
                .Add(c => c.Name, "IsReadOnly")
                .Add(c => c.Value, false)
                .AddChildContent<ItemTable<Item>>(field => field
                    .Add(f => f.Value, storage.Items)
                    .Add(f => f.ValueExpression, () => storage.Items))));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        nextSaveBehavior = () => ValueTask.FromResult(false);
        table.Find("button.btn-danger").Click();
        Assert.That(capturedModalMessage, Is.EqualTo("Could not save changes to the database."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        table.Find("button.btn-danger").Click();
        Assert.That(capturedModalMessage, Is.EqualTo("Không thể lưu thay đổi vào cơ sở dữ liệu."));

        nextSaveBehavior = () => ValueTask.FromException<bool>(new InvalidOperationException("NpgsqlException: internal pg error"));
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        table.Find("button.btn-danger").Click();
        Assert.That(capturedModalMessage, Is.EqualTo("That action could not be completed. Check the server logs and try again."));
        Assert.That(capturedModalMessage, Does.Not.Contain("NpgsqlException"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        table.Find("button.btn-danger").Click();
        Assert.That(capturedModalMessage, Is.EqualTo("Không thể thực hiện thao tác này. Vui lòng kiểm tra nhật ký server và thử lại."));
        Assert.That(capturedModalMessage, Does.Not.Contain("NpgsqlException"));
    }

    /// <summary>Verifies <see cref="CashShopCoinService.SetBalanceAsync"/> throws EN/VI <see cref="HostVisibleException"/> when save returns false.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CashShopCoinService_SaveFalse_ThrowsEnAndViHostVisibleExceptionAsync()
    {
        var account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "buyer" };
        var context = new Mock<IPlayerContext>();
        context.As<IConfigurationEditContext>().Setup(c => c.BeginConfigurationEditAsync(It.IsAny<CancellationToken>())).Returns(ValueTask.CompletedTask);
        context.Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(account);
        context.Setup(c => c.GetPendingCashShopCoinGrantsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<CashShopCoinGrant>());
        context.Setup(c => c.CreateNew<CashShopCoinGrant>(It.IsAny<object?[]>())).Returns(() => new CashShopCoinGrant());
        context.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var config = new Mock<IDataSource<GameConfiguration>>();
        config.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(context.Object);
        var service = new CashShopCoinService(provider.Object, config.Object);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await service.SetBalanceAsync("buyer", CashShopCoinType.WCoinC, 100, "set", "admin").ConfigureAwait(false));
        Assert.That(enEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(enEx!.Message, Is.EqualTo("The coin grant wasn't saved."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await service.SetBalanceAsync("buyer", CashShopCoinType.WCoinC, 100, "set", "admin").ConfigureAwait(false));
        Assert.That(viEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(viEx!.Message, Is.EqualTo("Chưa lưu được lượt cộng xu."));
    }

    /// <summary>Verifies <see cref="HnmoSkillsAdminOperationPlugIn"/> and <see cref="HnmoSkillService"/> throw EN/VI host-visible exceptions.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HnmoSkills_InvalidArgumentsAndFailedSave_ThrowEnAndViHostVisibleExceptionsAsync()
    {
        var plugIn = new HnmoSkillsAdminOperationPlugIn();
        var badArgs = new JsonObject();

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enArgEx = Assert.CatchAsync<ArgumentException>(async () =>
            await plugIn.PreviewAsync(null!, badArgs, CancellationToken.None).ConfigureAwait(false));
        Assert.That(enArgEx, Is.InstanceOf<HostVisibleArgumentException>());
        Assert.That(enArgEx!.Message, Is.EqualTo("Give characterName, characterId, skillNumber (700 to 727) and learn."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viArgEx = Assert.CatchAsync<ArgumentException>(async () =>
            await plugIn.PreviewAsync(null!, badArgs, CancellationToken.None).ConfigureAwait(false));
        Assert.That(viArgEx, Is.InstanceOf<HostVisibleArgumentException>());
        Assert.That(viArgEx!.Message, Does.Contain("characterName"));

        var persistence = new InMemoryPersistenceContextProvider();
        var config = new BasicModel.GameConfiguration();
        var knight = new BasicModel.CharacterClass { Id = Guid.NewGuid(), Number = 0, Name = "Dark Knight" };
        var skill = new BasicModel.Skill { Id = Guid.NewGuid(), Number = 703, Name = "Charge" };
        skill.QualifiedCharacters.Add(knight);
        config.CharacterClasses.Add(knight);
        config.Skills.Add(skill);

        using var seed = persistence.CreateNewPlayerContext(config);
        var account = seed.CreateNew<Account>();
        account.LoginName = "knight";
        var character = seed.CreateNew<Character>();
        character.Name = "Hero";
        character.CharacterClass = knight;
        account.Characters.Add(character);
        await seed.SaveChangesAsync().ConfigureAwait(false);

        var failingContext = new Mock<IPlayerContext>();
        failingContext.Setup(c => c.GetAccountByCharacterNameAsync("Hero", It.IsAny<CancellationToken>())).ReturnsAsync(account);
        failingContext.Setup(c => c.CreateNew<SkillEntry>(It.IsAny<object?[]>())).Returns(() => new BasicModel.SkillEntry());
        failingContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewPlayerContext(config)).Returns(failingContext.Object);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(p => p.Servers).Returns(Array.Empty<IManageableServer>());
        var skillService = new HnmoSkillService(provider.Object, source.Object, login.Object, servers.Object);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enSaveEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await skillService.SetSkillAsync("Hero", 703, true, CancellationToken.None).ConfigureAwait(false));
        Assert.That(enSaveEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(enSaveEx!.Message, Is.EqualTo("The character could not be saved."));

        character.LearnedSkills.Clear();
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viSaveEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await skillService.SetSkillAsync("Hero", 703, true, CancellationToken.None).ConfigureAwait(false));
        Assert.That(viSaveEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(viSaveEx!.Message, Is.EqualTo("Không thể lưu nhân vật."));
    }

    /// <summary>Verifies <see cref="EditAccount.ValidateRenamesAsync"/> throws EN/VI <see cref="HostVisibleException"/>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EditAccount_ValidateRenames_ThrowsEnAndViHostVisibleExceptionAsync()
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
        var account = ctx.CreateNew<Account>();
        account.LoginName = "AdminOld";
        var ch = ctx.CreateNew<Character>();
        ch.Name = "GmLegacy";
        account.Characters.Add(ch);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        var before = EditAccount.AccountSnapshot.Take(account);
        ch.Name = "HostHN";

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false));
        Assert.That(enEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(enEx!.Message, Does.Contain("matches restricted rule"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await EditAccount.ValidateRenamesAsync(ctx, account, before, source.Object).ConfigureAwait(false));
        Assert.That(viEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(viEx!.Message, Does.Contain("quy tắc hạn chế"));
    }

    /// <summary>Verifies <see cref="HostSettingsService"/>, <see cref="FolderLicence"/>, <see cref="LegacyServerImportEngine"/>, <see cref="MssqlLegacyDatabaseReader"/>, <see cref="LoggingConfigurationService"/>, <see cref="DiscordConfigurationService"/>, and <see cref="NewsStore"/> throw EN/VI host-visible exceptions.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ServicesAndGameLogic_ThrowEnAndViHostVisibleExceptionsAsync()
    {
        var hostSettingsService = new HostSettingsService(this._tempDir!);
        Directory.CreateDirectory(Path.GetDirectoryName(hostSettingsService.SettingsFilePath)!);
        var hostSettings = new HostSettings();

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enHostEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await hostSettingsService.SaveAsync(hostSettings, "NewPass123!").ConfigureAwait(false));
        Assert.That(enHostEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(enHostEx!.Message, Is.EqualTo("Changing the database password is only supported when running through HNMO.Startup."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viHostEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await hostSettingsService.SaveAsync(hostSettings, "NewPass123!").ConfigureAwait(false));
        Assert.That(viHostEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(viHostEx!.Message, Is.EqualTo("Chỉ hỗ trợ đổi mật khẩu cơ sở dữ liệu khi chạy qua HNMO.Startup."));

        var blockingFile = Path.Combine(this._tempDir!, "not-a-dir");
        await File.WriteAllTextAsync(blockingFile, "block").ConfigureAwait(false);
        DeveloperHub.StateFile = Path.Combine(blockingFile, "developer-hub.json");

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enIoEx = Assert.Catch<IOException>(() => FolderLicence.Store("lic-content"));
        Assert.That(enIoEx, Is.InstanceOf<HostVisibleIOException>());
        Assert.That(enIoEx!.Message, Is.EqualTo("The plan could not be saved in the server's save folder. Nothing was changed; please try again."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viIoEx = Assert.Catch<IOException>(() => FolderLicence.Store("lic-content"));
        Assert.That(viIoEx, Is.InstanceOf<HostVisibleIOException>());
        Assert.That(viIoEx!.Message, Does.Contain("thư mục save"));

        if (!OperatingSystem.IsWindows())
        {
            var reader = new MssqlLegacyDatabaseReader();
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var enPlatEx = Assert.CatchAsync<PlatformNotSupportedException>(async () =>
                await reader.ReadAsync("Server=localhost;").ConfigureAwait(false));
            Assert.That(enPlatEx, Is.InstanceOf<HostVisiblePlatformNotSupportedException>());
            Assert.That(enPlatEx!.Message, Does.Contain("requires Windows"));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var viPlatEx = Assert.CatchAsync<PlatformNotSupportedException>(async () =>
                await reader.ReadAsync("Server=localhost;").ConfigureAwait(false));
            Assert.That(viPlatEx, Is.InstanceOf<HostVisiblePlatformNotSupportedException>());
            Assert.That(viPlatEx!.Message, Does.Contain("yêu cầu Windows"));
        }

        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = Path.Combine(this._tempDir!, "hub-state.json");
        DeveloperHub.MachineId = "mach-host-err-tests";
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;
        var policyJson = SignFeaturePolicy(priv, DeveloperHub.MachineId, 1, now.AddMinutes(-1), now.AddDays(10), false, ["studio-content:import-server"]);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policyJson) }, DateTime.UtcNow, DateTimeOffset.UtcNow);
        var importOptions = new LegacyImportOptions { FolderPath = this._tempDir! };
        var importConfig = new BasicModel.GameConfiguration();

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enImportEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await LegacyServerImportEngine.BuildDryRunPreviewAsync(importOptions, importConfig).ConfigureAwait(false));
        Assert.That(enImportEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(enImportEx!.Message, Is.EqualTo("Server import is disabled by Hub feature policy (studio-content:import-server)."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viImportEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await LegacyServerImportEngine.BuildDryRunPreviewAsync(importOptions, importConfig).ConfigureAwait(false));
        Assert.That(viImportEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(viImportEx!.Message, Does.Contain("studio-content:import-server").And.Contain("tắt"));

        var logPath = Path.Combine(this._tempDir!, "appsettings.json");
        await File.WriteAllTextAsync(logPath, "{\"Serilog\":{\"MinimumLevel\":{\"Default\":\"Information\"}}}").ConfigureAwait(false);
        var loggingService = new LoggingConfigurationService(logPath);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enLogEx = Assert.CatchAsync<ArgumentException>(async () =>
            await loggingService.SaveMinimumLevelsAsync("Loud", []).ConfigureAwait(false));
        Assert.That(enLogEx, Is.InstanceOf<HostVisibleArgumentException>());
        Assert.That(enLogEx!.Message, Is.EqualTo("Unknown log level 'Loud'."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viLogEx = Assert.CatchAsync<ArgumentException>(async () =>
            await loggingService.SaveMinimumLevelsAsync("Loud", []).ConfigureAwait(false));
        Assert.That(viLogEx, Is.InstanceOf<HostVisibleArgumentException>());
        Assert.That(viLogEx!.Message, Is.EqualTo("Mức nhật ký không hợp lệ 'Loud'."));

        var discordPath = Path.Combine(this._tempDir!, "discord.json");
        await File.WriteAllTextAsync(discordPath, "{}").ConfigureAwait(false);
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var discordService = new DiscordConfigurationService(discordPath, new ConfigurationBuilder().AddJsonFile(discordPath).Build(), protector);
        var discordSettings = new DiscordSettings();
        discordSettings.Webhooks[DiscordChannelCategory.Notices] = "not-a-valid-webhook";

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enDiscordEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await discordService.SaveAsync(discordSettings).ConfigureAwait(false));
        Assert.That(enDiscordEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(enDiscordEx!.Message, Is.EqualTo("The Discord webhook URL for Notices is invalid."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viDiscordEx = Assert.CatchAsync<InvalidOperationException>(async () =>
            await discordService.SaveAsync(discordSettings).ConfigureAwait(false));
        Assert.That(viDiscordEx, Is.InstanceOf<HostVisibleException>());
        Assert.That(viDiscordEx!.Message, Is.EqualTo("URL webhook Discord cho Notices không hợp lệ."));

        var newsStore = new NewsStore();
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enNewsEx = Assert.Catch<ArgumentException>(() => newsStore.Upsert(new NewsPost()));
        Assert.That(enNewsEx, Is.InstanceOf<HostVisibleArgumentException>());
        Assert.That(enNewsEx!.Message, Is.EqualTo("At least one headline (English or Vietnamese) is required."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viNewsEx = Assert.Catch<ArgumentException>(() => newsStore.Upsert(new NewsPost()));
        Assert.That(viNewsEx, Is.InstanceOf<HostVisibleArgumentException>());
        Assert.That(viNewsEx!.Message, Is.EqualTo("Cần ít nhất một tiêu đề (tiếng Anh hoặc tiếng Việt)."));
    }

    /// <summary>Verifies <see cref="CharacterWriteOperations"/>, <see cref="ServerSettingsOperations"/>, and <see cref="EventRewardsOperations"/> emit localized EN/VI <see cref="AdminOperationException"/> messages.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AdminOperations_ProduceLocalizedEnAndViMessagesAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = persistence.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var executor = AdminOperationTestServices.CreateExecutor();
        var confirmations = new AdminChangeConfirmation(TimeProvider.System);
        var writeSettings = new AdminWriteSettings { ReadOnly = false };
        var login = new Mock<ILoginServer>();
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(p => p.Servers).Returns(Array.Empty<IManageableServer>());

        var charOps = new CharacterWriteOperations(persistence, source.Object, login.Object, executor, confirmations, writeSettings);
        var serverOps = new ServerSettingsOperations(persistence, servers.Object, executor, writeSettings);
        var eventOps = new EventRewardsOperations(persistence, source.Object, executor);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enCharEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await charOps.UpdateAsync("MissingHero", "{}", false, null, CancellationToken.None).ConfigureAwait(false));
        Assert.That(enCharEx!.Message, Is.EqualTo("Character not found."));

        var enServerEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await serverOps.SaveAsync(new ServerSettingsModel { ServerId = 99 }, CancellationToken.None).ConfigureAwait(false));
        Assert.That(enServerEx!.Message, Is.EqualTo("Game server #99 was not found."));

        var missingEventId = Guid.NewGuid();
        var enEventEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await eventOps.SaveRewardsForDefinitionAsync(missingEventId, Array.Empty<MiniGameRewardEntryDto>(), CancellationToken.None).ConfigureAwait(false));
        Assert.That(enEventEx!.Message, Is.EqualTo($"MiniGameDefinition {missingEventId} was not found."));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viCharEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await charOps.UpdateAsync("MissingHero", "{}", false, null, CancellationToken.None).ConfigureAwait(false));
        Assert.That(viCharEx!.Message, Is.EqualTo("Không tìm thấy nhân vật."));

        var viServerEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await serverOps.SaveAsync(new ServerSettingsModel { ServerId = 99 }, CancellationToken.None).ConfigureAwait(false));
        Assert.That(viServerEx!.Message, Is.EqualTo("Không tìm thấy server game #99."));

        var viEventEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await eventOps.SaveRewardsForDefinitionAsync(missingEventId, Array.Empty<MiniGameRewardEntryDto>(), CancellationToken.None).ConfigureAwait(false));
        Assert.That(viEventEx!.Message, Is.EqualTo($"Không tìm thấy cấu hình mini-game {missingEventId}."));
    }

    private static (Ed25519PrivateKeyParameters PrivateKey, byte[] PublicKeyPem) CreateEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pw = new PemWriter(sw);
        pw.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public));
        pw.Writer.Flush();
        return ((Ed25519PrivateKeyParameters)kp.Private, System.Text.Encoding.UTF8.GetBytes(sw.ToString()));
    }

    private static byte[] SignFeaturePolicy(
        Ed25519PrivateKeyParameters priv,
        string machineId,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        IReadOnlyList<string> disabledFeatures)
    {
        var payloadObj = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = Array.Empty<string>(),
            enabledFeatures = Array.Empty<string>(),
            disabledFeatures,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
        };

        var payloadBytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj));
        var domainPrefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var signingInput = new byte[domainPrefix.Length + payloadBytes.Length];
        domainPrefix.CopyTo(signingInput);
        payloadBytes.CopyTo(signingInput.AsSpan(domainPrefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(signingInput, 0, signingInput.Length);
        var envelope = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = Array.Empty<string>(),
            enabledFeatures = Array.Empty<string>(),
            disabledFeatures,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
            payload = Convert.ToBase64String(payloadBytes),
            signature = Convert.ToBase64String(signer.GenerateSignature()),
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }
}
