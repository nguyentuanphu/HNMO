// <copyright file="CastleSiegeOperationsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Moq;
using NUnit.Framework;

/// <summary>Behavioral tests for <see cref="CastleSiegeOperations"/>.</summary>
[TestFixture]
public sealed class CastleSiegeOperationsTests
{
    [Test]
    public async Task GetAsync_WhenServerUnavailable_ReturnsUnavailableSnapshot()
    {
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns([]);
        var ops = new CastleSiegeOperations(new CastleSiegeManagementService(provider.Object), AdminOperationTestServices.CreateExecutor());

        var result = await ops.GetAsync(1, CancellationToken.None);
        Assert.That(result["available"]?.GetValue<bool>(), Is.False);
        Assert.That(result["error"]?.GetValue<string>(), Is.EqualTo(nameof(CastleSiegeAdministrationError.GameServerUnavailable)));
        Assert.That(result["snapshot"], Is.Null);
    }

    [Test]
    public void WriteOperations_RejectEmptyReason_AndRefuseUnavailableServer()
    {
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns([]);
        var ops = new CastleSiegeOperations(new CastleSiegeManagementService(provider.Object), AdminOperationTestServices.CreateExecutor());

        var emptyReasonEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SetStateAsync(1, CastleSiegeState.Idle1, " ", CancellationToken.None));
        Assert.That(emptyReasonEx!.Message, Does.Not.Contain("GameServerUnavailable"));

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SetStateAsync(1, CastleSiegeState.Idle1, "testing", CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("GameServerUnavailable"));

        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SetOwnerAsync(1, "GuildA", "testing", CancellationToken.None));
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.ResetCycleAsync(1, "testing", CancellationToken.None));
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SetTaxesAsync(1, 1, 2, 100, "testing", CancellationToken.None));
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.ClearTributeAsync(1, "testing", CancellationToken.None));
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.RemoveRegistrationAsync(1, Guid.NewGuid(), "testing", CancellationToken.None));
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SetRewardsAsync(1, 14, 13, 1, 1, 60, "testing", CancellationToken.None));
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SetLordsMixAsync(1, true, 1, false, "testing", CancellationToken.None));
    }

    [Test]
    public void WriteOperations_RejectViewerRole()
    {
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns([]);
        var viewerExecutor = AdminOperationTestServices.CreateExecutor(
            actor: () => new AdminActor("viewer-1", "viewer", "panel", [AdminRoles.Viewer]));
        var ops = new CastleSiegeOperations(new CastleSiegeManagementService(provider.Object), viewerExecutor);

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SetTaxesAsync(1, 1, 2, 100, "not allowed", CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("not allowed"));
    }
}
