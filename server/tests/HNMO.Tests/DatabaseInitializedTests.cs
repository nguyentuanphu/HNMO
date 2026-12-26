// <copyright file="DatabaseInitializedTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Startup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog.Core;

/// <summary>
/// Tests what the server does after the database was initialized anew while it runs.
/// </summary>
[TestFixture]
public class DatabaseInitializedTests
{
    /// <summary>
    /// The pages of the admin panel get the new game configuration, not the one of the dropped database.
    /// </summary>
    [Test]
    public async Task SharedDataSourceLoadsTheNewConfigurationAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await CreateConfigurationAsync(provider).ConfigureAwait(false);
        var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        var previous = await dataSource.GetOwnerAsync().ConfigureAwait(false);
        await using var services = new ServiceCollection()
            .AddSingleton<IDataSource<GameConfiguration>>(dataSource)
            .BuildServiceProvider();

        using (await provider.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
            await CreateConfigurationAsync(provider).ConfigureAwait(false);
        }

        await Program.OnDatabaseInitializedAsync(services, Logger.None).ConfigureAwait(false);

        var current = await dataSource.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(current.GetId(), Is.Not.EqualTo(previous.GetId()));
    }

    private static async ValueTask CreateConfigurationAsync(IPersistenceContextProvider provider)
    {
        using var context = provider.CreateNewContext();
        context.CreateNew<GameConfiguration>();
        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}
