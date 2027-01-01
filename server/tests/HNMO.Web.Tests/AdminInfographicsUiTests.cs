// <copyright file="AdminInfographicsUiTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// The figures on the dashboard's card are measured ones; nothing stands there which nobody measured.
/// </summary>
[TestFixture]
public sealed class AdminInfographicsUiTests
{
    /// <summary>The states come from the servers and the database, and they can be bad.</summary>
    [Test]
    public void ShowsTheRealStates()
    {
        using var ctx = new BunitContext();
        var database = new Mock<IMigratableDatabaseContextProvider>();
        database.Setup(d => d.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        ctx.Services.AddSingleton(database.Object);

        var cut = ctx.Render<AdminInfographics>(p => p.Add(x => x.Servers, [Server(ServerType.ConnectServer, ServerState.Started), Server(ServerType.GameServer, ServerState.Started), Server(ServerType.GameServer, ServerState.Stopped)]));
        cut.WaitForElement("#infographic-load", TimeSpan.FromSeconds(10));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#nf-node-connect").ClassList, Does.Contain("status-ok"));
            Assert.That(cut.Find("#nf-node-game").ClassList, Does.Contain("status-down"));
            Assert.That(cut.Find("#nf-node-game .nf-meta").TextContent, Is.EqualTo("1 of 2 running"));
            Assert.That(cut.Find("#nf-node-database").ClassList, Does.Contain("status-down"));
            Assert.That(cut.Find("#load-players").TextContent, Is.EqualTo("Players: 0"));
            Assert.That(cut.FindAll(".load-bar-track"), Is.Empty, "no characters, no bar");
            Assert.That(cut.Find("#load-summary").TextContent, Does.Match(@"^[\d.,]+% CPU · [1-9]\d* MB RAM · 0 maps in use$"));
        });
    }

    /// <summary>Before something was measured, there is no figure, and what this program doesn't have isn't shown.</summary>
    [Test]
    public void ShowsNothingItDoesNotKnow()
    {
        using var ctx = new BunitContext();
        var database = new Mock<IMigratableDatabaseContextProvider>();
        database.Setup(d => d.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).Returns(new TaskCompletionSource<bool>().Task);
        ctx.Services.AddSingleton(database.Object);

        var cut = ctx.Render<AdminInfographics>(p => p.Add(x => x.Servers, []));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#infographic-load"), Is.Empty);
            Assert.That(cut.FindAll("#nf-node-connect"), Is.Empty);
            Assert.That(cut.FindAll("#nf-node-database"), Is.Empty);
            Assert.That(cut.Find("#nf-node-game").ClassList, Does.Contain("status-down"));
        });
    }

    /// <summary>The card is in Vietnamese for a Vietnamese host.</summary>
    [Test]
    public void SpeaksVietnamese()
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            var cut = ctx.Render<AdminInfographics>(p => p.Add(x => x.Servers, [Server(ServerType.GameServer, ServerState.Started)]));
            Assert.That(cut.Find("#nf-node-game").TextContent, Does.Contain("Server game").And.Contain("1/1 đang chạy"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    private static IManageableServer Server(ServerType type, ServerState state)
        => Mock.Of<IManageableServer>(s => s.Type == type && s.ServerState == state && s.Description == "Server");
}
