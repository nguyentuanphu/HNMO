// <copyright file="GamePictureRouteTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Collections.Concurrent;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>The website shows the game's pictures of items, maps and the bag, and nothing else of the game server.</summary>
[TestFixture]
[NonParallelizable]
public sealed class GamePictureRouteTests
{
    private static readonly byte[] Picture = [1, 2, 3, 4];
    private readonly ConcurrentQueue<string> _requests = new();
    private WebApplication _gameServer = null!;
    private WebApplication _website = null!;
    private HttpClient _client = null!;

    /// <summary>Starts a game server and the website.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._requests.Clear();
        this._gameServer = CreateApp();
        this._gameServer.Run(async context =>
        {
            var path = context.Request.Path.Value!;
            this._requests.Enqueue(path);
            if (path.Contains("item_1_1_", StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await context.Response.Body.WriteAsync(path.Contains("item_2_2_", StringComparison.Ordinal) ? new byte[600 * 1024] : Picture);
        });
        await this._gameServer.StartAsync();

        this._website = CreateApp();
        this._website.UseRateLimiter();
        Website.Map(this._website, new PortalOptions { ApiBaseUrl = this._gameServer.Urls.First() }, this._website.Services.GetRequiredService<IHttpClientFactory>());
        await this._website.StartAsync();
        this._client = new HttpClient { BaseAddress = new Uri(this._website.Urls.First()) };
    }

    /// <summary>Stops both.</summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        this._client.Dispose();
        await this._website.DisposeAsync();
        await this._gameServer.DisposeAsync();
    }

    /// <summary>Each kind of picture comes from its own place, with its own type.</summary>
    /// <param name="name">The name of the picture.</param>
    /// <param name="path">The path at the game server.</param>
    /// <param name="type">The type of the picture.</param>
    [TestCase("item_14_13_0.png", "/item-icons/item_14_13_0.png", "image/png")]
    [TestCase("inventory_back.png", "/_content/HNMO.Web.ItemEditor/img/inventory_back.png", "image/png")]
    [TestCase("map_0.webp", "/_content/HNMO.Web.Shared/img/game/map_0.webp", "image/webp")]
    public async Task GivesThePicturesAsync(string name, string path, string type)
    {
        using var response = await this._client.GetAsync("/website/game-pictures/" + name);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(Picture));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo(type));
        Assert.That(this._requests, Is.EqualTo(new[] { path }));
    }

    /// <summary>Other names never reach the game server.</summary>
    /// <param name="name">The name.</param>
    [TestCase("map_0.png")]
    [TestCase("monsters.webp")]
    [TestCase("item_1_1_0.png%0A")]
    [TestCase("..%2Fapi%2Fstatus")]
    [TestCase("%2E%2E%5Cmap_0.webp")]
    [TestCase("item_9999_1_0.png")]
    public async Task RefusesOtherNamesAsync(string name)
    {
        using var response = await this._client.GetAsync("/website/game-pictures/" + name);
        Assert.That((int)response.StatusCode, Is.EqualTo(400).Or.EqualTo(404));
        Assert.That(this._requests, Is.Empty);
    }

    /// <summary>A missing picture is "not found" for the page, and a file which is too large isn't passed on.</summary>
    [Test]
    public async Task TellsWhatIsMissingOrTooLargeAsync()
    {
        using var missing = await this._client.GetAsync("/website/game-pictures/item_1_1_0.png");
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using var large = await this._client.GetAsync("/website/game-pictures/item_2_2_0.png");
        Assert.That(large.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
    }

    private static WebApplication CreateApp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        builder.Services.AddRateLimiter(o => o.AddPolicy("per-visitor", _ => RateLimitPartition.GetNoLimiter("test")));
        return builder.Build();
    }
}
