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

    private sealed class TestDataSource : DataSourceBase<Account>
    {
        public TestDataSource(IPersistenceContextProvider provider)
            : base(NullLogger<DataSourceBase<Account>>.Instance, provider)
        {
        }

        protected override IReadOnlyDictionary<Type, Func<Account, IEnumerable>> TypeToEnumerables { get; } = new Dictionary<Type, Func<Account, IEnumerable>>();
    }
}
