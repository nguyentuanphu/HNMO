// <copyright file="LoginAccountEnumerationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests proving missing-account password login attempts match wrong-password lockout
/// tracking and dummy BCrypt verification across both shared/secondary realms and Season 6.3.
/// </summary>
[TestFixture]
public class LoginAccountEnumerationTests
{
    private ISharedAccountStore? _previousSharedStore;

    /// <summary>Resets shared store and login-attempt guard state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        SharedAccountStore.Current = null;
        SeasonSharedAccounts.Reset();
        SharedAccountHealth.RecordSuccess();
        LoginAttemptGuard.Reset();
        LoginAttemptGuard.Now = () => DateTime.UtcNow;
    }

    /// <summary>Restores shared store, health state, and login-attempt guard state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        LoginAttemptGuard.Now = () => DateTime.UtcNow;
        LoginAttemptGuard.Reset();
        SeasonSharedAccounts.Reset();
        SharedAccountHealth.RecordSuccess();
        SharedAccountStore.Current = this._previousSharedStore;
    }

    /// <summary>
    /// Verifies that 5 password login attempts against a missing shared account lock identically to
    /// 5 wrong-password attempts against an existing account, and that attempt 6 is refused cleanly.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task MissingSharedAccount_FiveFailedAttempts_LockIdenticallyToWrongPasswordAsync()
    {
        var store = new InMemorySharedStore();
        store.Seed(new SharedAccount(
            "real_user_enum1",
            BCrypt.Net.BCrypt.HashPassword("correct-secret-1"),
            string.Empty,
            string.Empty,
            AccountState.Normal,
            null,
            null,
            default));
        SharedAccountStore.Current = store;

        var spyBackend = new CountingRowBackend(new InMemoryHnmoPlayerStateRowBackend());
        var banService = new BanManagerService(spyBackend);

        var existingMirror = new Persistence.BasicModel.Account
        {
            LoginName = "real_user_enum1",
            PasswordHash = store.Get("real_user_enum1")!.PasswordHash,
            State = AccountState.Normal,
        };
        var playerContextMock = CreateSharedRealmContextMock(existingMirror, authResultForExisting: null);
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContextMock.Object),
            new LoginServer.LoginServer());

        var action = new LoginAction(banService);

        const string missingIp = "203.0.113.10";
        const string existingIp = "203.0.113.11";

        for (var i = 0; i < LoginAttemptGuard.MaximumFailuresPerAccount; i++)
        {
            var missingPlayer = await CreatePlayerAsync(gameContext, missingIp).ConfigureAwait(false);
            await action.LoginAsync(missingPlayer, "missing_user_enum1", "wrong-pw").ConfigureAwait(false);
            VerifyLoginResult(missingPlayer, LoginResult.InvalidPassword);

            var existingPlayer = await CreatePlayerAsync(gameContext, existingIp).ConfigureAwait(false);
            await action.LoginAsync(existingPlayer, "real_user_enum1", "wrong-pw").ConfigureAwait(false);
            VerifyLoginResult(existingPlayer, LoginResult.InvalidPassword);
        }

        Assert.That(LoginAttemptGuard.IsLocked("missing_user_enum1", missingIp), Is.True, "Missing account should lock after 5 tries just like wrong-password tries.");
        Assert.That(LoginAttemptGuard.IsLocked("real_user_enum1", existingIp), Is.True);
        Assert.That(store.FindCallsFor("missing_user_enum1"), Is.EqualTo(LoginAttemptGuard.MaximumFailuresPerAccount));

        spyBackend.ResetCounts();

        var lockedMissingPlayer = await CreatePlayerAsync(gameContext, missingIp).ConfigureAwait(false);
        await action.LoginAsync(lockedMissingPlayer, "missing_user_enum1", "wrong-pw").ConfigureAwait(false);
        VerifyLoginResult(lockedMissingPlayer, LoginResult.ConnectionClosed3Fails);

        var lockedExistingPlayer = await CreatePlayerAsync(gameContext, existingIp).ConfigureAwait(false);
        await action.LoginAsync(lockedExistingPlayer, "real_user_enum1", "wrong-pw").ConfigureAwait(false);
        VerifyLoginResult(lockedExistingPlayer, LoginResult.ConnectionClosed3Fails);

        Assert.That(store.FindCallsFor("missing_user_enum1"), Is.EqualTo(LoginAttemptGuard.MaximumFailuresPerAccount), "Attempt 6 on a locked missing account must short-circuit before hitting the shared store.");
        Assert.That(spyBackend.LoadAllCalls, Is.Zero, "Attempt 6 on a locked missing account must short-circuit before hitting moderation storage.");
    }

    /// <summary>
    /// Verifies that 20 distinct missing-account password login probes from one IP trigger the 20-per-address
    /// lockout, whereas a transient shared-database outage (<see cref="LoginResult.ConnectionError"/>) does not.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task MissingSharedAccount_TwentyDistinctUsernamesFromSameIp_TriggersPerAddressLockAsync()
    {
        const string probeIp = "203.0.113.42";
        const string outageIp = "203.0.113.43";

        var store = new InMemorySharedStore();
        store.Seed(new SharedAccount(
            "existing_victim",
            BCrypt.Net.BCrypt.HashPassword("victim-secret"),
            string.Empty,
            string.Empty,
            AccountState.Normal,
            null,
            null,
            default));
        SharedAccountStore.Current = store;

        var existingMirror = new Persistence.BasicModel.Account
        {
            LoginName = "existing_victim",
            PasswordHash = store.Get("existing_victim")!.PasswordHash,
            State = AccountState.Normal,
        };
        var playerContextMock = CreateSharedRealmContextMock(existingMirror, authResultForExisting: AccountState.Normal);
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContextMock.Object),
            new LoginServer.LoginServer());

        var verifierCalls = 0;
        var banService = new BanManagerService(new InMemoryHnmoPlayerStateRowBackend());
        var action = new LoginAction(banService, (_, _) =>
        {
            Interlocked.Increment(ref verifierCalls);
            return false;
        });

        // Outage must fail closed with ConnectionError without counting toward rate limit or running dummy BCrypt.
        store.ThrowOnFind = new TimeoutException("shared db down");
        var outagePlayer = await CreatePlayerAsync(gameContext, outageIp).ConfigureAwait(false);
        await action.LoginAsync(outagePlayer, "outage_probe_user", "pw").ConfigureAwait(false);
        VerifyLoginResult(outagePlayer, LoginResult.ConnectionError);
        Assert.That(LoginAttemptGuard.IsLocked("outage_probe_user", outageIp), Is.False);
        Assert.That(verifierCalls, Is.Zero);
        store.ThrowOnFind = null;

        for (var i = 0; i < LoginAttemptGuard.MaximumFailuresPerAddress; i++)
        {
            var probePlayer = await CreatePlayerAsync(gameContext, probeIp).ConfigureAwait(false);
            await action.LoginAsync(probePlayer, $"enum_probe_{i}", "guess").ConfigureAwait(false);
            VerifyLoginResult(probePlayer, LoginResult.InvalidPassword);
        }

        Assert.That(
            LoginAttemptGuard.IsLocked("existing_victim", probeIp),
            Is.True,
            $"Probing {LoginAttemptGuard.MaximumFailuresPerAddress} distinct missing accounts from one IP must lock the address.");

        // Attempt 21 from the locked IP is rejected cleanly before shared/DB authentication even for an existing account.
        var victimFromLockedIp = await CreatePlayerAsync(gameContext, probeIp).ConfigureAwait(false);
        await action.LoginAsync(victimFromLockedIp, "existing_victim", "victim-secret").ConfigureAwait(false);
        VerifyLoginResult(victimFromLockedIp, LoginResult.ConnectionClosed3Fails);
        Assert.That(store.FindCallsFor("existing_victim"), Is.Zero);
        playerContextMock.Verify(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Verifies that missing-account password login in <see cref="LoginAction"/> runs dummy BCrypt
    /// verification at work factor 11 and still fails closed even if a verifier delegate returns <c>true</c>.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task MissingSharedAccount_PasswordLogin_RunsDummyBCryptVerifyAndNeverAuthenticatesAsync()
    {
        var realSampleInfo = BCrypt.Net.BCrypt.InterrogateHash(BCrypt.Net.BCrypt.HashPassword("sample-account-secret"));
        var dummyInfo = BCrypt.Net.BCrypt.InterrogateHash(PasswordVerificationDefaults.DummyBCryptHash);
        Assert.Multiple(() =>
        {
            Assert.That(dummyInfo.WorkFactor, Is.EqualTo(realSampleInfo.WorkFactor), "Dummy hash must match real password BCrypt work factor.");
            Assert.That(BCrypt.Net.BCrypt.Verify("sample-account-secret", PasswordVerificationDefaults.DummyBCryptHash), Is.False);
            Assert.That(BCrypt.Net.BCrypt.Verify(string.Empty, PasswordVerificationDefaults.DummyBCryptHash), Is.False);
        });

        var store = new InMemorySharedStore();
        SharedAccountStore.Current = store;

        var playerContextMock = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContextMock.Object),
            new LoginServer.LoginServer());

        var observedCalls = new List<(string Password, string Hash)>();
        var banService = new BanManagerService(new InMemoryHnmoPlayerStateRowBackend());
        var spyAction = new LoginAction(banService, (pw, hash) =>
        {
            observedCalls.Add((pw, hash));
            return false;
        });

        var player1 = await CreatePlayerAsync(gameContext, "203.0.113.70").ConfigureAwait(false);
        await spyAction.LoginAsync(player1, "ghost_enum_1", "attempted-pass").ConfigureAwait(false);

        Assert.That(observedCalls, Has.Count.EqualTo(1), "Missing-account password login must invoke BCrypt verification once.");
        Assert.That(observedCalls[0], Is.EqualTo(("attempted-pass", PasswordVerificationDefaults.DummyBCryptHash)));
        VerifyLoginResult(player1, LoginResult.InvalidPassword);
        Assert.That(player1.Account, Is.Null);

        // Even if an injected verifier returns true, missing accounts must still be refused and never authenticate.
        var trueCalls = 0;
        var alwaysTrueAction = new LoginAction(banService, (_, hash) =>
        {
            Interlocked.Increment(ref trueCalls);
            Assert.That(hash, Is.EqualTo(PasswordVerificationDefaults.DummyBCryptHash));
            return true;
        });

        var player2 = await CreatePlayerAsync(gameContext, "203.0.113.71").ConfigureAwait(false);
        await alwaysTrueAction.LoginAsync(player2, "ghost_enum_2", "attempted-pass").ConfigureAwait(false);

        Assert.That(trueCalls, Is.EqualTo(1), "Missing-account path must execute dummy verifier check.");
        VerifyLoginResult(player2, LoginResult.InvalidPassword);
        Assert.That(player2.Account, Is.Null);
        playerContextMock.Verify(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        // Ticket login does not use BCrypt verification (even if missing from shared DB on redemption).
        var ticketVerifyCalls = 0;
        var ticketAction = new LoginAction(banService, (_, _) =>
        {
            Interlocked.Increment(ref ticketVerifyCalls);
            return false;
        });
        var tickets = new WebLoginTicketStore();
        var (ticket, _) = tickets.Issue("ghost_ticket");
        var ticketPlayer = await CreatePlayerAsync(gameContext, "203.0.113.72").ConfigureAwait(false);
        await ticketAction.LoginWithTicketAsync(ticketPlayer, "ghost_ticket", ticket, tickets).ConfigureAwait(false);

        VerifyLoginResult(ticketPlayer, LoginResult.InvalidPassword);
        Assert.That(ticketVerifyCalls, Is.Zero, "Ticket logins must not perform dummy BCrypt verification.");
    }

    /// <summary>
    /// Verifies that Season 6.3 <see cref="AccountRepository.AuthenticateAsync"/> and
    /// <see cref="AccountRepository.GetAccountByLoginNameAsync(string, string, CancellationToken)"/> invoke BCrypt dummy verification
    /// when no matching account exists, while never authenticating a missing account.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task SeasonSixAccountRepository_MissingAccount_RunsDummyBCryptVerifyAndReturnsNullAsync()
    {
        var realPasswordHash = BCrypt.Net.BCrypt.HashPassword("real-s6-password");
        var existingAccount = new Persistence.EntityFramework.Model.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "RealS6User",
            PasswordHash = realPasswordHash,
            State = AccountState.Normal,
        };
        var emptyHashAccount = new Persistence.EntityFramework.Model.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "EmptyHashUser",
            PasswordHash = string.Empty,
            State = AccountState.Normal,
        };

        await using var dbContext = new FakeAccountContext([existingAccount, emptyHashAccount]);
        var contextStack = new ContextStack();
        var provider = new NonCachingRepositoryProvider(NullLoggerFactory.Instance, null, null, contextStack);
        using var efContext = new TestEfContext(dbContext, provider);
        using var contextScope = contextStack.UseContext(efContext);

        // 1. Default verifier against existing account preserves normal S6.3 authentication.
        var defaultRepo = new AccountRepository(provider, NullLoggerFactory.Instance);
        Assert.That(await defaultRepo.AuthenticateAsync("reals6user", "real-s6-password").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        Assert.That(await defaultRepo.AuthenticateAsync("reals6user", "wrong-password").ConfigureAwait(false), Is.Null);

        // 2. Missing account in AuthenticateAsync executes dummy BCrypt verify with DummyBCryptHash.
        var authCalls = new List<(string Password, string Hash)>();
        var spyRepo = new AccountRepository(provider, NullLoggerFactory.Instance, (pw, hash) =>
        {
            authCalls.Add((pw, hash));
            return false;
        });

        var missingAuthState = await spyRepo.AuthenticateAsync("missing_s6_user", "probe-pass").ConfigureAwait(false);
        Assert.That(missingAuthState, Is.Null);
        Assert.That(authCalls, Has.Count.EqualTo(1), "S6.3 AccountRepository.AuthenticateAsync must run BCrypt verify on missing account.");
        Assert.That(authCalls[0], Is.EqualTo(("probe-pass", PasswordVerificationDefaults.DummyBCryptHash)));

        // 3. Even if the verifier returns true, missing account must never authenticate or return a row.
        var alwaysTrueCalls = new List<(string Password, string Hash)>();
        var alwaysTrueRepo = new AccountRepository(provider, NullLoggerFactory.Instance, (pw, hash) =>
        {
            alwaysTrueCalls.Add((pw, hash));
            return true;
        });

        var forgedAuthState = await alwaysTrueRepo.AuthenticateAsync("missing_s6_user", "probe-pass").ConfigureAwait(false);
        var forgedAccount = await alwaysTrueRepo.GetAccountByLoginNameAsync("missing_s6_user", "probe-pass").ConfigureAwait(false);
        var emptyHashAuthState = await alwaysTrueRepo.AuthenticateAsync("emptyhashuser", "probe-pass").ConfigureAwait(false);
        var emptyHashAccountResult = await alwaysTrueRepo.GetAccountByLoginNameAsync("emptyhashuser", "probe-pass").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(forgedAuthState, Is.Null, "Missing account must never authenticate even when verifier returns true.");
            Assert.That(forgedAccount, Is.Null, "Missing account load by login/password must never return an account.");
            Assert.That(emptyHashAuthState, Is.Null, "Empty-hash account must invoke dummy verifier and never authenticate.");
            Assert.That(emptyHashAccountResult, Is.Null, "Empty-hash account load by login/password must never succeed.");
            Assert.That(alwaysTrueCalls, Has.Count.EqualTo(4));
            Assert.That(alwaysTrueCalls[0], Is.EqualTo(("probe-pass", PasswordVerificationDefaults.DummyBCryptHash)));
            Assert.That(alwaysTrueCalls[1], Is.EqualTo(("probe-pass", PasswordVerificationDefaults.DummyBCryptHash)));
            Assert.That(alwaysTrueCalls[2], Is.EqualTo(("probe-pass", PasswordVerificationDefaults.DummyBCryptHash)));
            Assert.That(alwaysTrueCalls[3], Is.EqualTo(("probe-pass", PasswordVerificationDefaults.DummyBCryptHash)));
        });
    }

    private static async Task<IpLoginTestPlayer> CreatePlayerAsync(GameServerContext gameContext, string ipAddress)
    {
        var player = new IpLoginTestPlayer(gameContext, ipAddress);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return player;
    }

    private static void VerifyLoginResult(Player player, LoginResult expected)
    {
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(expected), Times.Once);
    }

    private static Mock<IPlayerContext> CreateSharedRealmContextMock(Persistence.BasicModel.Account existingMirror, AccountState? authResultForExisting)
    {
        var mock = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        mock.Setup(c => c.GetAccountByLoginNameAsync(existingMirror.LoginName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMirror);
        mock.Setup(c => c.CreateNew<Persistence.BasicModel.Account>())
            .Returns(() => new Persistence.BasicModel.Account());
        mock.Setup(c => c.CreateNew<Persistence.BasicModel.ItemStorage>())
            .Returns(() => new Persistence.BasicModel.ItemStorage());
        mock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        mock.Setup(c => c.AuthenticateAsync(existingMirror.LoginName, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(authResultForExisting);
        return mock;
    }

    private sealed class IpLoginTestPlayer(IGameContext gameContext, string ipAddress)
        : LoginTestPlayer(gameContext), IHasIpAddress
    {
        public string? IpAddress { get; } = ipAddress;
    }

    private sealed class InMemorySharedStore : ISharedAccountStore
    {
        private readonly ConcurrentDictionary<string, SharedAccount> _accounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, int> _findCounts = new(StringComparer.OrdinalIgnoreCase);

        public Exception? ThrowOnFind { get; set; }

        public void Seed(SharedAccount account) => this._accounts[account.LoginName] = account;

        public SharedAccount? Get(string loginName) => this._accounts.GetValueOrDefault(loginName);

        public int FindCallsFor(string loginName) => this._findCounts.GetValueOrDefault(loginName);

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
        {
            this._findCounts.AddOrUpdate(loginName, 1, (_, n) => n + 1);
            if (this.ThrowOnFind is { } ex)
            {
                throw ex;
            }

            return ValueTask.FromResult(this._accounts.GetValueOrDefault(loginName));
        }

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<CoinBalances?>(null);
    }

    private sealed class CountingRowBackend(IHnmoPlayerStateRowBackend inner) : IHnmoPlayerStateRowBackend
    {
        private int _loadAllCalls;

        public int LoadAllCalls => Volatile.Read(ref this._loadAllCalls);

        public void ResetCounts() => Interlocked.Exchange(ref this._loadAllCalls, 0);

        public void EnsureSchema() => inner.EnsureSchema();

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
        {
            Interlocked.Increment(ref this._loadAllCalls);
            return inner.LoadAll(feature);
        }

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
            => inner.UpsertBatch(upserts, deletes);

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null)
            => inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null)
            => inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null)
            => inner.CountArchivedRows(feature);
    }

    private sealed class TestEfContext(DbContext context, IContextAwareRepositoryProvider provider)
        : EntityFrameworkContextBase(context, provider, false, null, NullLogger.Instance)
    {
    }

    private sealed class FakeAccountContext(IEnumerable<Persistence.EntityFramework.Model.Account> accounts)
        : AccountContext
    {
        private readonly DbSet<Persistence.EntityFramework.Model.Account> _accountSet =
            new FakeAccountDbSet(
                accounts.AsQueryable(),
                EntityDataContext.CompleteModel.FindEntityType(typeof(Persistence.EntityFramework.Model.Account))!);

        public override DbSet<TEntity> Set<TEntity>()
            => typeof(TEntity) == typeof(Persistence.EntityFramework.Model.Account)
                ? (DbSet<TEntity>)(object)this._accountSet
                : base.Set<TEntity>();

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseNpgsql("Host=127.0.0.1;Port=1;Database=enum_test_no_connection;Username=none;Password=none");
        }
    }

    private sealed class FakeAccountDbSet(IQueryable<Persistence.EntityFramework.Model.Account> data, IEntityType entityType)
        : DbSet<Persistence.EntityFramework.Model.Account>,
          IQueryable<Persistence.EntityFramework.Model.Account>,
          IAsyncEnumerable<Persistence.EntityFramework.Model.Account>
    {
        public override IEntityType EntityType => entityType;

        IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<Persistence.EntityFramework.Model.Account>(data.Provider);

        Expression IQueryable.Expression => data.Expression;

        Type IQueryable.ElementType => data.ElementType;

        public override IAsyncEnumerator<Persistence.EntityFramework.Model.Account> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => new TestAsyncEnumerator<Persistence.EntityFramework.Model.Account>(data.GetEnumerator());

        IEnumerator<Persistence.EntityFramework.Model.Account> IEnumerable<Persistence.EntityFramework.Model.Account>.GetEnumerator()
            => data.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
            => data.GetEnumerator();
    }

    private sealed class TestAsyncQueryProvider<TEntity>(IQueryProvider inner) : IAsyncQueryProvider
    {
        public IQueryable CreateQuery(Expression expression) => new TestAsyncEnumerable<TEntity>(expression);

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new TestAsyncEnumerable<TElement>(expression);

        public object? Execute(Expression expression) => inner.Execute(expression);

        public TResult Execute<TResult>(Expression expression) => inner.Execute<TResult>(expression);

        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
        {
            var resultType = typeof(TResult).GetGenericArguments()[0];
            var executeMethod = typeof(IQueryProvider)
                .GetMethods()
                .First(m => m.Name == nameof(IQueryProvider.Execute) && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
                .MakeGenericMethod(resultType);
            var executionResult = executeMethod.Invoke(this, [expression]);
            return (TResult)typeof(Task)
                .GetMethod(nameof(Task.FromResult))!
                .MakeGenericMethod(resultType)
                .Invoke(null, [executionResult])!;
        }
    }

    private sealed class TestAsyncEnumerable<T> : EnumerableQuery<T>, IAsyncEnumerable<T>, IQueryable<T>
    {
        public TestAsyncEnumerable(IEnumerable<T> enumerable)
            : base(enumerable)
        {
        }

        public TestAsyncEnumerable(Expression expression)
            : base(expression)
        {
        }

        IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(this);

        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => new TestAsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());
    }

    private sealed class TestAsyncEnumerator<T>(IEnumerator<T> inner) : IAsyncEnumerator<T>
    {
        public T Current => inner.Current;

        public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(inner.MoveNext());

        public ValueTask DisposeAsync()
        {
            inner.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
