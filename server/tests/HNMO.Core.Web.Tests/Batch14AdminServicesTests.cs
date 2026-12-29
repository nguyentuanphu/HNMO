// <copyright file="Batch14AdminServicesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Null-safety, validation, and structured audit-log tests for Batch #14 admin services.</summary>
[TestFixture]
internal sealed class Batch14AdminServicesTests
{
    /// <summary>AccountController validates parameters/body and logs mutating actions without exposing passwords.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountControllerValidatesAndAuditsAsync()
    {
        var acc = new Model.Account { LoginName = "alice", EMail = "a@example.com", State = AccountState.Normal };
        var logger = new ListLogger<AccountController>();
        var ctrl = new AccountController(new StubAccountStore(acc), logger);

        Assert.That(await ctrl.SetStateAsync(" ", new AccountStateChange { State = AccountState.Banned }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.SetStateAsync("alice", null!, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.SetStateAsync("alice", new AccountStateChange { State = (AccountState)999 }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());

        Assert.That(await ctrl.SetPasswordAsync(" ", new AccountPasswordChange { NewPassword = "ValidPassword1!" }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.SetPasswordAsync("alice", null!, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.SetPasswordAsync("alice", new AccountPasswordChange { NewPassword = " " }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());

        Assert.That(await ctrl.SetStateAsync("alice", new AccountStateChange { State = AccountState.Banned }, default).ConfigureAwait(false), Is.TypeOf<NoContentResult>());
        Assert.That(await ctrl.SetPasswordAsync("alice", new AccountPasswordChange { NewPassword = "NewSecret123!" }, default).ConfigureAwait(false), Is.TypeOf<NoContentResult>());

        Assert.That(logger.Messages, Has.Count.EqualTo(2));
        Assert.That(logger.Messages[0], Does.Contain("alice").And.Contain("Banned"));
        Assert.That(logger.Messages[1], Does.Contain("alice").And.Not.Contain("NewSecret123!"));
    }

    /// <summary>CashShopController validates inputs and emits a structured audit log on grant.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CashShopControllerValidatesAndAuditsAsync()
    {
        var logger = new ListLogger<CashShopController>();
        var ctrl = new CashShopController(new StubCoinGrantService(), logger);

        Assert.That(await ctrl.GrantAsync(" ", new CashShopCoinGrantRequest { CoinType = CashShopCoinType.WCoinC, Amount = 10 }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.GrantAsync("alice", null!, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.GrantAsync("alice", new CashShopCoinGrantRequest { CoinType = (CashShopCoinType)99, Amount = 10 }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.GrantAsync("alice", new CashShopCoinGrantRequest { CoinType = CashShopCoinType.WCoinC, Amount = 0 }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.GrantAsync("alice", new CashShopCoinGrantRequest { CoinType = CashShopCoinType.WCoinC, Amount = 10, Reason = new string('r', 201) }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await ctrl.GrantAsync("alice", new CashShopCoinGrantRequest { CoinType = CashShopCoinType.WCoinC, Amount = 10, Reference = new string('x', 101) }, default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());

        Assert.That(await ctrl.GrantAsync("alice", new CashShopCoinGrantRequest { CoinType = CashShopCoinType.WCoinC, Amount = 50 }, default).ConfigureAwait(false), Is.TypeOf<OkObjectResult>());
        Assert.That(logger.Messages.Single(), Does.Contain("alice").And.Contain("50").And.Contain("WCoinC"));
    }

    /// <summary>Remaining REST controllers reject blank/whitespace route parameters with 400 and PlayerController audits disconnects.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherControllersRejectBlankParametersAndAuditDisconnectAsync()
    {
        Assert.That(await new CharacterController().GetAsync(" ", default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That((await new ServerController([]).IsOnlineAsync(" ").ConfigureAwait(false)).Result, Is.TypeOf<BadRequestResult>());
        Assert.That(await new NetworkArchiveController().DownloadAsync(" ", default).ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await new ByteArrayDownloadController(null!).DownloadAsync(" ", Guid.NewGuid(), "Data").ConfigureAwait(false), Is.TypeOf<BadRequestResult>());
        Assert.That(await new ByteArrayDownloadController(null!).DownloadAsync("HNMO.DataModel.Entities.Account", Guid.NewGuid(), " ").ConfigureAwait(false), Is.TypeOf<BadRequestResult>());

        var logger = new ListLogger<PlayerController>();
        var svc = new LoggedInAccountService([new LoggedInAccount("alice", "Alice", null, 1, 1)]);
        var playerCtrl = new PlayerController(svc, logger);
        Assert.That(await playerCtrl.DisconnectAsync("alice").ConfigureAwait(false), Is.TypeOf<OkObjectResult>());
        Assert.That(logger.Messages.Single(), Does.Contain("alice"));
    }

    /// <summary>ConfigurationSearchIndexCache rejects null configuration and disposed usage.</summary>
    [Test]
    public void ConfigurationSearchIndexCacheGuardsNullAndDisposed()
    {
        using var cache = new ConfigurationSearchIndexCache();
        Assert.ThrowsAsync<ArgumentNullException>(async () => await cache.EnsureLoadedAsync(null!).ConfigureAwait(false));
        cache.Dispose();
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await cache.EnsureLoadedAsync(new Model.GameConfiguration()).ConfigureAwait(false));
    }

    /// <summary>Backend operation services reject blank identifiers, invalid enums, negative IDs, and malformed patch values.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OperationsRejectInvalidInputsWithInvalidInputKindAsync()
    {
        var audit = new RecordingAuditRepo();
        var ctx = new StaticActorContext(new AdminActor("1", "admin", "panel", ["Administrator"]));
        var confirmations = new AdminChangeConfirmation();
        var writeSettings = new AdminWriteSettings { ReadOnly = false };
        var exec = new AdminOperationExecutor(ctx, audit, writeSettings, new AdminAuditSettings(), NullLogger<AdminOperationExecutor>.Instance);

        var accountOps = new AccountWriteOperations(exec);
        AssertInvalid(() => accountOps.SetStateAsync(" ", AccountState.Normal));
        AssertInvalid(() => accountOps.SetStateAsync("alice", (AccountState)999));
        AssertInvalid(() => accountOps.ResetPasswordAsync(" ", "Valid123!"));
        AssertInvalid(() => accountOps.SoftDeleteAsync(" "));
        AssertInvalid(() => accountOps.RestoreAsync(" "));
        AssertInvalid(() => accountOps.PermanentDeleteAsync(" "));

        var charOps = new CharacterWriteOperations(exec);
        AssertInvalid(() => charOps.DisconnectAsync(" "));
        AssertInvalid(() => charOps.BanAsync(" ", "reason"));
        AssertInvalid(() => charOps.AddItemAsync(" ", 0, 1, 0));

        var liveOps = new LiveGameOperations(exec);
        AssertInvalid(() => liveOps.GetPlayerAsync(" "));
        AssertInvalid(() => liveOps.TeleportPlayerAsync(" ", 0, 1, 1));
        AssertInvalid(() => liveOps.SetPlayerLevelAsync(" ", 10));

        var cashOps = new CashShopOperations(exec);
        AssertInvalid(() => cashOps.GetBalanceAsync(" "));
        AssertInvalid(() => cashOps.GrantAsync(" ", CashShopCoinType.WCoinC, 10));
        AssertInvalid(() => cashOps.GrantAsync("alice", (CashShopCoinType)99, 10));

        var siegeOps = new CastleSiegeOperations(exec);
        AssertInvalid(() => siegeOps.RemoveRegistrationAsync(-1, Guid.NewGuid(), "reason"));
        AssertInvalid(() => siegeOps.ResetCycleAsync(-1, "reason"));
        AssertInvalid(() => siegeOps.SetOwnerAsync(-1, "Guild", "reason"));
        AssertInvalid(() => siegeOps.SetStateAsync(-1, "Idle", "reason"));

        var revertOps = new AuditRevertOperations(exec);
        AssertInvalid(() => revertOps.RevertAsync(Guid.Empty));

        var map = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 0, Name = "Lorencia" };
        var spawn = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), Quantity = 1, Direction = Direction.East };
        map.MonsterSpawns.Add(spawn);
        var cfg = new Model.GameConfiguration();
        cfg.Maps.Add(map);

        var configOps = new ConfigurationWriteOperations(exec, cfg, confirmations, writeSettings);
        AssertInvalid(() => configOps.CreateAsync(" ", Guid.Empty, "Maps", "{}"));
        AssertInvalid(() => configOps.CreateAsync("GameConfiguration", Guid.Empty, " ", "{}"));
        AssertInvalid(() => configOps.UpdateAsync(" ", Guid.NewGuid(), "{}"));
        AssertInvalid(() => configOps.DeleteAsync(" ", Guid.Empty, "Maps", Guid.NewGuid()));

        var badNullPreview = await configOps.UpdateAsync("GameConfiguration", cfg.Id, "{\"ExperienceRate\":null}", apply: false).ConfigureAwait(false);
        var badNullToken = badNullPreview["confirmationToken"]!.GetValue<string>();
        AssertInvalid(() => configOps.UpdateAsync("GameConfiguration", cfg.Id, "{\"ExperienceRate\":null}", apply: true, badNullToken));

        var taskOps = new ConfigurationTaskOperations(exec, confirmations, writeSettings, cfg);
        var badEnumPreview = await taskOps.SpawnsUpdateAsync(spawn.Id, "{\"Direction\":\"NotADirection\"}", apply: false).ConfigureAwait(false);
        var badEnumToken = badEnumPreview["confirmationToken"]!.GetValue<string>();
        AssertInvalid(() => taskOps.SpawnsUpdateAsync(spawn.Id, "{\"Direction\":\"NotADirection\"}", apply: true, badEnumToken));

        var badSpawnNullPreview = await taskOps.SpawnsUpdateAsync(spawn.Id, "{\"Quantity\":null}", apply: false).ConfigureAwait(false);
        var badSpawnNullToken = badSpawnNullPreview["confirmationToken"]!.GetValue<string>();
        AssertInvalid(() => taskOps.SpawnsUpdateAsync(spawn.Id, "{\"Quantity\":null}", apply: true, badSpawnNullToken));

        static void AssertInvalid<T>(Func<ValueTask<T>> call)
        {
            var ex = Assert.ThrowsAsync<AdminOperationException>(async () => await call().ConfigureAwait(false));
            Assert.That(ex?.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
        }
    }

    private sealed class StubAccountStore(Model.Account account) : AccountController.IAccountStore
    {
        public Task<IReadOnlyList<Account>> SearchByEmailAsync(string emailSubstring, int maxCount, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Account>>([account]);

        public Task<Account?> FindByLoginNameAsync(string loginName, CancellationToken cancellationToken)
            => Task.FromResult<Account?>(string.Equals(loginName, account.LoginName, StringComparison.Ordinal) ? account : null);

        public Task SaveAsync(Account updated, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class StubCoinGrantService : CashShopController.ICoinGrantService
    {
        public Task<CashShopCoinGrant?> GrantAsync(string loginName, CashShopCoinGrantRequest request, CancellationToken cancellationToken)
            => Task.FromResult<CashShopCoinGrant?>(new Model.CashShopCoinGrant { CoinType = request.CoinType, Amount = request.Amount });
    }

    private sealed class StaticActorContext(AdminActor actor) : IAdminOperationContext
    {
        public ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken) => ValueTask.FromResult(actor);
    }

    private sealed class RecordingAuditRepo : IAdminAuditRepository
    {
        private readonly List<AdminAuditEntry> _entries = [];

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken)
            => ValueTask.FromResult(this._entries.FirstOrDefault(e => e.Id == id));

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken)
        {
            this._entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        public ValueTask CompleteAsync(Guid id, string status, string? resultJson, string? errorMessage, CancellationToken cancellationToken)
        {
            var existing = this._entries.FirstOrDefault(e => e.Id == id);
            if (existing is not null)
            {
                existing.Status = status;
                existing.ResultJson = resultJson;
                existing.ErrorMessage = errorMessage;
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken)
            => ValueTask.FromResult<(IReadOnlyList<AdminAuditEntry>, int)>((this._entries, this._entries.Count));
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Messages.Add(formatter(state, exception));
    }
}
