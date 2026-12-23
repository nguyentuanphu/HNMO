// <copyright file="MaintenanceToolsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;
using Account = HNMO.DataModel.Entities.Account;
using Character = HNMO.DataModel.Entities.Character;

/// <summary>
/// bUnit tests for the admin panel Maintenance Tools page (<c>/maintenance-tools</c>).
/// </summary>
[TestFixture]
public sealed class MaintenanceToolsPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private Mock<IToastService> _toasts = null!;
    private Mock<IControlBridgeClient> _bridge = null!;
    private CultureInfo _previousUiCulture = null!;
    private InMemoryAdminAuditRepository _audit = null!;
    private Serials _serials = null!;

    /// <summary>Sets up bUnit context with seeded maintenance issues.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._toasts = new Mock<IToastService>();
        this._bridge = new Mock<IControlBridgeClient>();
        this.SetBackup(ok: true, databases: true);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            config.MaximumLevel = 400;
            var levelAttr = setup.CreateNew<AttributeDefinition>();
            levelAttr.Id = Stats.Level.Id;
            levelAttr.Designation = "Level";
            config.Attributes.Add(levelAttr);
            await setup.SaveChangesAsync().ConfigureAwait(false);

            using var pctx = provider.CreateNewPlayerContext(config);
            var old = pctx.CreateNew<Account>();
            old.LoginName = "staleuser";
            old.RegistrationDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "player1";
            acc.RegistrationDate = DateTime.UtcNow;
            var ch = pctx.CreateNew<Character>();
            ch.Name = "HeroOne";
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(levelAttr, 5f));
            ch.Experience = -50;
            ch.Inventory = pctx.CreateNew<ItemStorage>();
            var serial = Guid.NewGuid();
            ch.Inventory.Items.Add(new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Serial = serial, ItemSlot = 12 });
            ch.Inventory.Items.Add(new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Serial = serial, ItemSlot = 13 });
            acc.Characters.Add(ch);
            await pctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        this._audit = new InMemoryAdminAuditRepository();
        this._serials = new Serials(provider, config);
        var ops = new MaintenanceToolsOperations(provider, source.Object, AdminOperationTestServices.CreateExecutor(audit: this._audit), TimeProvider.System, itemSerials: this._serials);

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton(ops);
        this._context.Services.AddSingleton(this._toasts.Object);
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(this._bridge.Object);
        this._context.Services.AddSingleton(Mock.Of<ILogger<MaintenanceTools>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Restores culture and disposes bUnit.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>Verifies help toggle, dry-run preview, audited apply, and backup link.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PreviewsAppliesFixesAndShowsHelpAsync()
    {
        var cut = this._context.Render<MaintenanceTools>();
        Assert.That(cut.Find("details.page-help").TextContent, Contains.Substring("Dry-run first"));
        Assert.That(cut.Markup, Contains.Substring("href=\"server-control\""));

        cut.Find("#mt-inactive-preview").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#mt-inactive-table").TextContent, Contains.Substring("staleuser")), LoadTimeout);
        cut.Find("#mt-inactive-apply").Click();
        cut.Find("#mt-confirm-yes").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#mt-inactive-none"), Has.Count.EqualTo(1)), LoadTimeout);

        cut.Find("#mt-exp-preview").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#mt-exp-table").TextContent, Contains.Substring("HeroOne")), LoadTimeout);
        cut.Find("#mt-exp-apply").Click();
        cut.Find("#mt-confirm-yes").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#mt-exp-none"), Has.Count.EqualTo(1)), LoadTimeout);

        var (entries, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(entries, Has.Count.EqualTo(2));
    }

    /// <summary>Nothing changes without the host's yes, or without a backup which holds the databases.</summary>
    /// <param name="culture">The language of the page.</param>
    /// <param name="ok">Whether the launcher made a backup.</param>
    /// <param name="databases">Whether the backup holds the databases.</param>
    /// <param name="message">A part of the message.</param>
    /// <returns>The task.</returns>
    [TestCase("en", false, false, "Nothing was changed")]
    [TestCase("vi", true, false, "Chưa thay đổi gì")]
    public async Task ChangesNothingWithoutYesAndBackupAsync(string culture, bool ok, bool databases, string message)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        this.SetBackup(ok, databases);
        var cut = this._context.Render<MaintenanceTools>();
        cut.Find("#mt-exp-preview").Click();
        cut.WaitForElement("#mt-exp-table", LoadTimeout);

        cut.Find("#mt-exp-apply").Click();
        cut.Find("#mt-confirm-no").Click();
        Assert.That(cut.FindAll("#mt-confirm"), Is.Empty);
        this._bridge.Verify(b => b.CreateBackupAsync(It.IsAny<CancellationToken>()), Times.Never);

        cut.Find("#mt-exp-apply").Click();
        cut.Find("#mt-confirm-yes").Click();
        cut.WaitForAssertion(() => this._toasts.Verify(t => t.ShowError(It.Is<string>(text => text.StartsWith(message, StringComparison.Ordinal))), Times.Once), LoadTimeout);
        var (entries, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(entries, Is.Empty);

        cut.Find("#mt-exp-apply").Click();
        cut.Find("#mt-exp-preview").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#mt-confirm"), Is.Empty, "a new preview takes the question back"), LoadTimeout);
    }

    /// <summary>The list shows each copy; one copy or all marked ones are removed after a yes.</summary>
    /// <param name="all">Whether the button for all copies is used.</param>
    [Test]
    public void RemovesCopiesAfterAYes([Values] bool all)
    {
        var cut = this._context.Render<MaintenanceTools>();
        cut.Find("#mt-dupe-preview").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#mt-dupe-table tbody tr"), Has.Count.EqualTo(2)), LoadTimeout);
        Assert.That(cut.Find("#mt-dupe-table").TextContent, Contains.Substring("Bag of HeroOne").And.Contains("Stays").And.Contains("Copy"));
        if (all)
        {
            cut.Find("#mt-dupe-apply").Click();
        }
        else
        {
            cut.FindAll(".mt-dupe-pick")[0].Change(true);
            cut.FindAll(".mt-dupe-pick")[1].Change(true);
            cut.Find("#mt-dupe-apply-picked").Click();
            Assert.That(cut.FindAll("#mt-confirm"), Is.Empty, "one copy must stay");
            cut.FindAll(".mt-dupe-pick")[1].Change(false);
            cut.Find("#mt-dupe-apply-picked").Click();
        }

        Assert.That(this._serials.Rows, Has.Count.EqualTo(2));
        cut.Find("#mt-confirm-yes").Click();
        cut.WaitForElement("#mt-dupe-none", LoadTimeout);
        this._bridge.Verify(b => b.CreateBackupAsync(It.IsAny<CancellationToken>()), Times.Once);
        this._toasts.Verify(t => t.ShowSuccess(It.IsAny<string>()), Times.Once);
    }

    /// <summary>Verifies Vietnamese localization renders properly.</summary>
    [Test]
    public void RendersVietnameseLabels()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var cut = this._context.Render<MaintenanceTools>();
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Công cụ bảo trì"));
    }

    private void SetBackup(bool ok, bool databases) => this._bridge
        .Setup(b => b.CreateBackupAsync(It.IsAny<CancellationToken>()))
        .ReturnsAsync(new ControlBridgeResult<BackupResultDto>(ok, true, ok ? 200 : 400, ok ? new BackupResultDto(databases) : null, null));

    /// <summary>The two copies of the hero, as long as they are there.</summary>
    private sealed class Serials(InMemoryPersistenceContextProvider provider, GameConfiguration configuration) : IItemSerialDatabase
    {
        public IReadOnlyList<DuplicateItemRow> Rows => this.FindDuplicates();

        public int AssignMissing() => 0;

        public IReadOnlyList<DuplicateItemRow> FindDuplicates()
        {
            using var context = provider.CreateNewPlayerContext(configuration);
            var hero = context.GetAccountByLoginNameAsync("player1").AsTask().GetAwaiter().GetResult()!.Characters.Single();
            var rows = hero.Inventory!.Items
                .Select(i => new DuplicateItemRow(i.Serial!.Value, ((HNMO.Persistence.IIdentifiable)i).Id, null, "inventory", hero.Name, "player1", "Blade", i.Level))
                .OrderBy(r => r.ItemId)
                .ToList();
            return rows.Count > 1 ? rows : [];
        }
    }
}
