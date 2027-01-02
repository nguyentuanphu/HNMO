// <copyright file="FriendSaveFailureTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using System.Threading.Tasks;
using HNMO.FriendServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Regression tests verifying <see cref="FriendServer"/> never updates online friend subscriptions
/// when persisting an accept or delete fails.
/// </summary>
[TestFixture]
public class FriendSaveFailureTests
{
    [Test]
    public async Task FriendResponseAccept_WhenSaveReturnsFalse_DoesNotAddSubscriptionsAsync()
    {
        var requesterRow = new HNMO.Persistence.BasicModel.Friend { RequestOpen = true, Accepted = false };
        var responderRow = new HNMO.Persistence.BasicModel.Friend { RequestOpen = false, Accepted = false };

        var ctx = new Mock<IFriendServerContext>();
        ctx.Setup(c => c.GetFriendByNamesAsync("Alice", "Bob")).Returns(ValueTask.FromResult<Friend?>(requesterRow));
        ctx.Setup(c => c.GetFriendByNamesAsync("Bob", "Alice")).Returns(ValueTask.FromResult<Friend?>(responderRow));
        ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(ValueTask.FromResult(false));

        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewFriendServerContext()).Returns(ctx.Object);
        var notifier = new Mock<IFriendNotifier>();
        var chat = new Mock<IChatServer>();
        var server = new FriendServer(notifier.Object, chat.Object, provider.Object, NullLogger<FriendServer>.Instance);

        await server.PlayerEnteredGameAsync(0, Guid.NewGuid(), "Alice").ConfigureAwait(false);
        await server.PlayerEnteredGameAsync(0, Guid.NewGuid(), "Bob").ConfigureAwait(false);

        await server.FriendResponseAsync("Bob", "Alice", accepted: true).ConfigureAwait(false);

        Assert.That(await server.IsFriendAsync("Alice", "Bob").ConfigureAwait(false), Is.False);
    }
}
