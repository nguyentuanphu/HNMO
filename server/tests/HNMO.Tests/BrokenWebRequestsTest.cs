// <copyright file="BrokenWebRequestsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.ItemTrail;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Sends broken requests to the inspect, timetable and item trail endpoints of a real web server: each one has to be
/// answered, and none may end in an exception. A longer run: <c>HNMO_FUZZ_WEB</c> = number of requests.
/// </summary>
[TestFixture]
public sealed class BrokenWebRequestsTest
{
    private static readonly string[] Paths =
    [
        "/portal/inspect", "/portal/account/inspect-privacy", "/portal/events/timetable", "/portal/public/item-trail",
    ];

    private static readonly string[] Names =
    [
        "realm", "target", "lang", "characterName", "fromDate", "toDate", "character", "itemQuery", "eventType", "page", "limit",
    ];

    private static readonly string[] Values =
    [
        string.Empty, " ", "s6", "S6 ", "classic", "arena", "default", "é", "mùa", "s6\r\nX-A: b", "s6\"", "a,b", "*", "\0", "\u0085", "\u00a0", "😀", "\ufffe", "\uffff",
        new string('x', 59) + "😀", new string('é', 60), new string('a', 5000), "0", "-1", "2147483647", "2147483648", "42949674", "1.5", "1e9", "NaN", "null",
        "0001-01-01", "9999-12-31", "2026-02-30", "2026-12-31", "../../etc", "..\\x", "<script>", "%", "%s%n", "{0}", "' or 1=1 --", "Target", "Requester", "pickup", "all", "Kiếm",
    ];

    private static readonly string[] Bodies =
    [
        string.Empty, "null", "{}", "[]", "\"x\"", "{\"characterName\":null}", "{\"characterName\":5}", "{\"characterName\":\"\\ud800\",\"hideEquipment\":true}",
        "{\"realmKey\":\"é\",\"characterName\":\"Target\",\"hideEquipment\":\"yes\"}", "{\"realmKey\":\"s6\",\"characterName\":\"Target\",\"hideEquipment\":true,\"applyToAccount\":true}",
        "{\"applyToAccount\":true}", "{", "{\"a\":" + new string('[', 100),
    ];

    /// <summary>Broken requests are answered, and none of them ends in an exception.</summary>
    [Test]
    public async Task BrokenRequestsAreAnsweredAsync()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable("HNMO_FUZZ_WEB"), out var given) ? given : 3000;
        var seed = int.TryParse(Environment.GetEnvironmentVariable("HNMO_FUZZ_SEED"), out var givenSeed) ? givenSeed : 1;
        var directory = Directory.CreateTempSubdirectory("hnmo-web-fuzz").FullName;
        await using var writer = new PublicItemTrailWriter(directory, isHubEnabled: () => true);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = true });
        for (var i = 0; i < 30; i++)
        {
            Assert.That(writer.TryEnqueue(new PublicItemTrailRecordInput { RealmKey = "s6", EventType = "box", CharacterName = "Target", ItemNameEn = "Sword " + i, ItemNameVi = "Kiếm " + i, SourceLabel = "Box" }), Is.True);
        }

        await writer.FlushAsync().ConfigureAwait(false);
        var ticks = 0L;
        DateTimeOffset Clock() => DateTimeOffset.UtcNow.AddMinutes(Interlocked.Increment(ref ticks) * 2);
        var faults = new ConcurrentDictionary<string, (int Count, string Request)>();
        var statuses = new ConcurrentDictionary<string, int>();

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton(writer);
        builder.Services.AddSingleton(new PublicItemTrailRateLimiter(Clock));
        builder.Services.AddSingleton<IPortalEventsScheduleProvider>(new Schedule());
        builder.Services.AddSingleton(new PlayerInspectService(new World(), isFeatureEnabled: () => true, utcNow: Clock));
        await using var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("account", "acct_r"), new Claim("character", "Requester")], "Portal"));
            try
            {
                await next(context).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not BadHttpRequestException)
            {
                var place = ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("HNMO.", StringComparison.Ordinal))?.Trim() ?? "?";
                var request = context.Request.Path + context.Request.QueryString;
                faults.AddOrUpdate($"{ex.GetType().Name}: {ex.Message} {place}", _ => (1, request), (_, old) => (old.Count + 1, old.Request.Length <= request.Length ? old.Request : request));
                context.Response.StatusCode = 500;
            }
        });
        app.MapPlayerInspectEndpoints();
        app.MapEventsTimetableEndpoints();
        app.MapPublicItemTrailEndpoints();
        await app.StartAsync().ConfigureAwait(false);
        var port = new Uri(app.Urls.First()).Port;

        await Parallel.ForAsync(0, count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (number, _) =>
        {
            var random = new Random((seed * 1_000_003) + number);
            var (path, request) = CreateRequest(random);
            var status = await SendAsync(port, request).ConfigureAwait(false);
            statuses.AddOrUpdate($"{path} {status}", 1, (_, old) => old + 1);
            if (status is null or 500)
            {
                faults.TryAdd($"{path}: status {status?.ToString() ?? "none"}", (1, Encoding.Latin1.GetString(request)));
            }
        }).ConfigureAwait(false);

        await app.StopAsync().ConfigureAwait(false);
        foreach (var (key, value) in statuses.OrderBy(s => s.Key))
        {
            TestContext.Out.WriteLine($"{key}: {value}");
        }

        foreach (var name in Paths)
        {
            Assert.That(statuses.Keys, Has.Some.EqualTo(name + " 200"), "test setup");
        }

        Assert.That(faults.Select(f => $"{f.Value.Count} x {f.Key} <= {f.Value.Request[..Math.Min(300, f.Value.Request.Length)]}"), Is.Empty);
    }

    private static (string Path, byte[] Request) CreateRequest(Random random)
    {
        var path = Paths[random.Next(Paths.Length)];
        var query = new StringBuilder();
        for (var i = random.Next(6); i > 0; i--)
        {
            query.Append(query.Length == 0 ? '?' : '&').Append(Names[random.Next(Names.Length)]).Append('=').Append(Escape(CreateValue(random)));
        }

        var isPut = path.EndsWith("privacy", StringComparison.Ordinal) && random.Next(2) == 0;
        var body = isPut ? Bodies[random.Next(Bodies.Length)] : string.Empty;
        if (isPut && random.Next(4) == 0)
        {
            body = body[..random.Next(body.Length + 1)];
        }

        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var tag = random.Next(4) == 0 ? "If-None-Match: " + new[] { "*", "\"", ",,,", "W/\"x\"", new string(',', 2000) }[random.Next(5)] + "\r\n" : string.Empty;
        var head = $"{(isPut ? "PUT" : "GET")} {path}{query} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n{tag}{(isPut ? $"Content-Type: application/json\r\nContent-Length: {bodyBytes.Length}\r\n" : string.Empty)}\r\n";
        return (path, [.. Encoding.ASCII.GetBytes(head), .. bodyBytes]);
    }

    private static byte[] CreateValue(Random random)
    {
        var value = Encoding.UTF8.GetBytes(Values[random.Next(Values.Length)]);
        if (random.Next(4) == 0)
        {
            var noise = new byte[random.Next(1, 90)];
            random.NextBytes(noise);
            return [.. value, .. noise];
        }

        return value;
    }

    private static string Escape(byte[] bytes) => string.Concat(bytes.Select(b => char.IsAsciiLetterOrDigit((char)b) ? ((char)b).ToString() : $"%{b:X2}"));

    private static async Task<int?> SendAsync(int port, byte[] request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        var stream = client.GetStream();
        await stream.WriteAsync(request).ConfigureAwait(false);
        using var answer = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await stream.CopyToAsync(answer, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // What came until then counts.
        }

        var match = Regex.Match(Encoding.Latin1.GetString(answer.ToArray()), @"^HTTP/1\.1 (\d+)");
        return match.Success ? int.Parse(match.Groups[1].Value) : null;
    }

    private sealed class World : IInspectWorldProvider
    {
        public ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerAsync(string realmKey, string characterName, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<InspectPlayerSnapshot?>(new() { RealmKey = realmKey, AccountKey = "acct_t", CharacterName = characterName });

        public ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerByAccountAsync(string realmKey, string accountKey, CancellationToken cancellationToken = default)
            => this.FindOnlinePlayerAsync(realmKey, "Requester", cancellationToken);
    }

    private sealed class Schedule : IPortalEventsScheduleProvider
    {
        public bool IsFeatureEnabled() => true;

        public ValueTask<PortalEventsScheduleData> GetScheduleAsync(string realmKey, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(new PortalEventsScheduleData
            {
                Snapshot = new TimetableSnapshot { Enabled = true, NowUtc = DateTime.UtcNow, TimeZoneId = "Australia/Sydney", FindGmWinners = [], Entries = [] },
            });
    }
}
