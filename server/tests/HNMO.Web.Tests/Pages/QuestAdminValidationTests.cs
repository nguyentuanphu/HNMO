// <copyright file="QuestAdminValidationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Failing-first and regression tests verifying hard quest-limit validation across Admin Panel forms,
/// child-collection creation (<c>ItemTable</c>), <see cref="ConfigurationWriteOperations"/>, and JSON backup import
/// in both English and Vietnamese.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class QuestAdminValidationTests
{
    private CultureInfo _previousCulture = null!;
    private CultureInfo _previousUiCulture = null!;

    /// <summary>Preserves the ambient thread cultures around each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentCulture;
        this._previousUiCulture = CultureInfo.CurrentUICulture;
    }

    /// <summary>Restores the ambient thread cultures after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentCulture = this._previousCulture;
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>
    /// Verifies that submitting an oversized <see cref="QuestDefinition"/> in <see cref="EditConfig"/>
    /// blocks persistence and renders a clear localized validation error in both English and Vietnamese.
    /// </summary>
    /// <param name="cultureCode">The UI culture (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task EditConfig_OversizedQuest_ShowsLocalizedValidationErrorAndDoesNotSaveAsync(string cultureCode)
    {
        SetUiCulture(cultureCode);

        var (config, quest, _) = BuildConfigWithCustomQuest(conditionCount: 6, wireRewardCount: 1);
        var contextMock = CreateTrackedContextMock(config, quest);
        var sourceMock = CreateDataSourceMock(config, contextMock.Object, quest);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        var toast = new Mock<IToastService>();
        ConfigureEditServices(bunit, sourceMock.Object, Mock.Of<IPersistenceContextProvider>(), toast.Object, new TestModalService(true));

        var editor = bunit.Render<EditConfig>(p => p
            .Add(e => e.TypeString, typeof(QuestDefinition).FullName!)
            .Add(e => e.Id, quest.GetId()));
        editor.WaitForState(() => editor.FindAll("form").Count == 1);

        await editor.Find("form").SubmitAsync().ConfigureAwait(false);

        contextMock.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        var validationText = string.Join(" ", editor.FindAll(".validation-errors, .validation-message").Select(e => e.TextContent));
        AssertLocalizedConditionError(validationText, cultureCode, conditionCount: 6);
    }

    /// <summary>
    /// Verifies that adding a 6th condition through the <c>ItemTable</c> child-creation modal on <see cref="EditConfig"/>
    /// validates the owning <see cref="QuestDefinition"/>, cancels saving, and shows a localized error in both English and Vietnamese.
    /// </summary>
    /// <param name="cultureCode">The UI culture (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task ItemTable_AddingSixthConditionOnQuest_RejectsWithLocalizedMessageAndDoesNotSaveAsync(string cultureCode)
    {
        SetUiCulture(cultureCode);

        var (config, quest, itemDef) = BuildConfigWithCustomQuest(conditionCount: 5, wireRewardCount: 1);
        var sixthRequirement = new BasicModel.QuestItemRequirement { Item = itemDef, MinimumNumber = 1 };

        var contextMock = CreateTrackedContextMock(config, quest);
        contextMock.Setup(c => c.IsSupporting(typeof(QuestItemRequirement))).Returns(true);
        contextMock.Setup(c => c.CreateNew<QuestItemRequirement>(It.IsAny<object[]>())).Returns(sixthRequirement);
        var sourceMock = CreateDataSourceMock(config, contextMock.Object, quest);

        var modalService = new CapturingCreateModalService<QuestItemRequirement>(sixthRequirement);

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        var toast = new Mock<IToastService>();
        ConfigureEditServices(bunit, sourceMock.Object, Mock.Of<IPersistenceContextProvider>(), toast.Object, modalService);

        var editor = bunit.Render<EditConfig>(p => p
            .Add(e => e.TypeString, typeof(QuestDefinition).FullName!)
            .Add(e => e.Id, quest.GetId()));
        editor.WaitForState(() => editor.FindAll("form").Count == 1);

        var itemsTable = editor.FindComponent<ItemTable<QuestItemRequirement>>();
        var createButton = itemsTable.Find("tfoot button");
        await createButton.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(quest.RequiredItems, Has.Count.EqualTo(5), "Adding a 6th condition must be reverted when owner validation fails.");
            contextMock.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            Assert.That(modalService.Messages, Has.Count.EqualTo(1));
        });

        AssertLocalizedConditionError(modalService.Messages[0].Message, cultureCode, conditionCount: 6);
    }

    /// <summary>
    /// Verifies that <see cref="ConfigurationPatch.Validate"/> rejects an over-limit <see cref="QuestDefinition"/>
    /// with a localized error message in both English and Vietnamese.
    /// </summary>
    /// <param name="cultureCode">The UI culture (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void ConfigurationPatchValidate_OversizedQuest_RejectsWithLocalizedMessage(string cultureCode)
    {
        SetUiCulture(cultureCode);

        var (_, quest, _) = BuildConfigWithCustomQuest(conditionCount: 6, wireRewardCount: 1);
        var ex = Assert.Throws<AdminOperationException>(() => ConfigurationPatch.Validate(quest));

        Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
        AssertLocalizedConditionError(ex.Message, cultureCode, conditionCount: 6);
    }

    /// <summary>
    /// Verifies that importing a JSON backup with an oversized quest via <see cref="Setup"/> reports
    /// a localized failure message in both English and Vietnamese.
    /// </summary>
    /// <param name="cultureCode">The UI culture (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task Setup_ImportingBackupWithOversizedQuest_ShowsLocalizedFailureInEnAndViAsync(string cultureCode)
    {
        SetUiCulture(cultureCode);

        var backupProvider = new InMemoryPersistenceContextProvider();
        using (var setup = backupProvider.CreateNewContext())
        {
            var cfg = setup.CreateNew<GameConfiguration>();
            var item = setup.CreateNew<ItemDefinition>();
            item.Group = 14;
            item.Number = 15;
            item.Name = "Jewel of Chaos";
            cfg.Items.Add(item);

            var npc = setup.CreateNew<MonsterDefinition>();
            npc.Number = 257;
            npc.Designation = "Elf Soldier";
            cfg.Monsters.Add(npc);

            var quest = setup.CreateNew<QuestDefinition>();
            quest.Group = 99;
            quest.Number = 1;
            quest.Name = "Admin Limit Quest";
            quest.QuestGiver = npc;
            for (var i = 0; i < 6; i++)
            {
                var req = setup.CreateNew<QuestItemRequirement>();
                req.Item = item;
                req.MinimumNumber = 1;
                quest.RequiredItems.Add(req);
            }

            npc.Quests.Add(quest);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var emptyAdminUsers = new Mock<IAdminUserRepository>();
        emptyAdminUsers.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        using var backupStream = new MemoryStream();
        await new BackupService(backupProvider, emptyAdminUsers.Object).CreateBackupAsync(backupStream).ConfigureAwait(false);
        var backupBytes = backupStream.ToArray();

        var restoreProvider = new InMemoryPersistenceContextProvider();
        var realBackupService = new BackupService(restoreProvider, emptyAdminUsers.Object);

        var dbProvider = new Mock<IMigratableDatabaseContextProvider>();
        dbProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        dbProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        dbProvider.Setup(p => p.IsDatabaseUpToDateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        dbProvider.Setup(p => p.ReCreateDatabaseAsync(It.IsAny<bool>())).ReturnsAsync(Mock.Of<IDisposable>());
        dbProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(restoreProvider.CreateNewConfigurationContext());

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.AddAdministratorAuthorization();
        bunit.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        bunit.Services.AddSingleton(new SetupService(dbProvider.Object, plugInManager));
        bunit.Services.AddSingleton<IBackupService>(realBackupService);
        bunit.Services.AddSingleton(Mock.Of<IServerProvider>(p => p.Servers == new List<IManageableServer>()));
        bunit.ComponentFactories.AddStub<Breadcrumb>();

        var cut = bunit.Render<Setup>();
        var input = cut.FindComponent<InputFile>();
        input.UploadFiles(InputFileContent.CreateFromBinary(backupBytes, "backup.zip", contentType: "application/zip"));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("p.text-danger"), Is.Not.Empty));
        var errorText = cut.Find("p.text-danger").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(errorText, Does.Contain(Resources.BackupImportFailed));
            AssertLocalizedConditionError(errorText, cultureCode, conditionCount: 6);
        });
    }

    private static void SetUiCulture(string cultureCode)
    {
        var culture = CultureInfo.GetCultureInfo(cultureCode);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    private static void AssertLocalizedConditionError(string message, string cultureCode, int conditionCount)
    {
        Assert.That(message, Does.Contain("Admin Limit Quest"));
        if (cultureCode == "vi")
        {
            Assert.That(message, Does.Contain("Nhiệm vụ"));
            Assert.That(message, Does.Contain($"{conditionCount} điều kiện"));
        }
        else
        {
            Assert.That(message, Does.Contain("Quest "));
            Assert.That(message, Does.Contain($"{conditionCount} conditions"));
        }
    }

    private static (BasicModel.GameConfiguration Config, BasicModel.QuestDefinition Quest, BasicModel.ItemDefinition Item) BuildConfigWithCustomQuest(
        int conditionCount,
        int wireRewardCount)
    {
        var config = new BasicModel.GameConfiguration { Id = Guid.NewGuid() };
        var item = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 15, Name = "Jewel of Chaos" };
        config.Items.Add(item);

        var npc = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 257, Designation = "Elf Soldier" };
        config.Monsters.Add(npc);

        var quest = new BasicModel.QuestDefinition
        {
            Id = Guid.NewGuid(),
            Group = 99,
            Number = 1,
            Name = "Admin Limit Quest",
            QuestGiver = npc,
        };
        for (var i = 0; i < conditionCount; i++)
        {
            quest.RequiredItems.Add(new BasicModel.QuestItemRequirement
            {
                Id = Guid.NewGuid(),
                Item = item,
                MinimumNumber = 1,
            });
        }

        for (var i = 0; i < wireRewardCount; i++)
        {
            quest.Rewards.Add(new BasicModel.QuestReward
            {
                Id = Guid.NewGuid(),
                RewardType = QuestRewardType.Experience,
                Value = 500,
            });
        }

        npc.Quests.Add(quest);
        return (config, quest, item);
    }

    private static Mock<IContext> CreateTrackedContextMock(GameConfiguration config, BasicModel.QuestDefinition quest)
    {
        var context = new Mock<IContext>();
        context.Setup(c => c.GetAsync<GameConfiguration>(It.IsAny<CancellationToken>())).ReturnsAsync([config]);
        context.Setup(c => c.GetAsync<ItemDefinition>(It.IsAny<CancellationToken>())).ReturnsAsync(config.Items.ToList());
        context.Setup(c => c.GetAsync<MonsterDefinition>(It.IsAny<CancellationToken>())).ReturnsAsync(config.Monsters.ToList());
        context.Setup(c => c.GetAsync<CharacterClass>(It.IsAny<CancellationToken>())).ReturnsAsync(config.CharacterClasses.ToList());
        context.Setup(c => c.GetByIdAsync(quest.Id, typeof(QuestDefinition), It.IsAny<CancellationToken>())).ReturnsAsync(quest);
        context.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return context;
    }

    private static Mock<IDataSource<GameConfiguration>> CreateDataSourceMock(
        GameConfiguration config,
        IContext context,
        BasicModel.QuestDefinition quest)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.IsSupporting(typeof(QuestDefinition))).Returns(true);
        source.Setup(s => s.Get(quest.Id)).Returns(quest);
        source.Setup(s => s.GetAll(typeof(QuestDefinition))).Returns(new[] { quest });
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.As<IDataSource>().Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(context);
        return source;
    }

    private static void ConfigureEditServices(
        BunitContext bunit,
        IDataSource<GameConfiguration> source,
        IPersistenceContextProvider provider,
        IToastService toast,
        IModalService modal)
    {
        bunit.AddAdministratorAuthorization();
        bunit.Services.AddSingleton(source);
        bunit.Services.AddSingleton(provider);
        bunit.Services.AddSingleton(toast);
        bunit.Services.AddSingleton(modal);
        bunit.Services.AddSingleton<LoadingOverlayService>();
        bunit.Services.AddSingleton<NavigationHistory>();
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        bunit.Services.AddSingleton(Mock.Of<ILookupController>());
        bunit.Services.AddSingleton<ILogger<EditBase>>(NullLogger<EditBase>.Instance);
    }

    private sealed class CapturingCreateModalService<TItem>(TItem createdItem) : IModalService
    {
        public List<(string Title, string Message)> Messages { get; } = [];

        public IModalReference Show<TComponent>(string title, ModalParameters? parameters = null, ModalOptions? options = null)
            where TComponent : class, IComponent
            => this.Show(typeof(TComponent), title, parameters, options);

        public IModalReference Show(Type componentType, string title, ModalParameters? parameters = null, ModalOptions? options = null)
        {
            if (componentType == typeof(ModalCreateNew<TItem>))
            {
                return new FixedModalReference(ModalResult.Ok(createdItem!));
            }

            if (componentType == typeof(ModalMessage))
            {
                var message = parameters?.FirstOrDefault(p => p.Key == nameof(ModalMessage.Text)).Value?.ToString() ?? string.Empty;
                this.Messages.Add((title, message));
                return new FixedModalReference(ModalResult.Ok(true));
            }

            return new FixedModalReference(ModalResult.Cancel());
        }

        private sealed class FixedModalReference(ModalResult result) : IModalReference
        {
            public Task<ModalResult> Result { get; } = Task.FromResult(result);
        }
    }
}
