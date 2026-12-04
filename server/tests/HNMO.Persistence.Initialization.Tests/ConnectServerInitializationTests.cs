// <copyright file="ConnectServerInitializationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies that both connect servers (44405 for classic Windows client, 44406 for web game) exist on
/// fresh installs and are restored idempotently on upgraded i028 installs.
/// </summary>
[TestFixture]
public class ConnectServerInitializationTests
{
    /// <summary>Fresh Season 6 initialization creates both 44405 and 44406 connect servers with clear names.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FreshInstallCreatesBothConnectServersAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var ctx = provider.CreateNewConfigurationContext();
        var connectServers = (await ctx.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).OrderBy(c => c.ClientListenerPort).ToList();
        Assert.That(connectServers.Select(c => c.ClientListenerPort), Is.EqualTo(new[] { 44405, 44406 }));
        Assert.That(connectServers[0].Description, Is.EqualTo("Classic Windows client (port 44405)"));
        Assert.That(connectServers[1].Description, Is.EqualTo("Web game (port 44406)"));
    }

    /// <summary>An upgraded database missing port 44405 gets it added once without duplicating on repeat runs.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task UpgradeRestoresMissing44405IdempotentlyAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        // Simulate an i028 database that only has port 44406 on ServerId 0.
        using (var ctx = provider.CreateNewConfigurationContext())
        {
            var classic = (await ctx.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).Single(c => c.ClientListenerPort == 44405);
            await ctx.DeleteAsync(classic).ConfigureAwait(false);
            var web = (await ctx.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).Single(c => c.ClientListenerPort == 44406);
            web.ServerId = 0;
            web.Description = "Connect Server (HNMO)";
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIn = new RestoreClassicConnectServerUpdatePlugIn();
        using (var ctx = provider.CreateNewConfigurationContext())
        {
            var gameConfig = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            await plugIn.ApplyUpdateAsync(ctx, gameConfig).ConfigureAwait(false);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        // Run a second time to verify idempotency.
        using (var ctx = provider.CreateNewConfigurationContext())
        {
            var gameConfig = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            await plugIn.ApplyUpdateAsync(ctx, gameConfig).ConfigureAwait(false);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var ctx = provider.CreateNewConfigurationContext())
        {
            var connectServers = (await ctx.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).OrderBy(c => c.ClientListenerPort).ToList();
            Assert.That(connectServers.Select(c => c.ClientListenerPort), Is.EqualTo(new[] { 44405, 44406 }));
            Assert.That(connectServers[0].Description, Is.EqualTo("Classic Windows client (port 44405)"));
            Assert.That(connectServers[1].Description, Is.EqualTo("Web game (port 44406)"));
            Assert.That(connectServers[0].ServerId, Is.Not.EqualTo(connectServers[1].ServerId));
        }
    }
}
