// <copyright file="AccountLoginNameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.LoginNames;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>The change of a login name on the page of an account (i404).</summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountLoginNameTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private CultureInfo _previous = null!;
    private string _save = null!;
    private BunitContext _context = null!;
    private Mock<ILoginNameCheck> _check = null!;
    private List<AdminAuditEntry> _audit = null!;
    private string _role = null!;

    /// <summary>An administrator, in English.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._save = Directory.CreateTempSubdirectory("hnmo-login-name-").FullName;
        this._check = new Mock<ILoginNameCheck>();
        this._audit = [];
        this._role = AdminRoles.Administrator;
        var repository = new Mock<IAdminAuditRepository>();
        repository.Setup(r => r.AddAsync(It.IsAny<AdminAuditEntry>(), It.IsAny<CancellationToken>()))
            .Callback((AdminAuditEntry e, CancellationToken _) => this._audit.Add(e));
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(new AdminActor("id", "test-admin", "panel", [this._role])));
        var executor = new AdminOperationExecutor(caller.Object, repository.Object, new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings { IsDemo = false });
        this._context = new();
        this._context.Services.AddLogging();
        this._context.Services.AddSingleton(this._check.Object);
        this._context.Services.AddSingleton(s => new LoginRenameOperations(executor, s) { SaveDirectory = this._save });
    }

    /// <summary>Removes the files.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        CultureInfo.CurrentUICulture = this._previous;
        await this._context.DisposeAsync().ConfigureAwait(false);
        Directory.Delete(this._save, recursive: true);
    }

    /// <summary>The host asks for another name, sees when it changes, and can take it back until then. The audit log has both names.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AsksForAnotherNameAndTakesItBackAsync()
    {
        var page = this.Render();
        Assert.That(page.Find("#account-login-name-value").TextContent, Is.EqualTo("Anna"));
        await page.Find("#account-login-name-change").ClickAsync(new()).ConfigureAwait(false);
        await page.Find("#account-login-name-new").InputAsync("Berta").ConfigureAwait(false);
        await page.Find("#account-login-name-form").SubmitAsync().ConfigureAwait(false);
        page.WaitForAssertion(() => Assert.That(page.Find("#account-login-name-waiting").TextContent, Does.Contain("Berta").And.Contain("when HNMO starts the next time")), Patience);

        var request = LoginRenameRequests.Read(this._save).Single();
        Assert.Multiple(() =>
        {
            Assert.That((request.OldName, request.NewName, request.State, request.RequestedBy), Is.EqualTo(("Anna", "Berta", LoginRenameState.Waiting, "test-admin")));
            Assert.That(this._audit.Select(e => System.Text.Json.JsonSerializer.Serialize(e)), Has.Some.Contains("Anna -> Berta").Or.Some.Contains(@"Anna -\u003E Berta").Or.Some.Contains(@"\u003E Berta"));
            Assert.That(page.FindAll("#account-login-name-change"), Is.Empty);
        });

        await page.Find("#account-login-name-cancel").ClickAsync(new()).ConfigureAwait(false);
        page.WaitForAssertion(() => Assert.That(page.FindAll("#account-login-name-waiting"), Is.Empty), Patience);
        Assert.That(LoginRenameRequests.Read(this._save), Is.Empty);
        Assert.That(page.FindAll("#account-login-name-change"), Has.Count.EqualTo(1));
    }

    /// <summary>What isn't possible is said at once, and nothing waits.</summary>
    /// <param name="newName">The new name.</param>
    /// <param name="found">What the check of the databases finds.</param>
    /// <param name="reason">The reason which the host reads.</param>
    /// <returns>The task.</returns>
    [TestCase("ab", null, LoginRenameReason.NameInvalid)]
    [TestCase("bert_a", null, LoginRenameReason.NameInvalid)]
    [TestCase("bértá", null, LoginRenameReason.NameInvalid)]
    [TestCase("ANNA", null, LoginRenameReason.NameInvalid)]
    [TestCase("HostHN", null, LoginRenameReason.NameReserved)]
    [TestCase("Berta", LoginRenameReason.NameTaken, LoginRenameReason.NameTaken)]
    [TestCase("Berta", LoginRenameReason.NameUsedBefore, LoginRenameReason.NameUsedBefore)]
    [TestCase("Berta", LoginRenameReason.CannotRead, LoginRenameReason.CannotRead)]
    public async Task SaysAtOnceWhatIsNotPossibleAsync(string newName, string? found, string reason)
    {
        this._check.Setup(c => c.CheckAsync("Anna", newName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(found is null ? null : (found, null));
        var page = this.Render();
        await page.Find("#account-login-name-change").ClickAsync(new()).ConfigureAwait(false);
        await page.Find("#account-login-name-new").InputAsync(newName).ConfigureAwait(false);
        await page.Find("#account-login-name-form").SubmitAsync().ConfigureAwait(false);
        page.WaitForAssertion(() => Assert.That(page.Find("#account-login-name-error").TextContent, Is.EqualTo(LoginRenameReason.Explain(reason).En)), Patience);
        Assert.That(LoginRenameRequests.Read(this._save), Is.Empty);
        Assert.That(page.FindAll("#account-login-name-form"), Has.Count.EqualTo(1), "the host can try another name");
    }

    /// <summary>Two accounts can't wait for the same name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ANameWhichAnotherAccountWaitsForIsTakenAsync()
    {
        LoginRenameRequests.TryAdd(this._save, "clara", "berta", "x", DateTime.UtcNow);
        var operations = this._context.Services.GetRequiredService<LoginRenameOperations>();
        Assert.That(await operations.RequestAsync("Anna", "Berta", default).ConfigureAwait(false), Is.EqualTo(LoginRenameReason.NameTaken));
        Assert.That(await operations.RequestAsync("dora", "clara", default).ConfigureAwait(false), Is.EqualTo(LoginRenameReason.NameTaken));
    }

    /// <summary>Only an administrator can ask for it or take it back.</summary>
    [Test]
    public void OnlyAdministratorsMayChangeIt()
    {
        this._role = AdminRoles.Operator;
        var operations = this._context.Services.GetRequiredService<LoginRenameOperations>();
        Assert.That(async () => await operations.RequestAsync("Anna", "Berta", default).ConfigureAwait(false), Throws.InstanceOf<Exception>());
        Assert.That(LoginRenameRequests.Read(this._save), Is.Empty);
        LoginRenameRequests.TryAdd(this._save, "Anna", "Berta", "x", DateTime.UtcNow);
        Assert.That(async () => await operations.CancelAsync("Anna", default).ConfigureAwait(false), Throws.InstanceOf<Exception>());
        Assert.That(LoginRenameRequests.Read(this._save), Has.Count.EqualTo(1));
        var page = this.Render(canWrite: false);
        Assert.That(page.FindAll("button"), Is.Empty);
    }

    /// <summary>After the change the page has both names; when it didn't happen, the page has the reason. In both languages.</summary>
    /// <param name="culture">The language.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void ShowsHowItEnded(string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        LoginRenameRequests.TryAdd(this._save, "Clara", "Anna", "x", DateTime.UtcNow);
        this.End(LoginRenameState.Done, null);
        var done = this.Render().Find("#account-login-name-done").TextContent;
        Assert.That(done, Does.Contain("Clara").And.Contain("Anna").And.Contain(culture == "vi" ? "Đã đổi từ" : "Changed from"));

        LoginRenameRequests.TryAdd(this._save, "Anna", "Berta", "x", DateTime.UtcNow);
        foreach (var reason in LoginRenameReason.All)
        {
            this.End(LoginRenameState.Refused, reason);
            var (en, vi) = LoginRenameReason.Explain(reason);
            Assert.That(this.Render().Find("#account-login-name-refused").TextContent, Does.Contain("Berta").And.Contain(culture == "vi" ? vi : en));
        }
    }

    /// <summary>Each reason has a text of its own in both languages.</summary>
    [Test]
    public void EachReasonHasItsText()
    {
        var texts = LoginRenameReason.All.Select(LoginRenameReason.Explain).ToList();
        Assert.That(texts.SelectMany(static t => new[] { t.En, t.Vi }), Is.Unique);
        Assert.That(typeof(LoginRenameReason).GetFields().Where(static f => f.IsLiteral).Select(static f => (string)f.GetValue(null)!), Is.EquivalentTo(LoginRenameReason.All));
    }

    /// <summary>With a damaged list nobody can ask for a change, and the page says so.</summary>
    [Test]
    public void ADamagedListIsShown()
    {
        File.WriteAllText(Path.Combine(this._save, LoginRenameRequests.FileName), "{");
        var page = this.Render();
        Assert.That(page.FindAll("#account-login-name-damaged"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#account-login-name-change"), Is.Empty);
    }

    /// <summary>A restored backup ends what was interrupted, and nothing else; the list itself is in no backup.</summary>
    [Test]
    public void ARestoredBackupEndsOnlyWhatWasInterrupted()
    {
        LoginRenameRequests.TryAdd(this._save, "Anna", "Berta", "x", DateTime.UtcNow);
        this.End(LoginRenameState.Undoing, null);
        LoginRenameRequests.TryAdd(this._save, "clara", "dora", "x", DateTime.UtcNow);
        Assert.That(LoginRenameRequests.IsUnfinished(this._save), Is.True);
        LoginRenameRequests.EndInterrupted(this._save, DateTime.UtcNow);
        Assert.Multiple(() =>
        {
            Assert.That(LoginRenameRequests.Read(this._save).Select(static r => (r.State, r.Reason)), Is.EquivalentTo(new[] { (LoginRenameState.Refused, LoginRenameReason.Restored), (LoginRenameState.Waiting, (string?)null) }));
            Assert.That(LoginRenameRequests.IsUnfinished(this._save), Is.False);
            Assert.That(ControlOperations.IsLeftOutOfBackup(LoginRenameRequests.FileName), Is.True);
        });

        File.WriteAllText(Path.Combine(this._save, LoginRenameRequests.FileName), "{");
        Assert.That(LoginRenameRequests.IsUnfinished(this._save), Is.True);
        LoginRenameRequests.EndInterrupted(this._save, DateTime.UtcNow);
        Assert.That(LoginRenameRequests.Read(this._save), Is.Empty);
    }

    private void End(LoginRenameState state, string? reason)
        => LoginRenameRequests.Update(this._save, LoginRenameRequests.Read(this._save)[^1] with { State = state, Reason = reason, EndedUtc = DateTime.UtcNow });

    private IRenderedComponent<AccountLoginName> Render(bool canWrite = true)
        => this._context.Render<AccountLoginName>(p => p.Add(c => c.LoginName, "Anna").Add(c => c.CanWrite, canWrite));
}
