// <copyright file="TopUpReportKeeperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>A payment which a service reports while HNMO moves its worlds isn't lost, also when the service never asks again.</summary>
[TestFixture]
public sealed class TopUpReportKeeperTests
{
    private const string Body = """{"id":77,"transferType":"in","transferAmount":50000,"content":"HNMO7K3QX2"}""";

    /// <summary>
    /// The panel is away, starts, then answers: the report arrives once, with its body and key, at the Shared Host.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReportDuringAMoveIsHandedOverAfterwardsAsync()
    {
        var folder = Directory.CreateTempSubdirectory("hnmo-topup-reports-");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
        {
            foreach (var name in new[] { "per-visitor", "website-read", "topup-pending", "topup-status" })
            {
                options.AddFixedWindowLimiter(name, limiter => { limiter.PermitLimit = 20; limiter.Window = TimeSpan.FromHours(1); });
            }
        });
        await using var app = builder.Build();
        app.UseRateLimiter();
        using var panel = new Panel();
        using var client = new HttpClient(panel);
        var home = "http://old.invalid";
        var path = Path.Combine(folder.FullName, "topup-reports");
        using var keeper = new TopUpReportKeeper(path, client, () => home, NullLogger.Instance);
        Program.MapTopUpRoutes(app, new PortalOptions { ApiBaseUrl = home }, client, () => home, () => true, keeper);
        await app.StartAsync().ConfigureAwait(false);
        using var service = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        try
        {
            panel.Answer = null;
            Assert.That(await SendAsync("sepay", "Apikey one").ConfigureAwait(false), Is.EqualTo(HttpStatusCode.ServiceUnavailable), "the service is asked to send it again");
            panel.Answer = HttpStatusCode.ServiceUnavailable;
            Assert.That(await SendAsync("sepay", "Apikey one").ConfigureAwait(false), Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            Assert.That(Directory.GetFiles(path), Has.Length.EqualTo(1), "sent twice, kept once");
            Assert.That(await SendAsync("sepay", null).ConfigureAwait(false), Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            Assert.That(await SendAsync("pending", "Apikey one").ConfigureAwait(false), Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            Assert.That(Directory.GetFiles(path), Has.Length.EqualTo(1), "nothing else is kept");
            Assert.That(await keeper.DeliverAsync(default).ConfigureAwait(false), Is.EqualTo(1), "the panel still starts");

            // HNMO was closed and started again, now with a Shared Host.
            home = "http://shared.invalid";
            panel.Answer = HttpStatusCode.Created;
            panel.Received.Clear();
            using var next = new TopUpReportKeeper(path, client, () => home, NullLogger.Instance);
            Assert.That(await next.DeliverAsync(default).ConfigureAwait(false), Is.Zero);
            Assert.That(await next.DeliverAsync(default).ConfigureAwait(false), Is.Zero);
            Assert.That(panel.Received, Is.EqualTo(new[] { $"http://shared.invalid/api/topup/sepay|Apikey one|{Body}" }));
            Assert.That(Directory.GetFiles(path), Is.Empty);
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
            folder.Delete(recursive: true);
        }

        async Task<HttpStatusCode> SendAsync(string action, string? key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/topup/{action}") { Content = new StringContent(Body, System.Text.Encoding.UTF8, "application/json") };
            if (key is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", key);
            }

            using var response = await service.SendAsync(request).ConfigureAwait(false);
            return response.StatusCode;
        }
    }

    /// <summary>In the mode with a Shared Host the top-ups of every season, also of one which is off, go to its panel.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public async Task SharedHostGetsTheTopUpsOfEverySeasonAsync(string season)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
        {
            foreach (var name in new[] { "per-visitor", "website-read", "topup-pending", "topup-status" })
            {
                options.AddFixedWindowLimiter(name, limiter => { limiter.PermitLimit = 20; limiter.Window = TimeSpan.FromHours(1); });
            }
        });
        await using var app = builder.Build();
        app.UseRateLimiter();
        using var panel = new Panel { Answer = HttpStatusCode.OK };
        using var client = new HttpClient(panel);
        var portal = new PortalOptions { ApiBaseUrl = "http://shared.invalid", ResolveSecondaryApiBaseUrl = _ => null };
        Program.MapTopUpRoutes(app, portal, client, () => "http://shared.invalid", () => true);
        await app.StartAsync().ConfigureAwait(false);
        using var player = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using var response = await player.PostAsync($"/topup/pending?season={season}", new StringContent("{}", System.Text.Encoding.UTF8, "application/json")).ConfigureAwait(false);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(panel.Received, Is.EqualTo(new[] { $"http://shared.invalid/api/topup/pending?season={season}||{{}}" }));
        await app.StopAsync().ConfigureAwait(false);
    }

    private sealed class Panel : HttpMessageHandler
    {
        public HttpStatusCode? Answer { get; set; }

        public List<string> Received { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (this.Answer is not { } answer)
            {
                throw new HttpRequestException("away");
            }

            this.Received.Add($"{request.RequestUri}|{request.Headers.Authorization}|{await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)}");
            return new HttpResponseMessage(answer) { Content = new StringContent("{}") };
        }
    }
}
