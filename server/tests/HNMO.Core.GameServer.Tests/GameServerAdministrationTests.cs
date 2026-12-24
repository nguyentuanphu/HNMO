// <copyright file="GameServerAdministrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Tests for the administration of a <see cref="GameServer"/>.</summary>
[TestFixture]
internal sealed class GameServerAdministrationTests : GameServerTestBase
{
    /// <summary>The server knows its own players, and passes everything on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdministrateAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        var (player, _) = await this.JoinAsync("Tester").ConfigureAwait(false);
        var id = player.SelectedCharacter!.GetId();
        IGameServerAdministration server = this.Server;
        Assert.That((await server.GetPlayerSnapshotAsync(default).ConfigureAwait(false)).Single().CharacterId, Is.EqualTo(id));
        Assert.That((await server.GetPlayersAsync(99, null, 0, 10, default).ConfigureAwait(false)).Total, Is.Zero);
        Assert.That((await server.GetPlayersAsync(null, 99, 0, 10, default).ConfigureAwait(false)).Total, Is.Zero);
        Assert.That((await server.GetPlayersAsync(null, null, 1, 10, default).ConfigureAwait(false)).Items, Is.Empty);
        Assert.That((await server.GetPlayerAsync("Tester", default).ConfigureAwait(false))?.Account, Is.EqualTo("login"));
        Assert.That(await server.GetEventsAsync(default).ConfigureAwait(false), Is.Empty);
        Assert.That(await server.GetAdminOperationsAsync(default).ConfigureAwait(false), Is.Empty);

        Assert.That((await server.TeleportAsync("Tester", id, 99, 1, 2, default).ConfigureAwait(false)).Error, Does.Contain("map"));
        Assert.That((await server.GiveItemAsync("Tester", id, new(15, 99), default).ConfigureAwait(false)).Error, Does.Contain("item"));
        Assert.That((await server.SetLevelAsync("Tester", id, 0, false, default).ConfigureAwait(false)).Error, Does.Contain("level"));
        Assert.That((await server.ApplyBuffAsync("Tester", id, 99, 5, default).ConfigureAwait(false)).Error, Does.Contain("effect"));
        Assert.That((await server.ClearBuffsAsync("Tester", id, default).ConfigureAwait(false)).Succeeded, Is.True);
        Assert.That((await server.StartEventAsync("x", false, new("x", "x", true, false, null), default).ConfigureAwait(false)).Error, Does.Contain("event"));
        Assert.That(async () => await server.ReadAdminOperationAsync(Guid.Empty, "x", "{}", default).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(async () => await server.PreviewAdminOperationAsync(Guid.Empty, "x", "{}", default).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(async () => await server.ExecuteAdminOperationAsync(Guid.Empty, "x", "{}", [], default).ConfigureAwait(false), Throws.InvalidOperationException);
    }
}
