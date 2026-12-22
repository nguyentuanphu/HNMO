// <copyright file="ServerContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

/// <summary>Tests the little behaviour which the shared types have.</summary>
[TestFixture]
internal class ServerContractTests
{
    /// <summary>The local clock is used, because the chat server compares with it (BUG-INT-01).</summary>
    [Test]
    public void AuthenticationIsRequiredWithinThirtySeconds()
    {
        var before = DateTime.Now;
        var info = new ChatServerAuthenticationInfo(7, 8, "name", "host", "token");
        var after = DateTime.Now;
        Assert.That(info.AuthenticationRequiredUntil, Is.InRange(before.AddSeconds(30), after.AddSeconds(30)));
        Assert.That(info.AuthenticationRequiredUntil.Kind, Is.EqualTo(DateTimeKind.Local));
        Assert.That((info.Index, info.RoomId, info.ClientName, info.HostAddress, info.AuthenticationToken), Is.EqualTo(((byte)7, (ushort)8, "name", "host", "token")));
    }

    [Test]
    public async Task PublisherWithoutOfflineSessionsStopsNone()
    {
        IEventPublisher publisher = new Publisher();
        Assert.That(await publisher.StopOfflineSessionAsync("a"), Is.False);
    }

    [Test]
    public void NoPublisherDoesNothing()
    {
        var none = IConfigurationChangePublisher.None;
        Assert.That(none.ConfigurationChangedAsync(typeof(int), Guid.Empty, 1).IsCompletedSuccessfully, Is.True);
        Assert.That(none.ConfigurationAddedAsync(typeof(int), Guid.Empty, 1).IsCompletedSuccessfully, Is.True);
        Assert.That(none.ConfigurationRemovedAsync(typeof(int), Guid.Empty).IsCompletedSuccessfully, Is.True);
        Assert.That(IConfigurationChangePublisher.None, Is.SameAs(none));
    }

    [Test]
    public void ResultsHaveCodes()
    {
        Assert.That(GameServerAdminResult.Ok("text"), Is.EqualTo(new GameServerAdminResult(true, "ok", "text")));
        Assert.That(GameServerAdminResult.Ok("text", "other"), Is.EqualTo(new GameServerAdminResult(true, "other", "text")));
        Assert.That(GameServerAdminResult.Fail("code", "text"), Is.EqualTo(new GameServerAdminResult(false, "code", "text")));
    }

    [Test]
    public void FailedRestartNamesItsServers()
    {
        var exception = new GameServerRestartException([1, 7], true);
        Assert.That((exception.FailedServerIds, exception.RolledBack), Is.EqualTo((new byte[] { 1, 7 }, true)));
        Assert.That(exception.Message, Does.Contain("1, 7"));
        Assert.That(new RestartInProgressException().Message, Is.Not.Empty);
    }

    [Test]
    public void ConnectionsOfAServerCanChange()
    {
        var info = new ServerInfo(300, "name", 1, 5) { CurrentConnections = 2 };
        info.CurrentConnections++;
        Assert.That((info.Id, info.Description, info.CurrentConnections, info.MaximumConnections), Is.EqualTo(((ushort)300, "name", 3, 5)));
        Assert.That(new ServerInfo(300, "name", 1, 5).CurrentConnections, Is.EqualTo(1));
    }

    private sealed class Publisher : IEventPublisher
    {
        public ValueTask PlayerEnteredGameAsync(byte serverId, Guid characterId, string characterName) => default;

        public ValueTask PlayerLeftGameAsync(byte serverId, Guid characterId, string characterName, uint guildId = 0) => default;

        public ValueTask GuildMessageAsync(uint guildId, string sender, string message) => default;

        public ValueTask AllianceMessageAsync(uint guildId, string sender, string message) => default;

        public ValueTask GameEventAsync(GameEvent gameEvent) => default;
    }
}
