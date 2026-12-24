// <copyright file="CashShopCoinBalanceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Setting the coins of an account (<see cref="CashShopCoinService.SetBalanceAsync"/>) while something else changes them.
/// </summary>
[TestFixture]
public sealed class CashShopCoinBalanceTests
{
    private readonly object _sync = new();
    private BasicModel.Account _account = null!;
    private List<CashShopCoinGrant> _saved = null!;
    private Func<Task> _afterRead = null!;
    private Func<bool> _beforeSave = null!;
    private int _begunEdits;
    private CashShopCoinService _service = null!;

    /// <summary>An account without coins, whose saved grants are shared by all contexts.</summary>
    [SetUp]
    public void SetUp()
    {
        this._account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "buyer" };
        this._saved = [];
        this._afterRead = () => Task.CompletedTask;
        this._beforeSave = () => true;
        this._begunEdits = 0;

        var configuration = new Mock<IDataSource<GameConfiguration>>();
        configuration.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(() => this.CreateContext());
        this._service = new CashShopCoinService(provider.Object, configuration.Object);
    }

    /// <summary>Two admins set the coins at the same moment: one of the two values is the result, never the sum.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoChangesAtTheSameMomentDontAddUpAsync()
    {
        // Without a lock, both read before one of them saves. With it, the second one never comes while the first waits.
        var readers = 0;
        var bothRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        this._afterRead = async () =>
        {
            if (Interlocked.Increment(ref readers) == 2)
            {
                bothRead.TrySetResult();
            }

            await Task.WhenAny(bothRead.Task, Task.Delay(500)).ConfigureAwait(false);
        };

        // The same account, written in a different way.
        var first = Task.Run(() => this._service.SetBalanceAsync("buyer", CashShopCoinType.WCoinC, 100, "set", "admin").AsTask());
        var second = Task.Run(() => this._service.SetBalanceAsync("BUYER", CashShopCoinType.WCoinC, 200, "set", "admin").AsTask());
        await Task.WhenAll(first, second).ConfigureAwait(false);

        Assert.That(this._saved.Sum(grant => grant.Amount), Is.EqualTo(100).Or.EqualTo(200));
    }

    /// <summary>A top-up which is saved between the calculation and the grant is neither lost nor counted twice.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TopUpInBetweenIsAddedToTheNewBalanceAsync()
    {
        this._account.WCoinC = 40;
        this._afterRead = () =>
        {
            this._afterRead = () => Task.CompletedTask;
            this.AddSavedGrant(50);
            return Task.CompletedTask;
        };

        var result = await this._service.SetBalanceAsync("buyer", CashShopCoinType.WCoinC, 100, "set", "admin").ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(((CashShopCoinGrantStatus?)CashShopCoinGrantStatus.Created, 60)));
        Assert.That(this._account.WCoinC + this._saved.Sum(grant => grant.Amount), Is.EqualTo(150));
        Assert.That(this._begunEdits, Is.EqualTo(1), "Reading and granting are one transaction.");
    }

    /// <summary>When the database rejects the change because of another one, the difference is calculated again.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConflictCalculatesTheDifferenceAgainAsync()
    {
        this._beforeSave = () =>
        {
            this._beforeSave = () => true;
            this.AddSavedGrant(70);
            throw new PersistenceConflictException(new InvalidOperationException("test"));
        };

        var result = await this._service.SetBalanceAsync("buyer", CashShopCoinType.WCoinC, 100, "set", "admin").ConfigureAwait(false);

        Assert.That(result.Amount, Is.EqualTo(30));
        Assert.That(this._saved.Sum(grant => grant.Amount), Is.EqualTo(100));
    }

    /// <summary>A conflict which stays, and a save which did nothing, are reported; the next change isn't blocked by them.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FailedChangeIsReportedAndDoesntBlockTheNextAsync()
    {
        this._beforeSave = () => throw new PersistenceConflictException(new InvalidOperationException("test"));
        Assert.ThrowsAsync<PersistenceConflictException>(async () => await this._service.SetBalanceAsync("buyer", CashShopCoinType.WCoinC, 100, "set", "admin").ConfigureAwait(false));

        this._beforeSave = () => false;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await this._service.SetBalanceAsync("buyer", CashShopCoinType.WCoinC, 100, "set", "admin").ConfigureAwait(false));
        Assert.That(this._saved, Is.Empty);

        this._beforeSave = () => true;
        await this._service.SetBalanceAsync("buyer", CashShopCoinType.WCoinC, 100, "set", "admin").ConfigureAwait(false);
        Assert.That(this._saved.Single().Amount, Is.EqualTo(100));
    }

    private void AddSavedGrant(int amount)
    {
        lock (this._sync)
        {
            this._saved.Add(new CashShopCoinGrant { AccountId = this._account.Id, CoinType = CashShopCoinType.WCoinC, Amount = amount });
        }
    }

    private IPlayerContext CreateContext()
    {
        var added = new List<CashShopCoinGrant>();
        var context = new Mock<IPlayerContext>();
        context.As<IConfigurationEditContext>()
            .Setup(c => c.BeginConfigurationEditAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref this._begunEdits);
                return ValueTask.CompletedTask;
            });
        context.Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._account);
        context.Setup(c => c.GetPendingCashShopCoinGrantsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                IReadOnlyList<CashShopCoinGrant> pending;
                lock (this._sync)
                {
                    pending = this._saved.ToList();
                }

                await this._afterRead().ConfigureAwait(false);
                return pending;
            });
        context.Setup(c => c.CreateNew<CashShopCoinGrant>(It.IsAny<object?[]>()))
            .Returns(() =>
            {
                var grant = new CashShopCoinGrant();
                added.Add(grant);
                return grant;
            });
        context.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (!this._beforeSave())
                {
                    return ValueTask.FromResult(false);
                }

                lock (this._sync)
                {
                    this._saved.AddRange(added);
                }

                return ValueTask.FromResult(true);
            });
        return context.Object;
    }
}
