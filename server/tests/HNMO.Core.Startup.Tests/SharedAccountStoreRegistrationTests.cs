// <copyright file="SharedAccountStoreRegistrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Tests DI registration of <see cref="ISharedAccountStore"/> in <see cref="RealmServices"/>.</summary>
[TestFixture]
internal sealed class SharedAccountStoreRegistrationTests
{
    /// <summary>Registers InMemorySharedAccountStore when running in demo mode without an explicit connection string.</summary>
    [Test]
    public void RealmServicesRegistersInMemoryStoreInDemoMode()
    {
        var config = new ConfigurationBuilder().Build();
        var options = new StartupOptions(["-demo"], _ => null);
        var services = new ServiceCollection();
        services.AddRealm(new RealmProfile("s9"), ["-demo"], options, config, new HostExtensions());

        using var sp = services.BuildServiceProvider();
        var store = sp.GetRequiredService<ISharedAccountStore>();
        Assert.That(store, Is.InstanceOf<InMemorySharedAccountStore>());
    }

    /// <summary>Registers PostgresSharedAccountStore when SharedAccountStore:ConnectionString is configured.</summary>
    [Test]
    public void RealmServicesRegistersPostgresStoreWhenConfigured()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SharedAccountStore:ConnectionString"] = "Host=127.0.0.1;Database=hnmo_shared_offline;Username=u;Password=p",
            })
            .Build();
        var options = new StartupOptions([], _ => null);
        var services = new ServiceCollection();
        services.AddRealm(new RealmProfile("s9"), [], options, config, new HostExtensions());

        using var sp = services.BuildServiceProvider();
        var store = sp.GetRequiredService<ISharedAccountStore>();
        Assert.That(store, Is.InstanceOf<PostgresSharedAccountStore>());
    }
}
