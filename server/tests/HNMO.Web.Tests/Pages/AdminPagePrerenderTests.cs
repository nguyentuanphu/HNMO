// <copyright file="AdminPagePrerenderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Threading;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests the static HTML response before the browser opens an admin panel circuit.
/// </summary>
[TestFixture]
public sealed class AdminPagePrerenderTests
{
    /// <summary>Verifies that static rendering does not request an admin actor.</summary>
    /// <param name="pageType">The admin page to render.</param>
    /// <returns>The test task.</returns>
    [TestCase(typeof(EconomyDashboard))]
    [TestCase(typeof(JewelBank))]
    [TestCase(typeof(NewsManager))]
    public async Task StaticRenderingDoesNotRequestAnAdminActorAsync(Type pageType)
    {
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(context => context.GetActorAsync(It.IsAny<CancellationToken>()))
            .Throws(new AdminOperationException("The test has no interactive circuit.", AdminOperationErrorKind.Forbidden));

        var settings = new AdminWriteSettings();
        var executor = new AdminOperationExecutor(caller.Object, new InMemoryAdminAuditRepository(), settings, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());
        var persistence = new InMemoryPersistenceContextProvider();
        var configurations = Mock.Of<IDataSource<GameConfiguration>>();
        var plugins = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        using var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        context.Services.AddSingleton(new PluginWriteOperations(persistence, configurations, plugins, executor, new AdminChangeConfirmation(TimeProvider.System), settings));
        context.Services.AddSingleton(new EconomyDashboardOperations(persistence, configurations, executor, TimeProvider.System));
        context.Services.AddSingleton(new JewelBankOperations(persistence, configurations, executor));
        context.Services.AddSingleton(new NewsAdminOperations(persistence, Mock.Of<IServerProvider>(), executor));

        await using var renderer = new HtmlRenderer(context.Services, NullLoggerFactory.Instance);
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync(pageType, ParameterView.Empty)).ConfigureAwait(false);

        caller.Verify(operationContext => operationContext.GetActorAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
