// <copyright file="RestoreClassicConnectServerUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;

/// <summary>
/// The mandatory update which puts the classic Windows client connect server back on port 44405.
/// </summary>
[TestFixture]
internal class RestoreClassicConnectServerUpdateTest
{
    /// <summary>
    /// A database whose Season 6.3 connect server sits on another port already holds the id made from season and
    /// episode: the new 44405 server gets a fresh id, so the update does not fail with a duplicate id.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheUsualIdTakenByAnotherPortGetsAFreshIdAsync()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var client = context.CreateNew<GameClientDefinition>();
        client.Season = 6;
        client.Episode = 3;
        var usualId = GuidHelper.CreateGuid<ConnectServerDefinition>(6, 3);
        var existing = context.CreateNew<ConnectServerDefinition>();
        existing.SetGuid(usualId);
        existing.Client = client;
        existing.ClientListenerPort = 44406;
        existing.ServerId = 0;
        await context.SaveChangesAsync().ConfigureAwait(false);

        await new RestoreClassicConnectServerUpdatePlugIn().ApplyUpdateAsync(context, new HNMO.Persistence.BasicModel.GameConfiguration()).ConfigureAwait(false);

        var servers = (await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).ToList();
        var classic = servers.Single(s => s.ClientListenerPort == 44405);
        Assert.That(classic.Id, Is.Not.EqualTo(usualId));
        Assert.That(classic.Id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(classic.ServerId, Is.Not.EqualTo(existing.ServerId));
        Assert.That(servers.Select(s => s.Id).Distinct().Count(), Is.EqualTo(servers.Count));
    }

    /// <summary>A database without any connect server of that client keeps the usual id for the new server.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheUsualIdIsKeptWhenFreeAsync()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var client = context.CreateNew<GameClientDefinition>();
        client.Season = 6;
        client.Episode = 3;
        await context.SaveChangesAsync().ConfigureAwait(false);

        await new RestoreClassicConnectServerUpdatePlugIn().ApplyUpdateAsync(context, new HNMO.Persistence.BasicModel.GameConfiguration()).ConfigureAwait(false);

        var classic = (await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).Single(s => s.ClientListenerPort == 44405);
        Assert.That(classic.Id, Is.EqualTo(GuidHelper.CreateGuid<ConnectServerDefinition>(6, 3)));
    }
}
