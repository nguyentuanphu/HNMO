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
    private Dictionary<string, byte> _online = null!;
    private Mock<IDataSource<GameConfiguration>> _source = null!;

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
        this._source = source;
        this._online = new Dictionary<string, byte>();
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(() => this._online);
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var ops = new MaintenanceToolsOperations(provider, source.Object, AdminOperationTestServices.CreateExecutor(audit: this._audit), TimeProvider.System, loginServer: login.Object, itemSerials: this._serials);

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
        cut.WaitForState(() => cut.FindAll("#mt-inactive-table").Any(table => table.TextContent.Contains("staleuser", StringComparison.Ordinal)), LoadTimeout);
        cut.Find("#mt-inactive-apply").Click();
        cut.WaitForElement("#mt-confirm-yes", LoadTimeout).Click();
        cut.WaitForState(() => cut.FindAll("#mt-inactive-none").Count == 1, LoadTimeout);

        cut.Find("#mt-exp-preview").Click();
        cut.WaitForState(() => cut.FindAll("#mt-exp-table").Any(table => table.TextContent.Contains("HeroOne", StringComparison.Ordinal)), LoadTimeout);
        cut.Find("#mt-exp-apply").Click();
        cut.WaitForElement("#mt-confirm-yes", LoadTimeout).Click();
        cut.WaitForState(() => cut.FindAll("#mt-exp-none").Count == 1, LoadTimeout);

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
        cut.WaitForElement("#mt-confirm-no", LoadTimeout).Click();
        cut.WaitForState(() => cut.FindAll("#mt-confirm").Count == 0, LoadTimeout);
        this._bridge.Verify(b => b.CreateBackupAsync(It.IsAny<CancellationToken>()), Times.Never);

        cut.Find("#mt-exp-apply").Click();
        cut.WaitForElement("#mt-confirm-yes", LoadTimeout).Click();
        cut.WaitForAssertion(() => this._toasts.Verify(t => t.ShowError(It.Is<string>(text => text.StartsWith(message, StringComparison.Ordinal))), Times.Once), LoadTimeout);
        var (entries, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(entries, Is.Empty);

        cut.Find("#mt-exp-apply").Click();
        cut.WaitForElement("#mt-confirm", LoadTimeout);
        cut.Find("#mt-exp-preview").Click();
        cut.WaitForState(() => cut.FindAll("#mt-confirm").Count == 0, LoadTimeout); // A new preview takes the question back.
    }

    /// <summary>The list shows each copy; one copy or all marked ones are removed after a yes.</summary>
    /// <param name="all">Whether the button for all copies is used.</param>
    [Test]
    public void RemovesCopiesAfterAYes([Values] bool all)
    {
        var cut = this._context.Render<MaintenanceTools>();
        cut.Find("#mt-dupe-preview").Click();
        cut.WaitForState(() => cut.FindAll("#mt-dupe-table tbody tr").Count == 2, LoadTimeout);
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
            cut.WaitForAssertion(() => this._toasts.Verify(t => t.ShowWarning(It.IsAny<string>()), Times.Once), LoadTimeout);
            Assert.That(cut.FindAll("#mt-confirm"), Is.Empty, "one copy must stay");
            cut.FindAll(".mt-dupe-pick")[1].Change(false);
            cut.Find("#mt-dupe-apply-picked").Click();
        }

        Assert.That(this._serials.Rows, Has.Count.EqualTo(2));
        cut.WaitForElement("#mt-confirm-yes", LoadTimeout).Click();
        cut.WaitForElement("#mt-dupe-none", LoadTimeout);
        this._bridge.Verify(b => b.CreateBackupAsync(It.IsAny<CancellationToken>()), Times.Once);
        cut.WaitForAssertion(() => this._toasts.Verify(t => t.ShowSuccess(It.IsAny<string>()), Times.Once), LoadTimeout);
    }

    /// <summary>The preview counts all accounts, and the question names those which go.</summary>
    [Test]
    public void AccountsPreviewHasNumbersAndTheQuestionNames()
    {
        var cut = this._context.Render<MaintenanceTools>();
        cut.Find("#mt-inactive-preview").Click();
        cut.WaitForElement("#mt-inactive-table", LoadTimeout);
        Assert.That(cut.Find("#mt-inactive-summary").TextContent, Does.Contain("2 player account(s) checked").And.Contain("1 can be deleted").And.Contain("1 were active since"));
        Assert.That(cut.Find("#mt-inactive-table tbody").TextContent, Does.Contain("staleuser").And.Contain("not known").And.Contain("Will be deleted"));

        cut.Find("#mt-inactive-apply").Click();
        Assert.That(cut.WaitForElement("#mt-confirm-list", LoadTimeout).TextContent, Does.Contain("staleuser"));
    }

    /// <summary>An account which is online is shown as staying, and can't be chosen.</summary>
    [Test]
    public void OnlineAccountsAreMarkedAndStay()
    {
        this._online["staleuser"] = 0;
        this._online["player1"] = 0;
        var cut = this._context.Render<MaintenanceTools>();
        cut.Find("#mt-inactive-preview").Click();
        cut.WaitForElement("#mt-inactive-table", LoadTimeout);
        Assert.That(cut.Find("#mt-inactive-table tbody").TextContent, Does.Contain("Online: stays"));
        Assert.That(cut.Find("#mt-inactive-apply").HasAttribute("disabled"), Is.True);

        cut.Find("#mt-dupe-preview").Click();
        cut.WaitForElement("#mt-dupe-table", LoadTimeout);
        Assert.That(cut.Find("#mt-dupe-table").TextContent, Does.Contain("player is online"));
        Assert.That(cut.Find("#mt-dupe-apply").HasAttribute("disabled"), Is.True);
        Assert.That(cut.FindAll(".mt-dupe-pick").All(pick => pick.HasAttribute("disabled")), Is.True);
    }

    /// <summary>A player who comes online after the preview keeps the account, and the host is told.</summary>
    [Test]
    public void AccountWhichCameOnlineStaysAndIsReported()
    {
        var cut = this._context.Render<MaintenanceTools>();
        cut.Find("#mt-inactive-preview").Click();
        cut.WaitForElement("#mt-inactive-table", LoadTimeout);
        cut.Find("#mt-inactive-apply").Click();
        var yes = cut.WaitForElement("#mt-confirm-yes", LoadTimeout);
        this._online["staleuser"] = 0;
        yes.Click();

        cut.WaitForState(() => cut.FindAll("#mt-inactive-table").Any(t => t.TextContent.Contains("Online: stays", StringComparison.Ordinal)), LoadTimeout);
        this._toasts.Verify(t => t.ShowWarning(It.Is<string>(text => text.StartsWith("Deleted 0 of 1", StringComparison.Ordinal))), Times.Once);
        this._toasts.Verify(t => t.ShowSuccess(It.IsAny<string>()), Times.Never);
    }

    /// <summary>A search which fails after a good one shows no list at all, and never "nothing found".</summary>
    /// <param name="tool">The part of the page.</param>
    [TestCase("inactive")]
    [TestCase("dupe")]
    [TestCase("exp")]
    public void FailedSearchIsNotShownAsEmpty(string tool)
    {
        var cut = this._context.Render<MaintenanceTools>();
        cut.Find($"#mt-{tool}-preview").Click();
        cut.WaitForElement($"#mt-{tool}-table", LoadTimeout);

        this._source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());
        cut.Find($"#mt-{tool}-preview").Click();
        cut.WaitForState(() => this._toasts.Invocations.Count > 0 && !cut.Find($"#mt-{tool}-preview").HasAttribute("disabled"), LoadTimeout);

        Assert.That(cut.FindAll($"#mt-{tool}-none"), Is.Empty);
        Assert.That(cut.FindAll($"#mt-{tool}-table"), Is.Empty);
        Assert.That(cut.Find($"#mt-{tool}-apply").HasAttribute("disabled"), Is.True);
    }

    /// <summary>Verifies Vietnamese localization renders properly.</summary>
    [Test]
    public void RendersVietnameseLabels()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var enCut = this._context.Render<MaintenanceTools>();
        Assert.That(enCut.Markup, Does.Contain("1.0.8").And.Contain("registration date"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var cut = this._context.Render<MaintenanceTools>();
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Công cụ bảo trì"));
        Assert.That(cut.Markup, Does.Contain("1.0.8").And.Contain("ngày đăng ký").And.Contain("season").And.Contain("Điều khiển server"));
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
