// <copyright file="WebsiteGatesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.Shared.Components.MapEditor;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;

/// <summary>The entrance gates the web game gets from the server, and the numbers of gates a host adds.</summary>
[TestFixture]
public sealed class WebsiteGatesTests
{
    /// <summary>A placed gate is listed with its number, cells and level; one which can't work isn't.</summary>
    [Test]
    public void ListsTheGatesWhichCanWork()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var (configuration, map, exit) = CreateMap(context);
        AddGate(context, map, 600, exit).LevelRequirement = 50;
        AddGate(context, map, 0, exit);
        AddGate(context, map, 601, null);

        var gates = WebsiteGatesController.Project(configuration);

        Assert.That(gates, Is.EqualTo(new[] { new WebsiteGatesController.GateView(600, 3, 10, 20, 12, 22, 50) }));
        Assert.That(
            JsonSerializer.Serialize(gates[0], new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Is.EqualTo("{\"number\":600,\"map\":3,\"x1\":10,\"y1\":20,\"x2\":12,\"y2\":22,\"level\":50}"),
            "client/web/src/game/gates.ts reads these names");
    }

    /// <summary>Without a running game server there is no list, so that the web game keeps its own.</summary>
    [Test]
    public void NoServerMeansNoList()
    {
        var controller = new WebsiteGatesController(new Dictionary<int, IGameServer>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        Assert.That((controller.Get() as IStatusCodeActionResult)?.StatusCode, Is.EqualTo(503));
    }

    /// <summary>
    /// New and copied gates get a number of their own: the server finds a gate by it, 0 is the teleport skill,
    /// and the game has rules of its own for some numbers below 512.
    /// </summary>
    [Test]
    public void NewAndCopiedGatesGetFreeNumbers()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var (_, map, exit) = CreateMap(context);
        var original = AddGate(context, map, 45, exit);
        var factory = new MapObjectFactory(context);

        var created = factory.CreateEnterGate(map);
        var copy = (EnterGate)factory.Duplicate(original, map)!;

        Assert.That(new[] { created.Number, copy.Number }, Is.EqualTo(new short[] { 512, 513 }));
        Assert.That(copy.TargetGate, Is.SameAs(exit));
    }

    private static (GameConfiguration Configuration, GameMapDefinition Map, ExitGate Exit) CreateMap(IContext context)
    {
        var configuration = context.CreateNew<GameConfiguration>();
        var map = context.CreateNew<GameMapDefinition>();
        map.Number = 3;
        configuration.Maps.Add(map);
        var exit = context.CreateNew<ExitGate>();
        exit.Map = map;
        map.ExitGates.Add(exit);
        return (configuration, map, exit);
    }

    private static EnterGate AddGate(IContext context, GameMapDefinition map, short number, ExitGate? target)
    {
        var gate = context.CreateNew<EnterGate>();
        (gate.Number, gate.TargetGate) = (number, target);
        (gate.X1, gate.Y1, gate.X2, gate.Y2) = (10, 20, 12, 22);
        map.EnterGates.Add(gate);
        return gate;
    }
}
