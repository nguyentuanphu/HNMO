// <copyright file="DataSourceBaseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>
/// Tests that a data source doesn't keep a context which failed to load or found nothing.
/// </summary>
[TestFixture]
public class DataSourceBaseTests
{
    /// <summary>
    /// An id which doesn't exist throws the not-found exception and throws the context away,
    /// so the next load starts with a clean one.
    /// </summary>
    [Test]
    public async Task UnknownOwnerThrowsNotFoundAndDiscardsTheContextAsync()
    {
        var contexts = new List<Mock<IContext>>();
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewContext()).Returns(() =>
        {
            var context = new Mock<IContext>();
            context.Setup(c => c.GetByIdAsync<Account>(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Account?)null);
            contexts.Add(context);
            return context.Object;
        });
        using var source = new TestDataSource(provider.Object);

        Assert.ThrowsAsync<OwnerNotFoundException>(async () => await source.GetOwnerAsync(Guid.NewGuid()).ConfigureAwait(false));
        Assert.ThrowsAsync<OwnerNotFoundException>(async () => await source.GetOwnerAsync(Guid.NewGuid()).ConfigureAwait(false));

        Assert.That(contexts, Has.Count.EqualTo(2), "each lookup needs a new context");
        contexts[0].Verify(c => c.Dispose(), Times.Once);
    }

    /// <summary>
    /// Opening another account loads it with a new context, so going back to the first one doesn't show old data.
    /// </summary>
    [Test]
    public async Task AnotherOwnerIsLoadedWithANewContextAsync()
    {
        var (source, contexts, first, second) = CreateSourceWithTwoAccounts(hasChanges: false);
        using (source)
        {
            Assert.That(await source.GetOwnerAsync(first).ConfigureAwait(false), Is.InstanceOf<Account>());
            await source.GetOwnerAsync(first).ConfigureAwait(false);
            Assert.That(contexts, Has.Count.EqualTo(1), "the same account keeps its context");

            await source.GetOwnerAsync(second).ConfigureAwait(false);
            await source.GetOwnerAsync(first).ConfigureAwait(false);

            Assert.That(contexts, Has.Count.EqualTo(3));
            contexts[0].Verify(c => c.Dispose(), Times.Once);
        }
    }

    /// <summary>
    /// Pending changes are not thrown away when another account is opened.
    /// </summary>
    [Test]
    public async Task AnotherOwnerKeepsAContextWithPendingChangesAsync()
    {
        var (source, contexts, first, second) = CreateSourceWithTwoAccounts(hasChanges: true);
        using (source)
        {
            await source.GetOwnerAsync(first).ConfigureAwait(false);
            await source.GetOwnerAsync(second).ConfigureAwait(false);

            Assert.That(contexts, Has.Count.EqualTo(1));
            contexts[0].Verify(c => c.Dispose(), Times.Never);
        }
    }

    /// <summary>
    /// A failing load throws the context away too, and the original exception arrives at the caller.
    /// </summary>
    [Test]
    public async Task FailedLoadDiscardsTheContextAsync()
    {
        var contexts = new List<Mock<IContext>>();
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewContext()).Returns(() =>
        {
            var context = new Mock<IContext>();
            var account = new Account();
            context.Setup(c => c.GetByIdAsync<Account>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns(() => contexts.Count == 1 ? throw new InvalidOperationException("cannot be tracked") : Task.FromResult<Account?>(account));
            contexts.Add(context);
            return context.Object;
        });
        using var source = new TestDataSource(provider.Object);
        var id = Guid.NewGuid();

        Assert.ThrowsAsync<InvalidOperationException>(async () => await source.GetOwnerAsync(id).ConfigureAwait(false));
        var owner = await source.GetOwnerAsync(id).ConfigureAwait(false);

        Assert.That(owner, Is.Not.Null);
        Assert.That(contexts, Has.Count.EqualTo(2));
        contexts[0].Verify(c => c.Dispose(), Times.Once);
    }

    private static (TestDataSource Source, List<Mock<IContext>> Contexts, Guid First, Guid Second) CreateSourceWithTwoAccounts(bool hasChanges)
    {
        var first = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid() };
        var second = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid() };
        var contexts = new List<Mock<IContext>>();
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewContext()).Returns(() =>
        {
            var context = new Mock<IContext>();
            context.SetupGet(c => c.HasChanges).Returns(hasChanges);
            context.Setup(c => c.GetByIdAsync<Account>(first.Id, It.IsAny<CancellationToken>())).ReturnsAsync(first);
            context.Setup(c => c.GetByIdAsync<Account>(second.Id, It.IsAny<CancellationToken>())).ReturnsAsync(second);
            contexts.Add(context);
            return context.Object;
        });
        return (new TestDataSource(provider.Object), contexts, first.Id, second.Id);
    }

    private sealed class TestDataSource : DataSourceBase<Account>
    {
        public TestDataSource(IPersistenceContextProvider provider)
            : base(NullLogger<DataSourceBase<Account>>.Instance, provider)
        {
        }

        protected override IReadOnlyDictionary<Type, Func<Account, IEnumerable>> TypeToEnumerables { get; } = new Dictionary<Type, Func<Account, IEnumerable>>();
    }
}
