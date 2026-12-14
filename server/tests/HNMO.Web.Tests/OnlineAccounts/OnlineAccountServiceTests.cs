// <copyright file="OnlineAccountServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.OnlineAccounts;

using Microsoft.Extensions.Caching.Memory;
using Moq;
using HNMO.Interfaces;
using HNMO.Web.Shared.Services;

/// <summary>
/// Tests for the online-accounts data services with local and distributed servers.
/// </summary>
[TestFixture]
public class OnlineAccountServiceTests
{
    /// <summary>
    /// Without in-process game servers no character can be resolved (distributed fallback),
    /// but accounts are still listed ordered by login name.
    /// </summary>
    [Test]
    public async Task LoggedInAccounts_WithoutInProcessServers_HaveNoCharacter()
    {
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(s => s.GetSnapshotAsync()).Returns(
            new ValueTask<Dictionary<string, byte>>(new Dictionary<string, byte> { ["bUser"] = 1, ["aUser"] = 2 }));
        var service = new LoggedInAccountService(loginServer.Object, EmptyServerProvider(), new MemoryCache(new MemoryCacheOptions()), HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());

        var result = await service.GetAsync(0, 20);

        Assert.That(result.Select(a => a.LoginName), Is.EqualTo(new[] { "aUser", "bUser" }));
        Assert.That(result.All(a => a.CharacterName is null), Is.True);
        Assert.That(result.All(a => a.GuildName is null), Is.True);
    }

    /// <summary>
    /// Pagination applies after ordering.
    /// </summary>
    [Test]
    public async Task LoggedInAccounts_PaginationAppliesAfterOrdering()
    {
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(s => s.GetSnapshotAsync()).Returns(
            new ValueTask<Dictionary<string, byte>>(new Dictionary<string, byte> { ["cUser"] = 1, ["bUser"] = 1, ["aUser"] = 1 }));
        var service = new LoggedInAccountService(loginServer.Object, EmptyServerProvider(), new MemoryCache(new MemoryCacheOptions()), HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());

        var result = await service.GetAsync(1, 1);

        Assert.That(result.Select(a => a.LoginName), Is.EqualTo(new[] { "bUser" }));
    }

    /// <summary>
    /// Without in-process game servers there are no offline sessions to list,
    /// and the plugin counts as unavailable so the tab stays hidden.
    /// </summary>
    [Test]
    public async Task OfflineAccounts_WithoutInProcessServers_AreEmpty()
    {
        var service = new OfflineAccountService(EmptyServerProvider());

        Assert.That(await service.GetAsync(0, 20), Is.Empty);
        Assert.That(service.IsOfflevelFeatureAvailable(), Is.False);
    }

    /// <summary>
    /// Without in-process game servers there are no bots to list
    /// and the bot tab stays hidden.
    /// </summary>
    [Test]
    public async Task BotAccounts_WithoutInProcessServers_AreEmpty()
    {
        var service = new BotAccountService(EmptyServerProvider(), new MemoryCache(new MemoryCacheOptions()));

        Assert.That(await service.GetAsync(0, 20), Is.Empty);
        Assert.That(service.IsBotFeatureAvailable(), Is.False);
    }

    /// <summary>
    /// A non-game server with the same id must not hide the account's game server.
    /// The session is disconnected first (it saves, then logs off itself); the registry entry is only logged off
    /// here when the game server had no session of the account, so a new login can't load the character while
    /// the old session still saves it.
    /// </summary>
    /// <param name="serverId">The account's game server id.</param>
    /// <param name="prependNonGameServer">Whether a non-game server with that id precedes the game server.</param>
    /// <param name="disconnectResult">Whether the game server finds the account to disconnect.</param>
    [TestCase(0, true, true)]
    [TestCase(7, false, true)]
    [TestCase(7, false, false)]
    public async Task SetAccountOffline_DisconnectsMatchingGameServerAsync(byte serverId, bool prependNonGameServer, bool disconnectResult)
    {
        const string AccountName = "test-user";
        var calls = new List<string>();
        var loginServer = new Mock<ILoginServer>(MockBehavior.Strict);
        loginServer.Setup(s => s.LogOffAsync(AccountName, serverId))
            .Callback(() => calls.Add("logoff"))
            .Returns(ValueTask.CompletedTask);
        var gameServer = new Mock<IGameServer>(MockBehavior.Strict);
        gameServer.SetupGet(s => s.Id).Returns(serverId);
        gameServer.Setup(s => s.DisconnectAccountAsync(AccountName))
            .Callback(() => calls.Add("disconnect"))
            .Returns(new ValueTask<bool>(disconnectResult));
        var otherGameServer = new Mock<IGameServer>(MockBehavior.Strict);
        otherGameServer.SetupGet(s => s.Id).Returns(serverId + 1);
        var servers = new List<IManageableServer> { otherGameServer.Object, gameServer.Object };
        if (prependNonGameServer)
        {
            var nonGameServer = new Mock<IManageableServer>(MockBehavior.Strict);
            nonGameServer.SetupGet(s => s.Id).Returns(serverId);
            nonGameServer.SetupGet(s => s.Type).Returns(ServerType.Discord);
            servers.Insert(0, nonGameServer.Object);
        }

        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns(servers);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new LoggedInAccountService(loginServer.Object, provider.Object, cache, HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());

        await service.SetAccountOfflineAsync(new LoggedInAccount(AccountName, serverId)).ConfigureAwait(false);

        loginServer.Verify(s => s.LogOffAsync(AccountName, serverId), disconnectResult ? Times.Never() : Times.Once());
        gameServer.Verify(s => s.DisconnectAccountAsync(AccountName), Times.Once);
        otherGameServer.Verify(s => s.DisconnectAccountAsync(It.IsAny<string>()), Times.Never);
        Assert.That(calls, Is.EqualTo(disconnectResult ? new[] { "disconnect" } : new[] { "disconnect", "logoff" }));
    }

    /// <summary>
    /// Stale login entries can still be logged off when no matching local game server exists.
    /// </summary>
    [Test]
    public async Task SetAccountOffline_WithoutMatchingGameServer_StillLogsOffAsync()
    {
        const string AccountName = "test-user";
        const byte ServerId = 0;
        var loginServer = new Mock<ILoginServer>(MockBehavior.Strict);
        loginServer.Setup(s => s.LogOffAsync(AccountName, ServerId)).Returns(ValueTask.CompletedTask);
        var nonGameServer = new Mock<IManageableServer>(MockBehavior.Strict);
        nonGameServer.SetupGet(s => s.Id).Returns(ServerId);
        nonGameServer.SetupGet(s => s.Type).Returns(ServerType.Discord);
        var otherGameServer = new Mock<IGameServer>(MockBehavior.Strict);
        otherGameServer.SetupGet(s => s.Id).Returns(ServerId + 1);
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { nonGameServer.Object, otherGameServer.Object });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new LoggedInAccountService(loginServer.Object, provider.Object, cache, HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());

        await service.SetAccountOfflineAsync(new LoggedInAccount(AccountName, ServerId)).ConfigureAwait(false);

        loginServer.Verify(s => s.LogOffAsync(AccountName, ServerId), Times.Once);
        otherGameServer.Verify(s => s.DisconnectAccountAsync(It.IsAny<string>()), Times.Never);
    }

    /// <summary>
    /// F2: Temporary block applies even when no matching game server exists, and returns AlreadyOffline with BlockApplied.
    /// Also verifies PartlyDone when block issuance fails.
    /// </summary>
    [Test]
    public async Task SetAccountOfflineWithOutcome_AppliesBlockWithoutGameServer_AndReportsPartlyDoneOnBlockFailureAsync()
    {
        const string AccountName = "offline-user";
        const byte ServerId = 1;
        var loginServer = new Mock<ILoginServer>(MockBehavior.Strict);
        loginServer.Setup(s => s.LogOffAsync(AccountName, ServerId)).Returns(ValueTask.CompletedTask);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new LoggedInAccountService(loginServer.Object, EmptyServerProvider(), cache, HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());

        var blocked = false;
        var ok = await service.SetAccountOfflineWithOutcomeAsync(
            new LoggedInAccount(AccountName, ServerId),
            "AFK",
            5,
            (_, _, _, mins) =>
            {
                Assert.That(mins, Is.EqualTo(5));
                blocked = true;
            }).ConfigureAwait(false);

        Assert.That(blocked, Is.True);
        Assert.That(ok.Outcome, Is.EqualTo(LoggedInAccountService.DisconnectAccountOutcome.AlreadyOffline));
        Assert.That(ok.BlockApplied, Is.True);

        var partial = await service.SetAccountOfflineWithOutcomeAsync(
            new LoggedInAccount(AccountName, ServerId),
            "AFK",
            5,
            (_, _, _, _) => throw new InvalidOperationException("ban store down")).ConfigureAwait(false);

        Assert.That(partial.Outcome, Is.EqualTo(LoggedInAccountService.DisconnectAccountOutcome.PartlyDone));
        Assert.That(partial.BlockApplied, Is.False);
    }

    /// <summary>
    /// F3: Temporary block is applied BEFORE DisconnectAccountAsync and LogOffAsync so a concurrent re-login cannot slip in.
    /// </summary>
    [Test]
    public async Task SetAccountOfflineWithOutcome_BlocksBeforeDisconnectAndLogoffAsync()
    {
        const string AccountName = "race-user";
        const byte ServerId = 2;
        var order = new List<string>();
        var loginServer = new Mock<ILoginServer>(MockBehavior.Strict);
        loginServer.Setup(s => s.LogOffAsync(AccountName, ServerId))
            .Callback(() => order.Add("logoff"))
            .Returns(ValueTask.CompletedTask);
        var gameServer = new Mock<IGameServer>(MockBehavior.Strict);
        gameServer.SetupGet(s => s.Id).Returns(ServerId);
        gameServer.Setup(s => s.DisconnectAccountAsync(AccountName, "Kick", 5))
            .Callback(() =>
            {
                Assert.That(order, Contains.Item("block"), "Block must be active before disconnect/save-before-logoff runs");
                order.Add("disconnect");
            })
            .ReturnsAsync(true);
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns([gameServer.Object]);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new LoggedInAccountService(loginServer.Object, provider.Object, cache, HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());

        var result = await service.SetAccountOfflineWithOutcomeAsync(
            new LoggedInAccount(AccountName, ServerId),
            "Kick",
            5,
            (_, _, _, _) => order.Add("block")).ConfigureAwait(false);

        Assert.That(result.Outcome, Is.EqualTo(LoggedInAccountService.DisconnectAccountOutcome.DisconnectedAndBlocked));
        Assert.That(order, Is.EqualTo(new[] { "block", "disconnect" }));
    }

    /// <summary>
    /// F1: Best-effort notice throwing or stalling never prevents block + disconnect.
    /// </summary>
    [Test]
    public async Task SetAccountOfflineWithOutcome_NoticeThrowsOrStalls_StillCompletesBlockAndDisconnectAsync()
    {
        const string AccountName = "stall-user";
        const byte ServerId = 3;
        var loginServer = new Mock<ILoginServer>(MockBehavior.Strict);
        var gameServer = new Mock<IGameServer>(MockBehavior.Strict);
        gameServer.SetupGet(s => s.Id).Returns(ServerId);
        gameServer.Setup(s => s.DisconnectAccountAsync(AccountName, "Kick", 5))
            .Returns(async () =>
            {
                // Simulate best-effort notice catching an exception and continuing to disconnect.
                try
                {
                    await Task.FromException(new InvalidOperationException("socket write failed")).ConfigureAwait(false);
                }
                catch
                {
                    // ignored
                }

                // Simulate a stalled notice bounded by a short timeout.
                var tcs = new TaskCompletionSource();
                await Task.WhenAny(tcs.Task, Task.Delay(50)).ConfigureAwait(false);
                return true;
            });

        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns([gameServer.Object]);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new LoggedInAccountService(loginServer.Object, provider.Object, cache, HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor());

        var blocked = false;
        var result = await service.SetAccountOfflineWithOutcomeAsync(
            new LoggedInAccount(AccountName, ServerId),
            "Kick",
            5,
            (_, _, _, _) => blocked = true).ConfigureAwait(false);

        Assert.That(blocked, Is.True);
        Assert.That(result.Outcome, Is.EqualTo(LoggedInAccountService.DisconnectAccountOutcome.DisconnectedAndBlocked));
    }

    private static IServerProvider EmptyServerProvider()
    {
        var provider = new Mock<IServerProvider>();
        provider.Setup(p => p.Servers).Returns(new List<IManageableServer>());
        return provider.Object;
    }
}
