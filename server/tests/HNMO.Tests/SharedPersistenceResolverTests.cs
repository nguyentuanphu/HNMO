// <copyright file="SharedPersistenceResolverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Moq;

/// <summary>
/// Regression tests for <see cref="SharedPersistenceResolver"/> secondary-realm fallback behavior.
/// </summary>
[TestFixture]
public sealed class SharedPersistenceResolverTests
{
    /// <summary>
    /// Secondary realms running with <see cref="InMemoryPersistenceContextProvider"/> (demo/smoke)
    /// must not crash when <see cref="SharedAccountStore.Current"/> is unset.
    /// </summary>
    [Test]
    public void ResolveForSeasonAllowsInMemoryFallbackOnSecondaryRealmWhenSharedStoreIsUnset()
    {
        var previous = SharedAccountStore.Current;
        try
        {
            SharedAccountStore.Current = null;
            var inMemory = new InMemoryPersistenceContextProvider();

            var resolved = SharedPersistenceResolver.ResolveForSeason(inMemory, explicitShared: null, fallbackRows: null, isSecondary: true);

            Assert.Multiple(() =>
            {
                Assert.That(inMemory.IsInMemory, Is.True);
                Assert.That(resolved, Is.Not.Null);
            });
        }
        finally
        {
            SharedAccountStore.Current = previous;
        }
    }

    /// <summary>
    /// Secondary realms backed by a persistent database (<see cref="IPersistenceContextProvider.IsInMemory"/> is <see langword="false"/>)
    /// must still fail closed when <see cref="SharedAccountStore.Current"/> is unavailable.
    /// </summary>
    [Test]
    public void ResolveForSeasonRejectsDatabaseFallbackOnSecondaryRealmWhenSharedStoreIsUnset()
    {
        var previous = SharedAccountStore.Current;
        try
        {
            SharedAccountStore.Current = null;
            var persistent = new Mock<IPersistenceContextProvider>(MockBehavior.Loose);
            persistent.CallBase = true;

            Assert.Multiple(() =>
            {
                Assert.That(persistent.Object.IsInMemory, Is.False);
                Assert.Throws<InvalidOperationException>(() =>
                    SharedPersistenceResolver.ResolveForSeason(persistent.Object, explicitShared: null, fallbackRows: null, isSecondary: true));
            });
        }
        finally
        {
            SharedAccountStore.Current = previous;
        }
    }
}
