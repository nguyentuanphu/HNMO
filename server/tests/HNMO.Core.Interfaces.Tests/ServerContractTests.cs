// <copyright file="ServerContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

using System.Threading;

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
        Assert.That(await publisher.StopOfflineSessionAsync(1, "a"), Is.False);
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
    public void SuccessHasNoError()
    {
        Assert.That(GameServerAdminResult.Success, Is.EqualTo(new GameServerAdminResult(true, null)));
        Assert.That(new GameServerAdminResult(false).Error, Is.Null);
    }

    [Test]
    public void FailedRestartNamesItsServers()
    {
        var exception = new GameServerRestartException(2, 5, ["one", "two"]);
        Assert.That(exception, Is.InstanceOf<InvalidOperationException>());
        Assert.That((exception.FailedCount, exception.TotalCount), Is.EqualTo((2, 5)));
        Assert.That(exception.FailedServers, Is.EqualTo(new[] { "one", "two" }));
        Assert.That(exception.Message, Does.Contain("one, two"));

        var restartInProgress = new RestartInProgressException();
        Assert.That(restartInProgress, Is.InstanceOf<InvalidOperationException>());
        Assert.That(restartInProgress.Message, Is.Not.Empty);
    }

    [Test]
    public void StateObserverUsesUnregisterGameServerSpelling()
    {
        var method = typeof(IGameServerStateObserver).GetMethod("UnregisterGameServer");
        Assert.That(method, Is.Not.Null);
        Assert.That(typeof(IGameServerStateObserver).GetMethod("UnRegisterGameServer"), Is.Null);
        Assert.That(method!.GetParameters().Select(parameter => parameter.ParameterType), Is.EqualTo(new[] { typeof(ushort) }));
    }

    [Test]
    public void InstanceManagersExposeRestartAllAsync()
    {
        var connectRestart = typeof(IConnectServerInstanceManager).GetMethod("RestartAllAsync");
        Assert.That(connectRestart, Is.Not.Null);
        Assert.That(connectRestart!.ReturnType, Is.EqualTo(typeof(Task)));
        Assert.That(connectRestart.GetParameters().Select(parameter => parameter.ParameterType), Is.EqualTo(new[] { typeof(CancellationToken) }));

        var gameRestart = typeof(IGameServerInstanceManager).GetMethod("RestartAllAsync");
        Assert.That(gameRestart, Is.Not.Null);
        Assert.That(gameRestart!.ReturnType, Is.EqualTo(typeof(ValueTask)));
        Assert.That(gameRestart.GetParameters().Select(parameter => parameter.ParameterType), Is.EqualTo(new[] { typeof(bool) }));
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

        public ValueTask WorldChatMessageAsync(string sender, string message) => default;

        public ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName) => default;

        public ValueTask GameEventAsync(GameEvent gameEvent) => default;
    }
}
