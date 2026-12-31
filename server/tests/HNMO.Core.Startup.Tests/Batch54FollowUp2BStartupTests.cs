// <copyright file="Batch54FollowUp2BStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Startup DI tests for Batch #54 Group 2 follow-up Track F2B (Item 10).</summary>
[TestFixture]
internal sealed class Batch54FollowUp2BStartupTests
{
    /// <summary>Resets <see cref="ItemTraceRegistry"/> after each test.</summary>
    [TearDown]
    public void TearDown() => ItemTraceRegistry.ResetForTests();

    /// <summary>Item 10: <see cref="RealmServices.AddRealm"/> registers a <see cref="FilePendingItemOriginOutbox"/> and configures <see cref="ItemTraceRegistry.Outbox"/> in non-demo mode.</summary>
    [Test]
    public void Item10_RealmServicesRegistersAndConfiguresPendingItemOriginOutbox()
    {
        ItemTraceRegistry.ResetForTests();
        var config = new ConfigurationBuilder().Build();
        var options = new StartupOptions([], _ => null);
        var services = new ServiceCollection();
        services.AddRealm(new RealmProfile("s9"), [], options, config, new HostExtensions());

        using var sp = services.BuildServiceProvider();
        var outbox = sp.GetRequiredService<IPendingItemOriginOutbox>();

        Assert.Multiple(() =>
        {
            Assert.That(outbox, Is.InstanceOf<FilePendingItemOriginOutbox>());
            Assert.That(ItemTraceRegistry.Outbox, Is.SameAs(outbox));
        });
    }
}
