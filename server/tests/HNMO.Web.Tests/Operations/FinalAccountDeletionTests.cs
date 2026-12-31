// <copyright file="FinalAccountDeletionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Globalization;
using System.IO;
using System.Threading;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;

/// <summary>The final deletion of accounts while the seasons have databases of their own.</summary>
[TestFixture]
[NonParallelizable]
public sealed class FinalAccountDeletionTests
{
    private static readonly string[] Logins = ["finala", "finalb", "finalc"];

    private readonly Mock<IFinalAccountDeletion> _deletion = new();
    private CultureInfo _culture = null!;
    private string? _hostMode;

    /// <summary>Sets the Shared Host mode and puts three accounts into the bin.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._hostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");
        this._deletion.Reset();
        foreach (var login in Logins)
        {
            AccountDeletionStore.Upsert(new AccountDeletionStore.DeletedAccountRecord
            {
                LoginName = login,
                DeletedAtUtc = DateTime.UtcNow.AddDays(-31),
                PurgeAfterUtc = DateTime.UtcNow.AddDays(-1),
                DeletedBy = "admin",
                Reason = "Cheating",
                PreviousState = AccountState.Normal,
            });
        }
    }

    /// <summary>Restores everything.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._culture;
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, this._hostMode);
        foreach (var login in Logins)
        {
            AccountDeletionStore.Remove(login);
        }
    }

    /// <summary>Without the deletion over all seasons, nothing is deleted for good.</summary>
    [Test]
    public void NeedsTheDeletionOverAllSeasons()
    {
        Assert.That(Create(null).CanDeleteForGood(), Is.False);
        Assert.That(this.Create().CanDeleteForGood(), Is.True);
        Assert.That(async () => await Create(null).PermanentlyDeleteAccountAsync(Logins[0], default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
    }

    /// <summary>A deleted account leaves the bin and its name stays taken.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeletedAccountLeavesTheBinAsync()
    {
        this.Answer(Logins[0], new(null, null, true));

        await this.Create().PermanentlyDeleteAccountAsync(Logins[0], default).ConfigureAwait(false);

        Assert.That(AccountDeletionStore.FindByLogin(Logins[0]), Is.Null);
        Assert.That(AccountDeletionStore.IsPurgedTombstone(Logins[0]), Is.True);
    }

    /// <summary>An account which is deleted in one season can't be restored, only deleted completely; an untouched one can.</summary>
    /// <param name="hasDeleted">Whether a season's part is gone.</param>
    /// <param name="culture">The language.</param>
    /// <param name="text">A part of the message.</param>
    [TestCase(true, "en", "the next try goes on")]
    [TestCase(true, "vi", "lần sau HNMO xóa tiếp")]
    [TestCase(false, "en", "did not answer. Try again.")]
    public void InterruptedDeletionStaysInTheBin(bool hasDeleted, string culture, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        this.Answer(Logins[1], new(FinalAccountDeletionObstacle.DatabaseUnavailable, HnmoSeasonInstance.Classic, hasDeleted));

        Assert.That(
            async () => await this.Create().PermanentlyDeleteAccountAsync(Logins[1], default).ConfigureAwait(false),
            Throws.TypeOf<AdminOperationException>().With.Message.Contains(text).And.Message.Contains(HnmoSeasonInstance.Describe(HnmoSeasonInstance.Classic).DisplayName));

        Assert.That(AccountDeletionStore.FindByLogin(Logins[1])!.FinalDeletionStartedAtUtc is not null, Is.EqualTo(hasDeleted));
        Assert.That(AccountDeletionStore.IsPurgedTombstone(Logins[1]), Is.False);
        if (hasDeleted)
        {
            Assert.That(
                async () => await this.Create().RestoreDeletedAccountAsync(Logins[1], default).ConfigureAwait(false),
                Throws.TypeOf<AdminOperationException>().With.Message.Contains(culture == "vi" ? "không khôi phục được" : "can't be restored"));
        }
    }

    /// <summary>While Season 6.3's data is in the shared database, the message says what to do; in the split mode it stays as it was.</summary>
    /// <param name="isSplit">Whether Season 6.3 has its own database.</param>
    /// <param name="culture">The language.</param>
    /// <param name="hint">A part of the hint.</param>
    [TestCase(false, "en", "move the data of Season 6.3 into its own database")]
    [TestCase(false, "vi", "chuyển dữ liệu Season 6.3 sang cơ sở dữ liệu riêng")]
    [TestCase(true, "en", "move the data of Season 6.3 into its own database")]
    [TestCase(true, "vi", "chuyển dữ liệu Season 6.3 sang cơ sở dữ liệu riêng")]
    public void RefusedAccessInTheOldModeTellsToMoveTheData(bool isSplit, string culture, string hint)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, isSplit ? "shared" : null);
        this.Answer(Logins[1], new(FinalAccountDeletionObstacle.AccessRefused, HnmoSeasonInstance.Classic, false));
        var previousPath = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-settings-{Guid.NewGuid():N}.json");
        try
        {
            HostSettingsStore.Save(path, new HostSettings { ClassicEnabled = true });
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, path);

            var error = Assert.ThrowsAsync<AdminOperationException>(async () => await this.Create().PermanentlyDeleteAccountAsync(Logins[1], default).ConfigureAwait(false));

            Assert.That(error!.Message.Contains(hint, StringComparison.Ordinal), Is.EqualTo(!isSplit), error.Message);
            Assert.That(AccountDeletionStore.FindByLogin(Logins[1])!.FinalDeletionStartedAtUtc, Is.Null);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, previousPath);
            File.Delete(path);
        }
    }

    /// <summary>An offer on the market of a season stops it before anything is deleted, and the message names it.</summary>
    [Test]
    public void OpenBusinessStopsTheDeletion()
    {
        var path = HnmoStateStore.ResolveRealmStateFilePath(HnmoStateStore.StateFileName, HnmoSeasonInstance.Classic)!;
        Assume.That(File.Exists(path), Is.False);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, """{"sections":{"itemMarket":{"Listings":[{"SellerLogin":"@"}]}}}""".Replace("@", Logins[0]));
            Assert.That(
                async () => await this.Create().PermanentlyDeleteAccountAsync(Logins[0], default).ConfigureAwait(false),
                Throws.TypeOf<AdminOperationException>().With.Message.Contains("on the market").And.Message.Contains(HnmoSeasonInstance.Describe(HnmoSeasonInstance.Classic).DisplayName));
        }
        finally
        {
            File.Delete(path);
        }

        this._deletion.Verify(d => d.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(AccountDeletionStore.FindByLogin(Logins[0])!.FinalDeletionStartedAtUtc, Is.Null);
    }

    /// <summary>One account which can't be deleted doesn't stop the others.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PurgeGoesOnWithTheOthersAsync()
    {
        this.Answer(Logins[0], new(null, null, true));
        this.Answer(Logins[1], new(FinalAccountDeletionObstacle.OpenPayment, HnmoSeasonInstance.SeasonNine, false));
        this.Answer(Logins[2], new(null, null, true));

        var result = await this.Create().PurgeExpiredDeletedAccountsAsync(default).ConfigureAwait(false);

        Assert.That(result["purged"]!.AsArray().Select(n => n!.ToString()), Is.SupersetOf(new[] { Logins[0], Logins[2] }));
        Assert.That(result["postponed"]!.AsArray().Select(n => n!.ToString()), Has.One.Contains(Logins[1]));
        Assert.That(AccountDeletionStore.FindByLogin(Logins[1]), Is.Not.Null);
    }

    /// <summary>When leftover cleanup fails after account deletion, tombstone is still recorded and the next run can retry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteLeftoversFailure_StillRecordsTombstoneAndRetriesOnNextRunAsync()
    {
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, null);
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration cfg;
        using (var setup = provider.CreateNewContext())
        {
            cfg = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var pctx = provider.CreateNewPlayerContext(cfg))
        {
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = Logins[0];
            acc.State = AccountState.Banned;
            var ch = pctx.CreateNew<Character>();
            ch.Name = "RetryHero";
            acc.Characters.Add(ch);
            await pctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var cfgSource = new Mock<IDataSource<GameConfiguration>>();
        cfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);

        var deletion = new Mock<IFinalAccountDeletion>();
        deletion.SetupSequence(d => d.DeleteLeftoversAsync(
                Logins[0],
                It.IsAny<Guid>(),
                It.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1),
                It.Is<IReadOnlyList<string>>(names => names.Contains("RetryHero")),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("transient db failure"))
            .Returns(ValueTask.CompletedTask);

        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var ops = new AccountWriteOperations(provider, cfgSource.Object, login.Object, AdminOperationTestServices.CreateExecutor(), null, deletion.Object);

        // First run: account is deleted, DeleteLeftoversAsync fails -> logs & continues, tombstone recorded, record kept with char ids/names.
        await ops.PermanentlyDeleteAccountAsync(Logins[0], default).ConfigureAwait(false);
        Assert.That(AccountDeletionStore.IsPurgedTombstone(Logins[0]), Is.True);
        var pending = AccountDeletionStore.FindByLogin(Logins[0]);
        Assert.That(pending, Is.Not.Null);
        Assert.That(pending!.DeletedAccountId, Is.Not.Null);
        Assert.That(pending.DeletedCharacterNames, Does.Contain("RetryHero"));

        // Second run: account is already gone, DeleteLeftoversAsync is retried with saved account/char ids & names, and record is removed.
        await ops.PermanentlyDeleteAccountAsync(Logins[0], default).ConfigureAwait(false);
        Assert.That(AccountDeletionStore.FindByLogin(Logins[0]), Is.Null);
        deletion.Verify(
            d => d.DeleteLeftoversAsync(
                Logins[0],
                pending.DeletedAccountId!.Value,
                It.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1),
                It.Is<IReadOnlyList<string>>(names => names.Contains("RetryHero")),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));

        // Legacy record without the new fields still deserializes cleanly.
        var legacy = System.Text.Json.JsonSerializer.Deserialize<AccountDeletionStore.DeletedAccountRecord>(
            """{"loginName":"legacyuser","deletedAtUtc":"2026-01-01T00:00:00Z","purgeAfterUtc":"2026-02-01T00:00:00Z","deletedBy":"admin","reason":"old","previousState":0}""",
            new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
        Assert.That(legacy?.LoginName, Is.EqualTo("legacyuser"));
        Assert.That(legacy?.DeletedAccountId, Is.Null);
    }

    private static AccountWriteOperations Create(IFinalAccountDeletion? deletion)
    {
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        return new AccountWriteOperations(new InMemoryPersistenceContextProvider(), null, login.Object, AdminOperationTestServices.CreateExecutor(), null, deletion);
    }

    private AccountWriteOperations Create() => Create(this._deletion.Object);

    private void Answer(string login, FinalAccountDeletionResult result)
        => this._deletion.Setup(d => d.DeleteAsync(login, It.IsAny<CancellationToken>())).ReturnsAsync(result);
}
