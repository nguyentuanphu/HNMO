// <copyright file="WebsiteTrackerStatusItemTrailTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.ItemTrail;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Verifies <c>GET /api/website/tracker/status</c> exposes per-realm <c>publicItemTrail</c> flags
/// and fails closed (all <c>false</c>) when <see cref="PublicItemTrailWriter"/> is not registered.
/// </summary>
[TestFixture]
public sealed class WebsiteTrackerStatusItemTrailTests
{
    private string _tempDir = null!;

    /// <summary>Creates an isolated temporary directory for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-tracker-status-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up temporary files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>When <see cref="PublicItemTrailWriter"/> is not registered, all four flags are false.</summary>
    [Test]
    public async Task GetStatus_WithoutWriter_ReturnsAllFourFlagsFalse()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var controller = CreateController(services, cache);

        var result = await controller.GetStatusAsync() as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
        var flags = json.RootElement.GetProperty("publicItemTrail");

        Assert.That(flags.GetProperty("s6").GetBoolean(), Is.False);
        Assert.That(flags.GetProperty("s9").GetBoolean(), Is.False);
        Assert.That(flags.GetProperty("arena").GetBoolean(), Is.False);
        Assert.That(flags.GetProperty("classic").GetBoolean(), Is.False);
    }

    /// <summary>When <see cref="PublicItemTrailWriter"/> is registered with only s6 enabled, only s6 is true.</summary>
    [Test]
    public async Task GetStatus_WithWriter_ReturnsFourPerRealmFlags()
    {
        var now = new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);
        await using var writer = new PublicItemTrailWriter(
            this._tempDir,
            isHubEnabled: () => true,
            utcNow: () => now);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig
        {
            Enabled = true,
            RetentionDays = 7,
        });

        using var services = new ServiceCollection()
            .AddSingleton(writer)
            .BuildServiceProvider();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var controller = CreateController(services, cache);

        var result = await controller.GetStatusAsync() as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
        var flags = json.RootElement.GetProperty("publicItemTrail");

        Assert.That(flags.GetProperty("s6").GetBoolean(), Is.True);
        Assert.That(flags.GetProperty("s9").GetBoolean(), Is.False);
        Assert.That(flags.GetProperty("arena").GetBoolean(), Is.False);
        Assert.That(flags.GetProperty("classic").GetBoolean(), Is.False);
    }

    private static WebsiteTrackerController CreateController(IServiceProvider services, IMemoryCache cache)
    {
        var controller = new WebsiteTrackerController(
            new InMemoryPersistenceContextProvider(),
            new Dictionary<int, IGameServer>(),
            cache,
            TimeProvider.System)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { RequestServices = services },
            },
        };
        return controller;
    }
}
