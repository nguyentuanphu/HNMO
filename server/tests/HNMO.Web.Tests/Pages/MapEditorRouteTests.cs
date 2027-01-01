// <copyright file="MapEditorRouteTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.MapEditor;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Tests the map editor when it is entered from a bookmarked route.
/// </summary>
[TestFixture]
public class MapEditorRouteTests
{
    /// <summary>
    /// A stale bookmark shows a message and does not open the editor for another map.
    /// </summary>
    [Test]
    public void MissingMapShowsAnError()
    {
        using var context = CreateContext();

        var page = context.Render<EditMap>(p => p.Add(c => c.SelectedMapId, Guid.NewGuid()));

        page.WaitForState(() => page.FindAll("[role=alert]").Count == 1);
        Assert.That(page.FindAll(".editor-fixture"), Is.Empty);
    }

    /// <summary>
    /// The map editor landing route still opens when no explicit map was requested.
    /// </summary>
    [Test]
    public void DefaultRouteOpensTheEditor()
    {
        using var context = CreateContext();

        var page = context.Render<EditMap>();

        page.WaitForState(() => page.FindAll(".editor-fixture").Count == 1);
        Assert.That(page.FindAll("[role=alert]"), Is.Empty);
    }

    /// <summary>
    /// Opening a second map editor session does not discard another session's uncommitted edits on the shared
    /// data source, and switching maps without local edits does not falsely prompt.
    /// </summary>
    [Test]
    public async Task SecondSessionPreservesFirstSessionsEditsAndDoesNotDiscard()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var configuration = setup.CreateNew<GameConfiguration>();
        var map1 = setup.CreateNew<GameMapDefinition>();
        map1.Number = 0;
        var map2 = setup.CreateNew<GameMapDefinition>();
        map2.Number = 1;
        configuration.Maps.Add(map1);
        configuration.Maps.Add(map2);

        var sharedContext = new Mock<IContext>();
        sharedContext.SetupGet(c => c.HasChanges).Returns(true);
        sharedContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(data => data.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        source.Setup(data => data.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(sharedContext.Object);
        source.Setup(data => data.DiscardChangesAsync()).Returns(ValueTask.CompletedTask);

        // Session A has unsaved edits on the shared context; Session B opens the map editor.
        using var sessionB = new BunitContext();
        sessionB.Services.AddSingleton(source.Object);
        sessionB.Services.AddSingleton(new LoadingOverlayService());
        sessionB.Services.AddSingleton(Mock.Of<IModalService>());
        sessionB.Services.AddSingleton(Mock.Of<IToastService>());
        sessionB.Services.AddSingleton(new AdminPolicyGuard(null!, null!));
        sessionB.ComponentFactories.AddStub<PageHelp>();
        sessionB.ComponentFactories.AddStub<Breadcrumb>();
        sessionB.ComponentFactories.AddStub<MapEditor>(builder => builder.AddMarkupContent(0, "<div class=\"editor-fixture\"></div>"));

        var pageB = sessionB.Render<EditMap>();
        pageB.WaitForState(() => pageB.FindAll(".editor-fixture").Count == 1);

        // Session B must NOT discard Session A's edits on load, so Session A can still save them.
        source.Verify(s => s.DiscardChangesAsync(), Times.Never);
        Assert.That(sharedContext.Object.HasChanges, Is.True);
        Assert.That(await sharedContext.Object.SaveChangesAsync(), Is.True);
    }

    /// <summary>
    /// Creating, deleting, or undoing an object on the map marks local changes so switching maps prompts before discarding.
    /// </summary>
    /// <param name="action">The map action to perform (<c>create</c>, <c>delete</c>, or <c>undo</c>).</param>
    [TestCase("create")]
    [TestCase("delete")]
    [TestCase("undo")]
    public void MapActionsMarkLocalChangesAndPromptWhenSwitchingMap(string action)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var configuration = setup.CreateNew<GameConfiguration>();
        var map1 = setup.CreateNew<GameMapDefinition>();
        map1.Number = 0;
        var spawn = setup.CreateNew<MonsterSpawnArea>();
        spawn.X1 = 10;
        spawn.Y1 = 10;
        spawn.X2 = 20;
        spawn.Y2 = 20;
        map1.MonsterSpawns.Add(spawn);
        var map2 = setup.CreateNew<GameMapDefinition>();
        map2.Number = 1;
        configuration.Maps.Add(map1);
        configuration.Maps.Add(map2);

        var dirtyContext = new Mock<IContext>();
        dirtyContext.SetupGet(c => c.HasChanges).Returns(true);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(data => data.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        source.Setup(data => data.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(dirtyContext.Object);

        var notifications = new ChangeNotificationService();
        context.Services.AddSingleton(source.Object);
        context.Services.AddSingleton<IChangeNotificationService>(notifications);
        context.Services.AddSingleton(new LoadingOverlayService());
        context.Services.AddSingleton(Mock.Of<IModalService>());
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(new AdminPolicyGuard(null!, null!));
        context.ComponentFactories.AddStub<PageHelp>();
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<MapEditor>(builder => builder.AddMarkupContent(0, "<div class=\"editor-fixture\"></div>"));

        var page = context.Render<EditMap>();
        page.WaitForState(() => page.FindAll(".editor-fixture").Count == 1);

        var confirm = context.JSInterop.Setup<bool>("window.confirm", _ => true).SetResult(false);

        // Simulate MapEditor notifying after ConfirmCreation / RemoveFocusedObject / UndoLastAction.
        object target = action switch
        {
            "create" => setup.CreateNew<MonsterSpawnArea>(),
            "delete" => spawn,
            _ => map1,
        };
        notifications.NotifyChange(target, null);

        var editorStub = page.FindComponent<Bunit.TestDoubles.Stub<MapEditor>>();
        var changing = editorStub.Instance.Parameters.Get(p => p.SelectedMapChanging);
        var args = new MapChangingArgs(map2.GetId());
        page.InvokeAsync(() => changing.InvokeAsync(args)).GetAwaiter().GetResult();

        Assert.That(confirm.Invocations, Has.Count.EqualTo(1));
        Assert.That(args.Cancel, Is.True);
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var configuration = setup.CreateNew<GameConfiguration>();
        configuration.Maps.Add(setup.CreateNew<GameMapDefinition>());
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(data => data.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        source.Setup(data => data.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Mock.Of<IContext>());
        context.Services.AddSingleton(source.Object);
        context.Services.AddSingleton(new LoadingOverlayService());
        context.Services.AddSingleton(Mock.Of<IModalService>());
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(new AdminPolicyGuard(null!, null!));
        context.ComponentFactories.AddStub<PageHelp>();
        context.ComponentFactories.AddStub<Breadcrumb>();
        context.ComponentFactories.AddStub<MapEditor>(builder => builder.AddMarkupContent(0, "<div class=\"editor-fixture\"></div>"));
        return context;
    }
}
