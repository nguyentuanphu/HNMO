using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using System.Text.Json;

namespace HNMO.Launcher.Tests;

/// <summary>The rescue command of a computer without the HNMO window (start-hnmo.sh --rescue).</summary>
[TestFixture]
public sealed class RescueCliTests
{
    private static readonly string Secret = new('a', 64);
    private string _save = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._save = Path.Combine(Path.GetTempPath(), "hnmo-rescue-" + Guid.NewGuid().ToString("N"), "save");
        Directory.CreateDirectory(this._save);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(Path.GetDirectoryName(this._save)!, recursive: true);

    [TestCase("y", 0)]
    [TestCase("n", 2)]
    [TestCase(null, 2)]
    public async Task PutsTheDataBackOnlyAfterAYesAsync(string? answer, int exitCode)
    {
        await using var hnmo = await FakeHnmo.StartAsync(this._save, canRollback: true);

        var (code, text) = await this.RunAsync(answer);

        Assert.That(code, Is.EqualTo(exitCode), text);
        Assert.That(hnmo.Calls, Is.EqualTo(exitCode == 0 ? new[] { "rollback snap-1", "restart", "operation", "operation" } : Array.Empty<string>()));
        Assert.That(hnmo.EverRefused, Is.False, "every request carries the host key");
        Assert.That(text, Does.Not.Contain(Secret));
    }

    [Test]
    public async Task YesOnTheCommandLineAsksNothingAsync()
    {
        await using var hnmo = await FakeHnmo.StartAsync(this._save, canRollback: true);

        var (code, text) = await this.RunAsync(null, "--yes");

        Assert.That(code, Is.Zero, text);
        Assert.That(text, Does.Not.Contain("[y/N]"));
        Assert.That(text, Does.Contain("HNMO is running again").And.Contain("HNMO đã chạy lại"));
    }

    [Test]
    public async Task AFailedRollbackIsAFailureAndStartsNothingAsync()
    {
        await using var hnmo = await FakeHnmo.StartAsync(this._save, canRollback: true, rollbackWorks: false);

        var (code, text) = await this.RunAsync("y");

        Assert.That(code, Is.EqualTo(1));
        Assert.That(text, Does.Contain("rescue copy is not usable"));
        Assert.That(hnmo.Calls, Is.EqualTo(new[] { "rollback snap-1" }));
    }

    [Test]
    public async Task RealmsThatDoNotStartAreReportedAsync()
    {
        await using var hnmo = await FakeHnmo.StartAsync(this._save, canRollback: true, restartWorks: false);

        var (code, text) = await this.RunAsync("y");

        Assert.That(code, Is.EqualTo(1));
        Assert.That(text, Does.Contain("The data is back, but the realms didn't start").And.Contain("port in use"));
    }

    [Test]
    public async Task WithNothingToRescueItChangesNothingAsync()
    {
        await using var hnmo = await FakeHnmo.StartAsync(this._save, canRollback: false);

        var (code, text) = await this.RunAsync("y");

        Assert.That(code, Is.Zero);
        Assert.That(text, Does.Contain("nothing to rescue").And.Contain("Không có gì cần cứu"));
        Assert.That(hnmo.Calls, Is.Empty);
    }

    [Test]
    public async Task WithoutARunningHnmoItSaysWhatToDoAsync()
    {
        var (withoutKey, keyText) = await this.RunAsync("y");
        Assert.That(withoutKey, Is.EqualTo(1));
        Assert.That(keyText, Does.Contain("Start HNMO first"));

        await File.WriteAllTextAsync(Path.Combine(this._save, HostSetupSecret.FileName), Secret);
        await File.WriteAllTextAsync(Path.Combine(this._save, "hnmo-settings.json"), """{"WebPort": 1}""");
        var (notRunning, runText) = await this.RunAsync("y");
        Assert.That(notRunning, Is.EqualTo(1));
        Assert.That(runText, Does.Contain("HNMO isn't answering"));
    }

    [Test]
    public void TheTextsNameTheWayOfEachSystem()
    {
        Assert.That(RescueCli.IsRescueCommand(["--rescue"]), Is.True);
        Assert.That(RescueCli.IsRescueCommand(["--create-admin"]), Is.False);
        Assert.That(RescueCli.IsRescueCommand([]), Is.False);
        foreach (var text in new[] { RescueText.UndoEn(windows: false), RescueText.UndoVi(windows: false), RescueText.RestoreEn(windows: false), RescueText.RestoreVi(windows: false) })
        {
            Assert.That(text, Does.Contain("./start-hnmo.sh --rescue").And.Not.Contain("/control"));
        }

        Assert.That(RescueText.UndoEn(windows: true), Does.Contain("Get my data back"));
        Assert.That(RescueText.UndoVi(windows: true), Does.Contain("Lấy lại dữ liệu"));
        Assert.That(RescueText.RestoreEn(windows: true), Does.Contain("HNMO window"));
        Assert.That(RescueText.RestoreVi(windows: true), Does.Contain("cửa sổ HNMO"));
    }

    private async Task<(int Code, string Text)> RunAsync(string? answer, params string[] more)
    {
        using var output = new StringWriter();
        var code = await RescueCli.RunAsync(["--rescue", "--save", this._save, .. more], new StringReader(answer ?? string.Empty), output, TimeSpan.FromMilliseconds(10));
        return (code, output.ToString());
    }

    private sealed class FakeHnmo(WebApplication app) : IAsyncDisposable
    {
        public List<string> Calls { get; } = [];

        public bool EverRefused { get; private set; }

        public static async Task<FakeHnmo> StartAsync(string save, bool canRollback, bool rollbackWorks = true, bool restartWorks = true)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            var fake = new FakeHnmo(app);
            app.Use(async (context, next) =>
            {
                if (context.Request.Headers[HostSetupSecret.HeaderName] != Secret)
                {
                    fake.EverRefused = true;
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }

                await next(context);
            });
            app.MapGet("/api/control/status", () => Results.Json(new { restoreSnapshots = new[] { new { id = "snap-0", canRollback = false, createdSydney = "old" }, new { id = "snap-1", canRollback, createdSydney = "2026-12-22 23:00" } } }));
            app.MapPost("/api/control/restore-snapshots/rollback", (JsonElement body) =>
            {
                fake.Calls.Add("rollback " + body.GetProperty("snapshotId").GetString());
                return rollbackWorks
                    ? Results.Json(new { ok = true, dbRestored = true })
                    : Results.Json(new { ok = false, message = "The rescue copy is not usable" }, statusCode: 409);
            });
            app.MapPost("/api/control/restart", () =>
            {
                fake.Calls.Add("restart");
                return Results.Json(new { operationId = "op-1", state = "accepted", ok = false }, statusCode: 202);
            });
            app.MapGet("/api/control/operations/op-1", () =>
            {
                fake.Calls.Add("operation");
                if (fake.Calls.Count(call => call == "operation") == 1)
                {
                    return Results.Json(new { operationId = "op-1", state = "accepted", ok = false });
                }

                return restartWorks ? Results.Json(new { state = "done", ok = true }) : Results.Json(new { state = "failed", ok = false, error = "port in use" });
            });
            await app.StartAsync();
            var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port;
            await File.WriteAllTextAsync(Path.Combine(save, HostSetupSecret.FileName), Secret);
            await File.WriteAllTextAsync(Path.Combine(save, "hnmo-settings.json"), $$"""{"WebPort": {{port}}}""");
            return fake;
        }

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
