// <copyright file="WorldDataMoveBackCliTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.IO;
using System.Net;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Lifecycle = MultiRealmRealPostgresAndConcurrencyTests;

/// <summary>Tests of <c>--move-world-data-back</c>.</summary>
[TestFixture]
[NonParallelizable]
public sealed class WorldDataMoveBackCliTests
{
    /// <summary>The command shows the progress and the final text, and its exit code tells the result.</summary>
    /// <param name="ok">Whether HNMO could bring the data back.</param>
    /// <param name="withArgument">Whether the host agrees with <c>--yes</c> instead of an answer.</param>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public async Task ItWaitsForTheResultAsync(bool ok, bool withArgument)
    {
        var save = Lifecycle.NewTempFolder("hnmo-back");
        var poll = WorldDataMoveBackCli.PollInterval;
        var questions = 0;
        string? token = null;
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.MapPost("/api/control/world-data-move/back", (HttpContext context) =>
        {
            token = context.Request.Headers[HostSetupSecret.HeaderName];
            return Results.Accepted(value: new ControlOperationResult("7", "restart", null, "accepted", true, null, DateTimeOffset.UtcNow, null));
        });
        app.MapGet("/api/control/operations/7", () => Results.Ok(++questions < 3
            ? new ControlOperationResult("7", "restart", null, "accepted", true, null, DateTimeOffset.UtcNow, null)
            : new ControlOperationResult("7", "restart", null, ok ? "done" : "failed", ok, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, MessageEn: "What happened.", MessageVi: "Chuyện đã xảy ra.")));
        app.MapGet("/api/control/status", () => Results.Ok(new { worldDataMove = new WorldDataMoveView("moving", questions * 20, true, false, "en", "vi") }));
        try
        {
            WorldDataMoveBackCli.PollInterval = TimeSpan.FromMilliseconds(10);
            await app.StartAsync().ConfigureAwait(false);
            File.WriteAllText(Path.Combine(save, HostSettingsStore.FileName), $"{{\"WebPort\":{new Uri(app.Urls.Single()).Port}}}");
            var secret = HostSetupSecret.Create(save);
            var output = new StringWriter();
            string[] args = [WorldDataMoveBackCli.Argument, "--save", save];
            var exit = await WorldDataMoveBackCli.RunAsync(withArgument ? [.. args, WorldDataMoveBackCli.YesArgument] : args, new StringReader(withArgument ? string.Empty : " Yes\n"), output).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(exit, Is.EqualTo(ok ? 0 : 1));
                Assert.That(token, Is.EqualTo(secret));
                Assert.That(output.ToString(), Does.Contain("20%").And.Contain("40%").And.Contain("What happened.").And.Contain("Chuyện đã xảy ra."));
                Assert.That(output.ToString(), Does.Not.Contain(secret));
            });
        }
        finally
        {
            WorldDataMoveBackCli.PollInterval = poll;
            Directory.Delete(save, true);
        }
    }

    /// <summary>
    /// The host reads what comes back, the shared settings included, before anything happens; without a clear yes
    /// HNMO isn't asked at all.
    /// </summary>
    /// <param name="answer">The answer; empty when there is no keyboard.</param>
    [TestCase("")]
    [TestCase("\n")]
    [TestCase("no\n")]
    public async Task NothingHappensWithoutAYesAsync(string answer)
    {
        var save = Lifecycle.NewTempFolder("hnmo-back");
        var asked = 0;
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.MapFallback(() =>
        {
            asked++;
            return Results.Ok(new { ok = true });
        });
        try
        {
            await app.StartAsync().ConfigureAwait(false);
            File.WriteAllText(Path.Combine(save, HostSettingsStore.FileName), $"{{\"WebPort\":{new Uri(app.Urls.Single()).Port}}}");
            HostSetupSecret.Create(save);
            var output = new StringWriter();
            var exit = await WorldDataMoveBackCli.RunAsync([WorldDataMoveBackCli.Argument, "--save", save], new StringReader(answer), output).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(exit, Is.EqualTo(1));
                Assert.That(asked, Is.Zero);
                Assert.That(output.ToString(), Does.Contain("The settings of the shared admin panel come along too").And.Contain("Cài đặt trong trang quản trị chung cũng được đưa về"));
                Assert.That(output.ToString(), Does.Contain("nothing was changed").And.Contain("chưa thay đổi gì"));
            });
        }
        finally
        {
            Directory.Delete(save, true);
        }
    }

    /// <summary>Without a running HNMO the command says what to do.</summary>
    [Test]
    public async Task ItNeedsARunningHnmoAsync()
    {
        var save = Lifecycle.NewTempFolder("hnmo-back");
        try
        {
            var output = new StringWriter();
            Assert.That(await WorldDataMoveBackCli.RunAsync([WorldDataMoveBackCli.Argument, "--save", save], TextReader.Null, output).ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(output.ToString(), Does.Contain("Start HNMO first"));
        }
        finally
        {
            Directory.Delete(save, true);
        }
    }
}
