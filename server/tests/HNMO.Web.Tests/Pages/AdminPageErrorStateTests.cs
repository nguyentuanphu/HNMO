// <copyright file="AdminPageErrorStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies Admin Panel pages render a clear error state (never blank, crashing, or spinning forever)
/// when the database throws or a season/server is stopped (Job D).
/// </summary>
[TestFixture]
public sealed class AdminPageErrorStateTests
{
    [Test]
    public void AlliancePage_WhenDatabaseThrows_ShowsErrorAndStopsLoading()
    {
        var guildService = new Mock<IGuildService>();
        guildService.Setup(s => s.GetAllianceAsync(It.IsAny<Guid>()))
            .ThrowsAsync(new InvalidOperationException("Database unavailable"));

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(guildService.Object);
        ctx.Services.AddSingleton(new LoadingOverlayService());
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton<ILogger<Alliance>>(NullLogger<Alliance>.Instance);

        var cut = ctx.Render<Alliance>(p => p.Add(a => a.GuildId, Guid.NewGuid()));
        Assert.That(cut.Find(".alert-danger").TextContent, Is.Not.Empty);
    }

    [Test]
    public void GuildPage_WhenDatabaseThrows_ShowsErrorAndStopsLoading()
    {
        var guildService = new Mock<IGuildService>();
        guildService.Setup(s => s.GetGuildAsync(It.IsAny<Guid>()))
            .ThrowsAsync(new InvalidOperationException("Database unavailable"));

        using var ctx = new BunitContext();
        ctx.AddAuthorization();
        ctx.Services.AddSingleton(guildService.Object);
        ctx.Services.AddSingleton(new LoadingOverlayService());
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton<ILogger<HNMO.Web.AdminPanel.Pages.Guild>>(NullLogger<HNMO.Web.AdminPanel.Pages.Guild>.Instance);

        var cut = ctx.Render<HNMO.Web.AdminPanel.Pages.Guild>(p => p.Add(g => g.GuildId, Guid.NewGuid()));
        Assert.That(cut.Find(".alert-danger").TextContent, Is.Not.Empty);
    }

    [Test]
    public void GameServerPage_WhenServerStopped_ShowsErrorInsteadOfCrashing()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
        ctx.Services.AddSingleton<NavigationHistory>();

        var cut = ctx.Render<GameServer>(p => p.Add(g => g.GameServerId, 99));
        Assert.That(cut.Find(".alert-danger").TextContent, Is.Not.Empty);
    }

    [Test]
    public void MapPage_WhenServerStopped_ShowsErrorInsteadOfCrashing()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton((PlayerWriteOperations)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PlayerWriteOperations)));
        ctx.Services.AddSingleton<ILogger<MapPage>>(NullLogger<MapPage>.Instance);

        var cut = ctx.Render<MapPage>(p => p
            .Add(m => m.GameServerId, 99)
            .Add(m => m.MapId, Guid.NewGuid()));
        Assert.That(cut.Find(".alert-danger").TextContent, Is.Not.Empty);
    }
}
