// <copyright file="PlayerAssetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Tests the jewels, coins and links of accounts in memory (section 5.4, INM-08, INM-12 and INM-13).</summary>
[TestFixture]
internal class PlayerAssetTests
{
    private static readonly Guid AccountId = new("01950000-aaaa-7000-8000-000000000001");
    private static readonly Guid FirstOperation = new("01950000-0001-7000-8000-000000000001");
    private static readonly Guid SecondOperation = new("01950000-0002-7000-8000-000000000002");
    private static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private InMemoryPersistenceContextProvider _provider = null!;
    private IPlayerContext _context = null!;

    /// <summary>Creates an empty context.</summary>
    [SetUp]
    public void SetUp()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        this._context = this._provider.CreateNewPlayerContext(new GameConfiguration());
    }

    /// <summary>Removes the context.</summary>
    [TearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>INM-08: a context which may not save refuses the operation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm08BlockedContextRefusesAsync()
    {
        var context = (PlayerInMemoryContext)this._context;
        Assert.That(context.SavesBlocked, Is.False);
        context.BlockSaves();
        Assert.That(context.SavesBlocked, Is.True);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.False);
        Assert.That(await context.SaveChangesWithAssetOperationAsync(Request(FirstOperation, 10)).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));
        Assert.That(await context.GetAsync<AssetOperation>().ConfigureAwait(false), Is.Empty);
        Assert.That(await context.GetAsync<JewelBankBalance>().ConfigureAwait(false), Is.Empty);

        Assert.That(await this._provider.CreateNewPlayerContext(new GameConfiguration()).SaveChangesWithAssetOperationAsync(Request(FirstOperation, 10)).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        Assert.That(await context.SaveChangesWithAssetOperationAsync(Request(FirstOperation, 10)).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused), "Also an operation which is done already.");
    }

    /// <summary>INM-12: an operation is done once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm12OperationIsDoneOnceAsync()
    {
        var request = Request(FirstOperation, 10) with { Detail = "detail", PendingKey = "key", PendingCount = -3 };
        var before = DateTime.UtcNow;
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        var receipt = (await this._context.GetAsync<AssetOperation>().ConfigureAwait(false)).Single();
        Assert.That(receipt.CreatedAt, Is.InRange(before, DateTime.UtcNow));
        Assert.That(receipt.CreatedAt.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That((receipt.Id, receipt.AccountId, receipt.Kind, receipt.PayloadHash, receipt.Source), Is.EqualTo((FirstOperation, AccountId, "jewel-deposit", "sha256-v1", "game")));
        Assert.That((receipt.Detail, receipt.PendingKey, receipt.PendingCount), Is.EqualTo(("detail", "key", 0)), "The number isn't negative.");
        Assert.That(await this.GetBlessAsync().ConfigureAwait(false), Is.EqualTo(10));

        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request with { Kind = "other" }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.AlreadyCommitted));
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request with { PayloadHash = "sha256-DIFFERENT" }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Conflict));
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request with { AccountId = Guid.NewGuid() }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Conflict));
        Assert.That(await this.GetBlessAsync().ConfigureAwait(false), Is.EqualTo(10));
        Assert.That((await this._context.GetAsync<AssetOperation>().ConfigureAwait(false)).Count(), Is.EqualTo(1));
    }

    /// <summary>INM-12: two operations may wait with the same key.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm12PendingKeyIsNotUniqueAsync()
    {
        this.CreatePending(1);
        var request = Request(SecondOperation) with { Kind = "escrow-lock", PendingKey = "escrow:lot-7", PendingCount = 1 };
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
    }

    /// <summary>INM-12: a balance stays between zero and its capacity.</summary>
    /// <param name="balance">The balance before.</param>
    /// <param name="delta">The change.</param>
    /// <param name="capacity">The capacity.</param>
    /// <param name="expected">The expected balance, or -1 if it is refused.</param>
    /// <returns>The task.</returns>
    [TestCase(10, -11, 1000, -1)]
    [TestCase(10, -10, 1000, 0)]
    [TestCase(995, 10, 1000, -1)]
    [TestCase(990, 10, 1000, 1000)]
    [TestCase(int.MaxValue, 1, int.MaxValue, -1, Description = "The sum of the numbers is below zero then.")]
    [TestCase(0, -1, 1000, -1)]
    public async Task Inm12BalanceHasItsLimitsAsync(int balance, int delta, int capacity, int expected)
    {
        this.CreateBalance("bless", balance);
        this.CreateBalance("bless", 77, Guid.NewGuid());
        var request = Request(FirstOperation) with { JewelDeltas = [new("bless", delta, capacity)] };
        var status = await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
        Assert.That(status, Is.EqualTo(expected < 0 ? AssetCommitStatus.Refused : AssetCommitStatus.Committed));
        Assert.That(await this.GetBlessAsync().ConfigureAwait(false), Is.EqualTo(expected < 0 ? balance : expected));
        Assert.That((await this._context.GetAsync<AssetOperation>().ConfigureAwait(false)).Any(), Is.EqualTo(expected >= 0));
    }

    /// <summary>If one of several changes is refused, none is made, and the keys are compared exactly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllJewelsOrNoneAsync()
    {
        this.CreateBalance("bless", 5);
        var request = Request(FirstOperation) with { JewelDeltas = [new("bless", 5, 100), new("Bless", -1, 100)] };
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));
        Assert.That(await this.GetBlessAsync().ConfigureAwait(false), Is.EqualTo(5));
        request = request with { JewelDeltas = [new("bless", 5, 100), new("soul", 2, 100)] };
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        var balances = await this._context.GetJewelBankBalancesAsync(AccountId).ConfigureAwait(false);
        Assert.That(balances, Is.EquivalentTo(new Dictionary<string, int> { ["bless"] = 10, ["soul"] = 2 }));
        Assert.That(balances["BLESS"], Is.EqualTo(10));
        Assert.That(await this._context.GetJewelBankBalancesAsync(Guid.NewGuid()).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Empty balances aren't listed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EmptyBalancesAreLeftOutAsync()
    {
        this.CreateBalance("bless", 0);
        Assert.That(await this._context.GetJewelBankBalancesAsync(AccountId).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>What waits can be delivered, but not more than that and only to its account.</summary>
    /// <param name="pending">The number which waits.</param>
    /// <param name="delivered">The number to deliver.</param>
    /// <param name="sameAccount">If set to <c>true</c>, it is the account of the first operation.</param>
    /// <param name="expected">The expected number, or -1 if it is refused.</param>
    /// <returns>The task.</returns>
    [TestCase(3, 2, true, 1)]
    [TestCase(3, 3, true, 0)]
    [TestCase(3, 4, true, -1)]
    [TestCase(3, 1, false, -1)]
    [TestCase(3, 0, false, 3)]
    public async Task DeliveryAsync(int pending, int delivered, bool sameAccount, int expected)
    {
        var first = this.CreatePending(pending);
        var request = Request(SecondOperation) with { AccountId = sameAccount ? AccountId : Guid.NewGuid(), DeliveredOperationId = first.Id, DeliveredCount = delivered };
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(expected < 0 ? AssetCommitStatus.Refused : AssetCommitStatus.Committed));
        Assert.That(first.PendingCount, Is.EqualTo(expected < 0 ? pending : expected));
    }

    /// <summary>A delivery of an operation which doesn't exist is refused.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeliveryNeedsItsOperationAsync()
    {
        this.CreatePending(3);
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(Request(SecondOperation) with { DeliveredCount = 1 }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(Request(SecondOperation) with { DeliveredCount = 1, DeliveredOperationId = Guid.NewGuid() }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));
    }

    /// <summary>Two contexts at the same time do an operation once, and no jewel is lost.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OperationsWaitForEachOtherAsync()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(async () =>
        {
            using var context = this._provider.CreateNewPlayerContext(new GameConfiguration());
            return await context.SaveChangesWithAssetOperationAsync(Request(new Guid(1 + (i / 2), 0, 0, new byte[8]), 1)).ConfigureAwait(false);
        }))).ConfigureAwait(false);
        Assert.That(results.Count(x => x == AssetCommitStatus.Committed), Is.EqualTo(100));
        Assert.That(results.Count(x => x == AssetCommitStatus.AlreadyCommitted), Is.EqualTo(100));
        Assert.That(await this.GetBlessAsync().ConfigureAwait(false), Is.EqualTo(100));
        Assert.That((await this._context.GetAsync<JewelBankBalance>().ConfigureAwait(false)).Count(), Is.EqualTo(1));
    }

    /// <summary>The state of a feature is written once, after the save.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FeatureStateIsWrittenAsync()
    {
        var state = new FeatureStateWrite("feature", "key", "{}", DateTimeOffset.UnixEpoch);
        var request = Request(FirstOperation) with { FeatureState = state };
        var written = new List<FeatureStateWrite>();
        this._provider.FeatureStateWriter = x =>
        {
            Assert.That(this._context.GetByIdAsync<AssetOperation>(FirstOperation).AsTask().Result, Is.Not.Null, "The receipt is written before.");
            written.Add(x);
        };
        using var context = this._provider.CreateNewPlayerContext(new GameConfiguration());
        Assert.That(await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        Assert.That(await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.AlreadyCommitted));
        Assert.That(written, Is.EqualTo(new[] { state }));
    }

    /// <summary>If nobody can write the state of a feature, an operation which would be done is an error, and nothing is changed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FeatureStateNeedsAWriterAsync()
    {
        var saves = 0;
        ((InMemoryContext)this._context).SavedChanges += (_, _) => saves++;
        var request = Request(FirstOperation, 10) with { FeatureState = new("feature", "key", "{}", DateTimeOffset.UnixEpoch) };
        Assert.That(async () => await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Throws.InvalidOperationException, "It must not get lost.");
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request with { JewelDeltas = [new("bless", -1, 1000)] }).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));
        Assert.That(await this._context.GetAsync<AssetOperation>().ConfigureAwait(false), Is.Empty);
        Assert.That(await this._context.GetAsync<JewelBankBalance>().ConfigureAwait(false), Is.Empty);
        Assert.That(saves, Is.Zero);

        await this._context.SaveChangesWithAssetOperationAsync(request with { FeatureState = null }).ConfigureAwait(false);
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.AlreadyCommitted));
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request with { PayloadHash = "other" }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Conflict));
    }

    /// <summary>If the state of a feature can't be written, the rest is done already (section 5.4).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ErrorOfTheFeatureStateComesTooLateAsync()
    {
        this._provider.FeatureStateWriter = _ => throw new NotSupportedException();
        using var context = this._provider.CreateNewPlayerContext(new GameConfiguration());
        var request = Request(FirstOperation, 10) with { FeatureState = new("feature", "key", "{}", DateTimeOffset.UnixEpoch) };
        Assert.That(async () => await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Throws.TypeOf<NotSupportedException>());
        Assert.That(await this.GetBlessAsync().ConfigureAwait(false), Is.EqualTo(10));
        Assert.That(await context.SaveChangesWithAssetOperationAsync(request).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.AlreadyCommitted));
    }

    /// <summary>The other changes of the context are saved, too, and an error there comes before the jewels are changed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherChangesAreSavedFirstAsync()
    {
        var item = this._context.CreateNew<Item>();
        var id = Guid.NewGuid();
        ((IIdentifiable)item).Id = id;
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(Request(FirstOperation, 10)).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        Assert.That(await this._context.GetByIdAsync<Item>(id).ConfigureAwait(false), Is.SameAs(item));

        var second = this._context.CreateNew<Item>();
        ((IIdentifiable)second).Id = id;
        Assert.That(async () => await this._context.SaveChangesWithAssetOperationAsync(Request(SecondOperation, 10)).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(await this.GetBlessAsync().ConfigureAwait(false), Is.EqualTo(10));
        Assert.That(await this._context.GetByIdAsync<AssetOperation>(SecondOperation).ConfigureAwait(false), Is.Null);

        ((IIdentifiable)second).Id = Guid.NewGuid();
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(Request(SecondOperation, 10)).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed), "The lock is free after an error.");
    }

    /// <summary>A context which is blocked while it waits refuses the operation, and the code of a link is used up anyway.</summary>
    /// <remarks>Unconfirmed: both results.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContextIsBlockedWhileItWaitsAsync()
    {
        this.CreateLink(AccountId, "charName1", "hash-1", Now);
        using var isRunning = new ManualResetEventSlim();
        using var mayEnd = new ManualResetEventSlim();
        this._provider.FeatureStateWriter = _ =>
        {
            isRunning.Set();
            mayEnd.Wait();
        };
        using var other = this._provider.CreateNewPlayerContext(new GameConfiguration());
        var running = Task.Run(async () => await other.SaveChangesWithAssetOperationAsync(Request(SecondOperation) with { FeatureState = new("feature", "key", "{}", DateTimeOffset.UnixEpoch) }).ConfigureAwait(false));
        isRunning.Wait();
        var operation = this._context.SaveChangesWithAssetOperationAsync(Request(FirstOperation, 10)).AsTask();
        var link = this._context.TryLinkAccountAsync("discord", "hash-1", Now, "ext-100", "Alice").AsTask();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((operation.IsCompleted, link.IsCompleted), Is.EqualTo((false, false)), "Both need the lock.");
        ((PlayerInMemoryContext)this._context).BlockSaves();
        mayEnd.Set();
        Assert.That(await running.ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        Assert.That(await operation.ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));
        Assert.That(await link.ConfigureAwait(false), Is.Not.Null);
        Assert.That(await this._context.GetByIdAsync<AssetOperation>(FirstOperation).ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.GetAsync<JewelBankBalance>().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Two changes of the same jewel are each compared with the number before, so that the sum can get below zero.</summary>
    /// <remarks>Unconfirmed: the spec has the check for each change, but doesn't mention two of them with the same jewel.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task SameJewelTwiceAsync()
    {
        this.CreateBalance("bless", 5);
        var request = Request(FirstOperation) with { JewelDeltas = [new("bless", -5, 100), new("bless", -5, 100)] };
        Assert.That(await this._context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        Assert.That(await this.GetBlessAsync().ConfigureAwait(false), Is.EqualTo(-5));
    }

    /// <summary>The newest operations come first.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RecentOperationsAsync()
    {
        this.CreateOperation(1, "Lock", Now);
        this.CreateOperation(3, "deposit", Now.AddDays(-1));
        this.CreateOperation(2, "lock", Now);
        this.CreateOperation(4, "lock", Now).AccountId = Guid.NewGuid();
        Assert.That(await GetAsync(10).ConfigureAwait(false), Is.EqualTo(new[] { 2, 1, 3 }));
        Assert.That(await GetAsync(1).ConfigureAwait(false), Is.EqualTo(new[] { 2 }));
        Assert.That(await GetAsync(10, "LOCK").ConfigureAwait(false), Is.EqualTo(new[] { 2, 1 }));
        Assert.That(() => GetAsync(0), Throws.InstanceOf<ArgumentOutOfRangeException>());
        var single = (await this._context.GetRecentAssetOperationsAsync(AccountId, 1).ConfigureAwait(false))[0];
        Assert.That(await this._context.GetAssetOperationAsync(single.OperationId).ConfigureAwait(false), Is.EqualTo(single));
        Assert.That(await this._context.GetAssetOperationAsync(Guid.NewGuid()).ConfigureAwait(false), Is.Null);

        async Task<List<int>> GetAsync(int count, params string[] kinds)
            => (await this._context.GetRecentAssetOperationsAsync(AccountId, count, kinds.Length == 0 ? null : kinds).ConfigureAwait(false)).Select(x => (int)x.OperationId.ToByteArray()[0]).ToList();
    }

    /// <summary>The coins of an account, the newest first.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CoinHistoryAsync()
    {
        this.CreateGrant(1, Now, Now);
        this.CreateGrant(3, Now.AddDays(-1), null);
        this.CreateGrant(2, Now, null);
        this.CreateGrant(4, Now, null).AccountId = Guid.NewGuid();
        Assert.That(Numbers(await this._context.GetCashShopCoinHistoryAsync(AccountId, 0, 101).ConfigureAwait(false)), Is.EqualTo(new[] { 2, 1, 3 }));
        Assert.That(Numbers(await this._context.GetCashShopCoinHistoryAsync(AccountId, 1, 1).ConfigureAwait(false)), Is.EqualTo(new[] { 1 }));
        Assert.That(Numbers(await this._context.GetPendingCashShopCoinGrantsAsync(AccountId).ConfigureAwait(false)), Is.EqualTo(new[] { 3, 2 }));

        static IEnumerable<int> Numbers(IEnumerable<CashShopCoinGrant> grants) => grants.Select(x => x.Amount);
    }

    /// <summary>The part of the history has limits.</summary>
    /// <param name="offset">The number of the first one.</param>
    /// <param name="count">The number of entries.</param>
    [TestCase(-1, 1)]
    [TestCase(0, 0)]
    [TestCase(0, 102)]
    public void CoinHistoryHasLimits(int offset, int count)
        => Assert.That(async () => await this._context.GetCashShopCoinHistoryAsync(AccountId, offset, count).ConfigureAwait(false), Throws.InstanceOf<ArgumentOutOfRangeException>());

    /// <summary>The oldest items of the shop come first.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StorageItemsAsync()
    {
        foreach (var (number, days, account) in new[] { (2, 0, AccountId), (3, -1, AccountId), (1, 0, AccountId), (4, 0, Guid.NewGuid()) })
        {
            var item = (CashShopStorageItem)this._context.CreateNewWithId(typeof(CashShopStorageItem), new Guid(number, 0, 0, new byte[8]));
            item.AccountId = account;
            item.ProductSequence = number;
            item.AddedAt = Now.AddDays(days);
        }

        Assert.That((await this._context.GetCashShopStorageItemsAsync(AccountId).ConfigureAwait(false)).Select(x => x.ProductSequence), Is.EqualTo(new[] { 3, 1, 2 }));
    }

    /// <summary>INM-13: a code links an account once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm13CodeIsUsedOnceAsync()
    {
        var otherAccount = Guid.NewGuid();
        var first = this.CreateLink(AccountId, "charName1", "hash-1", Now.AddMinutes(10));
        var saves = 0;
        ((InMemoryContext)this._context).SavedChanges += (_, _) => saves++;
        Assert.That(await LinkAsync("hash-missing", "ext-100", "Alice").ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.TryLinkAccountAsync("other", "hash-1", Now, "ext-100", "Alice").ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.TryLinkAccountAsync("DISCORD", "hash-1", Now, "ext-100", "Alice").ConfigureAwait(false), Is.Null);
        Assert.That(await LinkAsync("hash-1", "ext-100", "Alice").ConfigureAwait(false), Is.EqualTo((AccountId, "charName1", (string?)null)));
        Assert.That((first.ExternalUserId, first.ExternalUserName, first.LinkedAt, first.CodeHash, first.CodeExpiresAt), Is.EqualTo(("ext-100", "Alice", (DateTime?)Now, (string?)null, (DateTime?)null)));
        Assert.That(await LinkAsync("hash-1", "ext-100", "Alice").ConfigureAwait(false), Is.Null);
        Assert.That(saves, Is.EqualTo(1), "Only the valid code is saved.");

        var second = this.CreateLink(otherAccount, "charName2", "hash-2", Now.AddMinutes(10));
        var unrelated = this.CreateLink(Guid.NewGuid(), "charName3", "hash-4", Now, "other", "ext-100");
        Assert.That(await LinkAsync("hash-2", "ext-100", "Alice2").ConfigureAwait(false), Is.EqualTo((otherAccount, "charName2", (string?)null)));
        Assert.That(await this._context.GetAsync<AccountExternalLink>().ConfigureAwait(false), Is.EquivalentTo(new[] { second, unrelated }));

        second.CodeHash = "hash-3";
        second.CodeExpiresAt = Now.AddMinutes(10);
        Assert.That(await LinkAsync("hash-3", "ext-200", "Alice2").ConfigureAwait(false), Is.EqualTo((otherAccount, "charName2", "ext-100")));
        second.CodeHash = "hash-5";
        second.CodeExpiresAt = Now;
        Assert.That(await LinkAsync("hash-5", "ext-200", "Alice3").ConfigureAwait(false), Is.EqualTo((otherAccount, "charName2", (string?)null)), "The user is the same.");
        Assert.That(await this._context.GetAsync<AccountExternalLink>().ConfigureAwait(false), Is.EquivalentTo(new[] { second, unrelated }));

        ValueTask<(Guid AccountId, string? CharacterName, string? PreviousUserId)?> LinkAsync(string hash, string user, string name)
            => this._context.TryLinkAccountAsync("discord", hash, Now, user, name);
    }

    /// <summary>A code which is too old or has no time isn't accepted.</summary>
    /// <param name="ticks">The time after now, if there is one.</param>
    /// <param name="expected">The expected result.</param>
    /// <returns>The task.</returns>
    [TestCase(-1L, false)]
    [TestCase(0L, true)]
    [TestCase(null, false)]
    public async Task CodeHasATimeAsync(long? ticks, bool expected)
    {
        var link = this.CreateLink(AccountId, "charName1", "hash-1", ticks is { } value ? Now.AddTicks(value) : null);
        Assert.That(await this._context.TryLinkAccountAsync("discord", "hash-1", Now, "ext-100", "Alice").ConfigureAwait(false) is not null, Is.EqualTo(expected));
        Assert.That(link.CodeHash is null, Is.EqualTo(expected));
    }

    private static AssetOperationRequest Request(Guid operationId, int bless = 0) => new()
    {
        OperationId = operationId,
        AccountId = AccountId,
        Kind = "jewel-deposit",
        PayloadHash = "sha256-v1",
        Source = "game",
        JewelDeltas = bless == 0 ? [] : [new("bless", bless, 1000)],
    };

    private async Task<int> GetBlessAsync()
        => (await this._context.GetAsync<JewelBankBalance>().ConfigureAwait(false)).Single(x => x.AccountId == AccountId && x.JewelKey == "bless").Count;

    private void CreateBalance(string key, int count, Guid? accountId = null)
    {
        var balance = this._context.CreateNew<JewelBankBalance>();
        balance.AccountId = accountId ?? AccountId;
        balance.JewelKey = key;
        balance.Count = count;
    }

    private AssetOperation CreatePending(int count)
    {
        var operation = this.CreateOperation(9, "escrow-lock", Now);
        operation.PendingKey = "escrow:lot-7";
        operation.PendingCount = count;
        return operation;
    }

    private AssetOperation CreateOperation(byte number, string kind, DateTime time)
    {
        var operation = (AssetOperation)this._context.CreateNewWithId(typeof(AssetOperation), new Guid(number, 0, 0, new byte[8]));
        operation.AccountId = AccountId;
        operation.Kind = kind;
        operation.CreatedAt = time;
        return operation;
    }

    private CashShopCoinGrant CreateGrant(int number, DateTime created, DateTime? applied)
    {
        var grant = (CashShopCoinGrant)this._context.CreateNewWithId(typeof(CashShopCoinGrant), new Guid(number, 0, 0, new byte[8]));
        grant.AccountId = AccountId;
        grant.Amount = number;
        grant.CreatedAt = created;
        grant.AppliedAt = applied;
        return grant;
    }

    private AccountExternalLink CreateLink(Guid accountId, string characterName, string hash, DateTime? expiresAt, string provider = "discord", string? user = null)
    {
        var link = this._context.CreateNew<AccountExternalLink>();
        link.AccountId = accountId;
        link.CharacterName = characterName;
        link.Provider = provider;
        link.ExternalUserId = user;
        link.CodeHash = hash;
        link.CodeExpiresAt = expiresAt;
        return link;
    }
}
