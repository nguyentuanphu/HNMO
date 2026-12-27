// <copyright file="WorldDataMoveRealPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Lifecycle = MultiRealmRealPostgresAndConcurrencyTests;

/// <summary>
/// The first start of a version which moves the Season 6.3 data into its own database: with the real launcher, a real
/// PostgreSQL and a small program in place of the game server. The move itself is tested with the server's real program
/// (SplitSeasonSixReturnPostgresTests).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed partial class WorldDataMoveRealPostgresTests
{
    private const string ServerSource = """
        using System;
        using System.Diagnostics;
        using System.IO;
        using System.Net;
        using System.Net.Sockets;
        using System.Text;
        using System.Threading;
        class Program {
            static void Event(string line) {
                // Alone in the file: on Linux two programs may append at the same time, and then one line replaces the other.
                var bytes = Encoding.UTF8.GetBytes(line + "\n");
                for (int i = 0; i < 200; i++) {
                    try {
                        using (var file = new FileStream("events.log", FileMode.Append, FileAccess.Write, FileShare.None)) file.Write(bytes, 0, bytes.Length);
                        return;
                    } catch (IOException) { Thread.Sleep(5); }
                }
            }
            static int Main(string[] args) {
                if (Array.IndexOf(args, "--prepare-db") >= 0) return 0;
                string season = Environment.GetEnvironmentVariable("HNMO_SEASON");
                if (string.IsNullOrEmpty(season)) season = "s6";
                string mode = Environment.GetEnvironmentVariable("HNMO_HOST_MODE");
                if (mode == "shared") season = "shared";
                string[] cfg = File.ReadAllLines("stub-config.txt");
                if (Array.IndexOf(args, "--rename-login-names") >= 0) {
                    string how = File.Exists("rename.txt") ? File.ReadAllText("rename.txt").Trim() : "done";
                    string backup = "-";
                    foreach (string arg in args) if (arg.StartsWith("--backup=")) backup = arg.Substring(9);
                    Event("RENAME " + backup);
                    if (how == "crash") return 134;
                    string list = Path.Combine(Path.GetDirectoryName(Environment.GetEnvironmentVariable("HNMO_SETTINGS_FILE")), "login-renames.json");
                    string text = File.ReadAllText(list);
                    foreach (string old in new[] { "waiting", "running" }) text = text.Replace("\"" + old + "\"", "\"" + how + "\"");
                    File.WriteAllText(list, how == "damaged" ? "{" : text);
                    return how == "done" ? 0 : 1;
                }

                if (Array.IndexOf(args, "--move-world-data") >= 0) {
                    string behavior = File.Exists("move.txt") ? File.ReadAllText("move.txt").Trim() : "ok";
                    Event("MOVE " + season + " " + Environment.GetEnvironmentVariable("HNMO_SPLIT_S6_DB"));
                    Console.WriteLine("HNMO-MOVE {\"step\":\"copying\",\"done\":1,\"total\":2}");
                    if (behavior == "crash") return 134;
                    if (behavior != "ok") {
                        Console.WriteLine("HNMO-MOVE {\"step\":\"done\",\"done\":0,\"total\":0,\"result\":{\"ok\":false,\"reason\":\"" + behavior + "\"}}");
                        return 1;
                    }
                    // The server program creates its database at the first start.
                    var create = new ProcessStartInfo(cfg[1], "-h 127.0.0.1 -p " + cfg[2] + " -U postgres -d postgres -q -c \"CREATE DATABASE hnmo\"");
                    create.UseShellExecute = false;
                    create.EnvironmentVariables["PGPASSWORD"] = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
                    using (var psql = Process.Start(create)) { psql.WaitForExit(); }
                    var psi = new ProcessStartInfo(cfg[1], "-h 127.0.0.1 -p " + cfg[2] + " -U postgres -d hnmo -v ON_ERROR_STOP=1 -q -f moved.sql");
                    psi.UseShellExecute = false;
                    psi.EnvironmentVariables["PGPASSWORD"] = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
                    using (var psql = Process.Start(psi)) { psql.WaitForExit(); if (psql.ExitCode != 0) return 2; }
                    Console.WriteLine("HNMO-MOVE {\"step\":\"done\",\"done\":0,\"total\":0,\"result\":{\"ok\":true,\"reason\":\"moved\"}}");
                    return 0;
                }

                if (Array.IndexOf(args, "--move-world-data-back") >= 0) {
                    string back = File.Exists("move.txt") ? File.ReadAllText("move.txt").Trim() : "ok";
                    Event("BACK " + season);
                    if (back == "crash") return 134;
                    if (back != "ok") {
                        Console.WriteLine("HNMO-MOVE {\"step\":null,\"done\":0,\"total\":0,\"result\":{\"ok\":false,\"reason\":\"" + back + "\"}}");
                        return 1;
                    }
                    var undo = new ProcessStartInfo(cfg[1], "-h 127.0.0.1 -p " + cfg[2] + " -U postgres -d hnmo -v ON_ERROR_STOP=1 -q -c \"UPDATE hnmo.hnmo_split_migration SET status = 'rolled_back'\"");
                    undo.UseShellExecute = false;
                    undo.EnvironmentVariables["PGPASSWORD"] = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
                    using (var psql = Process.Start(undo)) { psql.WaitForExit(); if (psql.ExitCode != 0) return 2; }
                    Console.WriteLine("HNMO-MOVE {\"step\":null,\"done\":0,\"total\":0,\"result\":{\"ok\":true,\"reason\":\"moved\"}}");
                    return 0;
                }

                if (season == "shared" && File.Exists("shared-fails.txt")) { Event("SHARED-FAILS"); return 3; }
                if (season == "s6" && File.Exists("s6-fails.txt")) { Event("S6-FAILS"); return 3; }
                int connect = int.Parse(cfg[0]);
                string urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
                int admin = new Uri(urls.Split(';')[0]).Port;
                string token = Environment.GetEnvironmentVariable("HNMO_SHUTDOWN_TOKEN") ?? "";
                if (mode != "realm") {
                    int[] offsets = season == "shared" ? new[] { 0, 100, 200, 300 } : new[] { season == "s9" ? 100 : season == "arena" ? 200 : season == "classic" ? 300 : 0 };
                    foreach (int offset in offsets) new TcpListener(IPAddress.Loopback, connect + offset).Start();
                }
                var listener = new TcpListener(IPAddress.Loopback, admin);
                Event("START " + season); // Before the port opens: then the launcher goes on, and the test reads it.
                listener.Start();
                while (true) {
                    using (var client = listener.AcceptTcpClient()) {
                        try {
                            var stream = client.GetStream();
                            stream.ReadTimeout = 2000;
                            var buffer = new byte[8192];
                            int read = stream.Read(buffer, 0, buffer.Length);
                            if (read <= 0) continue;
                            string request = Encoding.UTF8.GetString(buffer, 0, read);
                            bool stop = request.StartsWith("POST /api/internal/shutdown") && token.Length > 0 && request.IndexOf(token) >= 0;
                            string body = "{\"ok\":true,\"saved\":0,\"players\":0}";
                            var answer = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n" + body);
                            stream.Write(answer, 0, answer.Length);
                            stream.Flush();
                            if (stop) { Event("STOP " + season); Thread.Sleep(100); return 0; }
                        } catch (IOException) { }
                    }
                }
            }
        }
        """;

    private const string LegacyWorldSql = """
        CREATE TABLE IF NOT EXISTS public."__EFMigrationsHistory" ("MigrationId" text);
        CREATE SCHEMA IF NOT EXISTS config;
        CREATE TABLE IF NOT EXISTS config."GameConfiguration" ("Id" int);
        INSERT INTO config."GameConfiguration" VALUES (1);
        """;

    private const string MovedSql = """
        CREATE SCHEMA IF NOT EXISTS hnmo;
        CREATE TABLE IF NOT EXISTS hnmo.hnmo_split_migration (status text);
        INSERT INTO hnmo.hnmo_split_migration VALUES ('completed');
        SELECT 'CREATE DATABASE hnmo_s6' WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'hnmo_s6')\gexec
        """;

    /// <summary>The data is moved after the shared host is up and before any game opens; the next start does nothing again.</summary>
    [Test]
    public async Task TheDataIsMovedBeforeTheGamesOpenAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);

        var events = host.Events();
        var state = WorldDataMoveState.Read(host.SaveDir);
        Assert.Multiple(() =>
        {
            Assert.That(events[0], Is.EqualTo("START shared"));
            Assert.That(events[1], Is.EqualTo("MOVE s6 1"));
            Assert.That(events.Skip(2), Is.EquivalentTo(new[] { "START s6", "START s9" }));
            Assert.That(state?.State, Is.EqualTo(WorldDataMoveState.Done));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
            Assert.That(host.Launcher.DescribeWorldDataMove()?.State, Is.EqualTo("done"));
        });

        await host.StopAsync().ConfigureAwait(false);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Is.EquivalentTo(new[] { "START shared", "START s6", "START s9" }));
        Assert.That(host.Launcher.DescribeWorldDataMove()?.State, Is.EqualTo("done"), "after a restart");

        (WorldDataMoveState.Read(host.SaveDir)! with { AtUtc = DateTime.UtcNow.AddDays(-8) }).Write(host.SaveDir);
        Assert.That(host.Launcher.DescribeWorldDataMove(), Is.Null, "a week later");
    }

    /// <summary>When it doesn't work, the same start opens all games in the old mode, and says why.</summary>
    /// <param name="behavior">What the server program does.</param>
    /// <param name="reason">The reason which the host gets.</param>
    [TestCase("open-coin-transfers", "open-coin-transfers")]
    [TestCase("crash", "failed")]
    public async Task WithoutSuccessTheGamesOpenInTheOldModeAsync(string behavior, string reason)
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        host.WriteServerFile("move.txt", behavior);
        for (var start = 1; start <= WorldDataMoveState.MaxTries + 1; start++)
        {
            host.ClearEvents();
            await host.StartAsync().ConfigureAwait(false);
            var events = host.Events();
            var state = WorldDataMoveState.Read(host.SaveDir);
            Assert.Multiple(() =>
            {
                Assert.That(events.TakeLast(2), Is.EquivalentTo(new[] { "START s6", "START s9" }), $"start {start}");
                Assert.That(events.Count(e => e.StartsWith("MOVE", StringComparison.Ordinal)), Is.EqualTo(start <= WorldDataMoveState.MaxTries ? 1 : 0), $"start {start}");
                Assert.That(state?.State, Is.EqualTo(WorldDataMoveState.Failed));
                Assert.That(state?.Reason, Is.EqualTo(reason));
                Assert.That(state?.Tries, Is.EqualTo(Math.Min(start, WorldDataMoveState.MaxTries)));
                Assert.That(host.Settings().StandaloneSharedHostMode, Is.False);
                Assert.That(host.Launcher.DescribeWorldDataMove()?.State, Is.EqualTo("failed"));
                Assert.That(host.Launcher.DescribeWorldDataMove()?.CanTryAgain, Is.EqualTo(start >= WorldDataMoveState.MaxTries));
                Assert.That(host.PlayersMovingData(), Is.Null, "the games are open");
            });
            await host.StopAsync().ConfigureAwait(false);
        }

        // The host solved it and pressed "Try again".
        File.Delete(Path.Combine(host.ServerDir, "move.txt"));
        Assert.That(host.Launcher.AllowWorldDataMoveAgain(), Is.True);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events().Take(2), Is.EqualTo(new[] { "START shared", "MOVE s6 1" }));
            Assert.That(WorldDataMoveState.Read(host.SaveDir)?.State, Is.EqualTo(WorldDataMoveState.Done));
            Assert.That(host.Launcher.AllowWorldDataMoveAgain(), Is.False);
        });
    }

    /// <summary>
    /// The database ends in the middle of the move: the same start brings it back and opens every season in the old mode.
    /// </summary>
    [Test]
    public async Task WithoutItsDatabaseTheMoveStopsAndTheGamesOpenAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true, classic: true).ConfigureAwait(false);
        Task? session = null;
        host.Launcher.MoveWorldDataForTests = async (_, cancellationToken) =>
        {
            session = host.ExecAsync("SELECT pg_sleep(3);");
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            host.EndDatabase();
            return new WorldDataMoveReportResult(false, "failed", "Connection is not open");
        };
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        await session!.ConfigureAwait(false);
        await host.ExecAsync("SELECT 1;").ConfigureAwait(false);
        var events = host.Events();
        Assert.Multiple(() =>
        {
            Assert.That(events.TakeLast(3), Is.EquivalentTo(new[] { "START s6", "START s9", "START classic" }));
            Assert.That(host.Launcher.DescribeWorldDataMove()?.TextEn, Does.Contain("the games open as before"));
        });
    }

    /// <summary>When Season 6.3 doesn't open after a failed move, nothing says that the games run.</summary>
    [Test]
    public async Task AClosedSeasonIsSaidAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true, seasonNine: false).ConfigureAwait(false);
        host.WriteServerFile("move.txt", "crash");
        host.WriteServerFile("s6-fails.txt", string.Empty);
        var (ok, _) = await host.Launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
        var view = host.Launcher.DescribeWorldDataMove();
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(view?.TextEn, Does.Contain("Your data is safe").And.Contain("Season 6.3 isn't running now").And.Not.Contain("as before"));
            Assert.That(view?.TextVi, Does.Contain("Dữ liệu vẫn an toàn").And.Contain("Season 6.3 không chạy").And.Not.Contain("như trước"));
        });
    }

    /// <summary>While the data is moved, and until the games are open, the pages of the players and the host say so.</summary>
    [Test]
    public async Task ThePagesSayThatTheDataIsMovedAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        var moving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var goOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Launcher.MoveWorldDataForTests = async (reports, _) =>
        {
            reports.Report(new WorldDataMoveReport("copying", 1, 2, null));
            moving.SetResult();
            await goOn.Task.ConfigureAwait(false);
            return new WorldDataMoveReportResult(false, "in-use");
        };
        var start = host.StartAsync();
        await moving.Task.WaitAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        var view = host.Launcher.DescribeWorldDataMove();
        Assert.Multiple(() =>
        {
            Assert.That(view?.State, Is.EqualTo("moving"));
            Assert.That(view?.AllGamesClosed, Is.True);
            Assert.That(view?.Percent, Is.InRange(30, 45));
            Assert.That(view?.TextEn, Does.Contain("All games stay closed"));
            Assert.That(view?.TextVi, Does.Contain("Tất cả game tạm đóng"));
            Assert.That(host.PlayersMovingData(), Is.EqualTo(view?.Percent));
        });
        goOn.SetResult();
        await start.ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.PlayersMovingData(), Is.Null);
            Assert.That(host.Launcher.DescribeWorldDataMove()?.TextEn, Does.Contain("Another program uses the database"));
        });
    }

    /// <summary>
    /// With Season 6.3 off nothing is moved, but the other seasons couldn't start in the new mode when PostgreSQL doesn't allow
    /// what the shared coins need. So they open in the old mode, and the host reads which setting is missing.
    /// </summary>
    [Test]
    public async Task WithoutTwoStepCommitsTheOldModeStaysAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: false).ConfigureAwait(false);
        host.Launcher.MoveWorldDataForTests = (_, _) => throw new InvalidOperationException("Season 6.3 is off.");
        host.Launcher.TwoStepCommitsAreOffForTests = true;

        await host.StartAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(host.Events()[^1], Is.EqualTo("START s9"));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.False);
            Assert.That(WorldDataMoveState.Read(host.SaveDir)?.Reason, Is.EqualTo(WorldDataMoveTexts.NoPreparedTransactions));
            Assert.That(host.Launcher.DescribeWorldDataMove()?.TextEn, Does.Contain("max_prepared_transactions"));
        });
    }

    /// <summary>
    /// The host's command brings the data back while no program uses the database, and the games open in the old mode. HNMO
    /// doesn't move it again by itself; "Try again" does.
    /// </summary>
    [Test]
    public async Task TheHostCanBringTheDataBackAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);

        host.ClearEvents();
        var outcome = await host.Launcher.BringWorldDataBackAsync(CancellationToken.None).ConfigureAwait(false);
        var events = host.Events();
        var back = Array.IndexOf(events, "BACK s6");
        Assert.Multiple(() =>
        {
            Assert.That(outcome.Ok, Is.True, outcome.Error);
            Assert.That(outcome.MessageEn, Does.Contain("install the older version now"));
            Assert.That(events.Take(back), Is.EquivalentTo(new[] { "STOP s6", "STOP s9", "STOP shared" }), "every program has stopped before");
            Assert.That(events.Skip(back + 1), Is.EquivalentTo(new[] { "START s6", "START s9" }));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.False);
            Assert.That(host.Launcher.DescribeWorldDataMove()?.CanTryAgain, Is.True);
        });

        await host.StopAsync().ConfigureAwait(false);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Is.EquivalentTo(new[] { "START s6", "START s9" }), "it stays where the host wants it");
        await host.StopAsync().ConfigureAwait(false);

        // An update doesn't undo the host's choice either.
        (WorldDataMoveState.Read(host.SaveDir)! with { Version = "0.0.1" }).Write(host.SaveDir);
        Assert.That(WorldDataMoveState.Read(host.SaveDir)!.Version, Is.EqualTo("0.0.1"));
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Is.EquivalentTo(new[] { "START s6", "START s9" }), "a new version doesn't move it again by itself");
        await host.StopAsync().ConfigureAwait(false);

        Assert.That(host.Launcher.AllowWorldDataMoveAgain(), Is.True);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events().Take(2), Is.EqualTo(new[] { "START shared", "MOVE s6 1" }));
    }

    /// <summary>The state file can't be written: nothing is stopped or moved, and the host gets the reason.</summary>
    [Test]
    public async Task WithoutItsFileTheWayBackDoesntBeginAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        var file = Path.Combine(host.SaveDir, WorldDataMoveState.FileName);
        File.Delete(file);
        Directory.CreateDirectory(file); // refuses the file on every system
        host.ClearEvents();
        var outcome = await host.Launcher.BringWorldDataBackAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(outcome.Ok, Is.False);
            Assert.That(outcome.MessageEn, Does.Contain(WorldDataMoveState.FileName));
            Assert.That(host.Events(), Is.Empty);
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
        });
    }

    /// <summary>The data was moved, but the state file couldn't say so: the games open, and the next start corrects the file.</summary>
    [Test]
    public async Task TheDataIsMovedAlsoWithoutItsFileAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        var file = Path.Combine(host.SaveDir, WorldDataMoveState.FileName);
        host.Launcher.IsUpdateConfirmedForTests = () =>
        {
            if (!Directory.Exists(file))
            {
                File.Delete(file);
                Directory.CreateDirectory(file); // refuses the file on every system
            }

            return true;
        };
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events().Take(2), Is.EqualTo(new[] { "START shared", "MOVE s6 1" }));
        Assert.That(host.Events(), Does.Contain("START s6").And.Contain("START s9"));
        await host.StopAsync().ConfigureAwait(false);

        Directory.Delete(file);
        host.Launcher.IsUpdateConfirmedForTests = null;
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Is.EquivalentTo(new[] { "START shared", "START s6", "START s9" }));
    }

    /// <summary>The data is back, but HNMO ended before it noted that: it isn't moved again without the host's "Try again".</summary>
    [Test]
    public async Task ReturnedDataStaysAlsoWithoutItsNoteAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        Assert.That((await host.Launcher.BringWorldDataBackAsync(CancellationToken.None).ConfigureAwait(false)).Ok, Is.True);
        await host.StopAsync().ConfigureAwait(false);
        new WorldDataMoveState(WorldDataMoveState.Returning, 1, null).Write(host.SaveDir);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), Is.EquivalentTo(new[] { "START s6", "START s9" }));
            Assert.That(WorldDataMoveState.Read(host.SaveDir)?.IsMovedBack, Is.True);
        });
    }

    /// <summary>When the data can't be brought back, the games open in the new mode again, and the host gets the reason.</summary>
    /// <param name="behavior">What the server program does.</param>
    [TestCase("disk-full")]
    [TestCase("crash")]
    public async Task ARefusedWayBackChangesNothingAsync(string behavior)
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        host.WriteServerFile("move.txt", behavior);
        host.ClearEvents();
        var outcome = await host.Launcher.BringWorldDataBackAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(outcome.Ok, Is.False);
            Assert.That(outcome.MessageEn, Does.Contain("couldn't be brought back").And.Contain("Don't install an older version yet"));
            Assert.That(host.Events().TakeLast(3), Is.EquivalentTo(new[] { "START shared", "START s6", "START s9" }));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
            Assert.That(WorldDataMoveState.Read(host.SaveDir)?.State, Is.EqualTo(WorldDataMoveState.Done));
        });
    }

    /// <summary>HNMO ended while the data was brought back: the next starts go on with it, but not forever.</summary>
    /// <param name="tries">The tries which HNMO began before.</param>
    [TestCase(1)]
    [TestCase(WorldDataMoveState.MaxTries)]
    public async Task AnInterruptedWayBackGoesOnAsync(int tries)
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        await host.StopAsync().ConfigureAwait(false);
        new WorldDataMoveState(WorldDataMoveState.Returning, tries, null).Write(host.SaveDir);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        var goesOn = tries < WorldDataMoveState.MaxTries;
        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), goesOn ? Is.EqualTo(new[] { "BACK s6" }.Concat(host.Events().Skip(1))) : Has.None.EqualTo("BACK s6"));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.EqualTo(!goesOn));
        });
    }

    /// <summary>Only the copies which were set aside are listed, and only they can be deleted.</summary>
    [Test]
    public async Task OnlyOldWorldsAreListedAndDeletedAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        foreach (var name in new[] { "hnmo_old_20261222120000", "hnmo_s6_old_20261222130000", "hnmo_s6_old_20261399000000", "hnmo_s6_old_copy", "other_old_20261222120000" })
        {
            await host.ExecAsync($"CREATE DATABASE {name};").ConfigureAwait(false);
        }

        var list = await host.Launcher.ListOldWorldsAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(list.Select(old => (old.Name, old.IsSeasonSixOnly)), Is.EqualTo(new[] { ("hnmo_s6_old_20261222130000", true), ("hnmo_old_20261222120000", false) }));
        Assert.That(list.Select(old => old.SizeBytes), Is.All.Positive);
        foreach (var name in new[] { "hnmo", "hnmo_s6", "hnmo_s6_old_copy", "other_old_20261222120000", "x\"; DROP DATABASE hnmo; --" })
        {
            Assert.That(await host.Launcher.DeleteOldWorldAsync(name, CancellationToken.None).ConfigureAwait(false), Is.False, name);
        }

        Assert.That(await host.Launcher.DeleteOldWorldAsync(list[0].Name, CancellationToken.None).ConfigureAwait(false), Is.True);
        Assert.That((await host.Launcher.ListOldWorldsAsync(CancellationToken.None).ConfigureAwait(false)).Single().Name, Is.EqualTo("hnmo_old_20261222120000"));
    }

    /// <summary>A new installation begins in the new mode at its first start, and stays there.</summary>
    [Test]
    public async Task ANewInstallationBeginsInTheNewModeAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true, newInstall: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        var first = host.Events();
        Assert.Multiple(() =>
        {
            Assert.That(first.Take(2), Is.EqualTo(new[] { "START shared", "MOVE s6 1" }));
            Assert.That(first.Skip(2), Is.EquivalentTo(new[] { "START s6", "START s9" }));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
            Assert.That(host.Launcher.DescribeWorldDataMove(), Is.Null);
        });
        await host.StopAsync().ConfigureAwait(false);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Is.EquivalentTo(new[] { "START shared", "START s6", "START s9" }));
    }

    /// <summary>A shared host which doesn't start costs the host nothing.</summary>
    [Test]
    public async Task WithoutTheSharedHostTheGamesOpenInTheOldModeAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        host.WriteServerFile("shared-fails.txt", string.Empty);
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), Does.Not.Contain("START shared").And.Contain("START s6").And.Contain("START s9"));
            Assert.That(WorldDataMoveState.Read(host.SaveDir)?.Reason, Is.EqualTo(WorldDataMoveTexts.SharedHostFailed));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.False);
        });
    }

    /// <summary>With Season 6.3 off, the mode changes at once, and its data is moved when it is switched on.</summary>
    [Test]
    public async Task ASeasonWhichIsOffIsMovedWhenItIsSwitchedOnAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: false).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), Is.EqualTo(new[] { "START shared", "START s9" }));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
        });

        host.ClearEvents();
        var settings = host.Settings();
        settings.SeasonSixEnabled = true;
        HostSettingsStore.Save(host.SettingsPath, settings);
        host.WriteServerFile("move.txt", "disk-full");
        var (refused, error) = await host.Launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(refused, Is.False);
            Assert.That(error, Does.Contain("The disk is full."));
            Assert.That(host.Events(), Does.Not.Contain("START s6"));
        });

        File.Delete(Path.Combine(host.ServerDir, "move.txt"));
        host.ClearEvents();
        var (started, startError) = await host.Launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None).ConfigureAwait(false);
        Assert.That(started, Is.True, startError);
        Assert.That(host.Events(), Is.EqualTo(new[] { "MOVE s6 1", "START s6" }));
    }

    /// <summary>While HNMO can't read which database is the right one, Season 6.3 stays closed, instead of opening the wrong one.</summary>
    [Test]
    public async Task AnUnreadableRecordKeepsTheSeasonClosedAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: false).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        await host.ExecAsync("CREATE SCHEMA IF NOT EXISTS hnmo; CREATE TABLE hnmo.hnmo_split_migration (unreadable int);", "hnmo").ConfigureAwait(false);
        var settings = host.Settings();
        settings.SeasonSixEnabled = true;
        HostSettingsStore.Save(host.SettingsPath, settings);
        host.ClearEvents();

        var (started, error) = await host.Launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(started, Is.False);
            Assert.That(error, Does.Contain("couldn't read which of its databases is the right one"));
            Assert.That(host.Events(), Is.Empty, "neither moved nor started");
        });

        await host.ExecAsync("DROP TABLE hnmo.hnmo_split_migration;", "hnmo").ConfigureAwait(false);
        var (again, againError) = await host.Launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None).ConfigureAwait(false);
        Assert.That(again, Is.True, againError);
        Assert.That(host.Events(), Is.EqualTo(new[] { "MOVE s6 1", "START s6" }));
    }

    /// <summary>
    /// HNMO ended after the data was moved, or an old settings file came back: the record in the database decides, never the
    /// file, so that nobody plays on with the old data.
    /// </summary>
    [Test]
    public async Task TheRecordInTheDatabaseDecidesAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        await host.StopAsync().ConfigureAwait(false);

        var settings = host.Settings();
        settings.StandaloneSharedHostMode = false;
        HostSettingsStore.Save(host.SettingsPath, settings);
        host.Options.StandaloneSharedHostMode = false;
        new WorldDataMoveState(WorldDataMoveState.Failed, WorldDataMoveState.MaxTries, null).Write(host.SaveDir);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), Is.EquivalentTo(new[] { "START shared", "START s6", "START s9" }));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
            Assert.That(WorldDataMoveState.Read(host.SaveDir)?.State, Is.EqualTo(WorldDataMoveState.Done));
        });
    }

    /// <summary>
    /// A backup brings back the mode it was made in, in both directions: the data of an old one is moved again at the next
    /// start, and one of the new mode never opens the old world.
    /// </summary>
    [Test]
    public async Task ABackupBringsItsModeBackAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        await host.Launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
        var before = await host.BackUpAsync(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero)).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        var after = await host.BackUpAsync(new DateTimeOffset(2026, 12, 19, 4, 0, 0, TimeSpan.Zero)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(before.SeparateSeasonSix, Is.False);
            Assert.That(before.Databases, Does.Not.Contain("hnmo_s6"));
            Assert.That(after.SeparateSeasonSix, Is.True);
            Assert.That(after.Databases, Does.Contain("hnmo_s6"));
            Assert.That(ControlOperations.ListBackups(host.SaveDir).Select(b => b.SeparateSeasonSix), Is.EquivalentTo(new bool?[] { true, false }));
        });

        // The old backup holds Season 6.3, so nothing is missing in it.
        host.ClearEvents();
        await host.RestoreAsync(before).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events().Where(e => !e.StartsWith("STOP", StringComparison.Ordinal)).Take(2), Is.EqualTo(new[] { "START shared", "MOVE s6 1" }));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
        });

        // Back in the old mode, as after a move which didn't work; then the backup of the new mode.
        await host.StopAsync().ConfigureAwait(false);
        await host.RestoreAsync(before).ConfigureAwait(false);
        Assert.That(host.Settings().StandaloneSharedHostMode, Is.False);
        await host.RestoreAsync(after).ConfigureAwait(false);
        host.ClearEvents();
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), Is.EquivalentTo(new[] { "START shared", "START s6", "START s9" }));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
        });
    }

    /// <summary>Season 6.3 which is switched on while the update isn't confirmed waits too.</summary>
    [Test]
    public async Task SwitchingTheSeasonOnWaitsForTheConfirmedUpdateAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: false).ConfigureAwait(false);
        host.Launcher.IsUpdateConfirmedForTests = () => false;
        await host.StartAsync().ConfigureAwait(false);
        var settings = host.Settings();
        settings.SeasonSixEnabled = true;
        HostSettingsStore.Save(host.SettingsPath, settings);
        var (started, error) = await host.Launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(started, Is.False);
            Assert.That(error, Does.Contain("The update wasn't confirmed yet."));
            Assert.That(host.Events(), Has.None.StartsWith("MOVE"));
        });
    }

    /// <summary>The data isn't touched before the installer has confirmed the update.</summary>
    [Test]
    public async Task TheMoveWaitsForTheConfirmedUpdateAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        var confirmed = false;
        host.Launcher.IsUpdateConfirmedForTests = () => Volatile.Read(ref confirmed);
        var start = host.StartAsync();
        for (var i = 0; i < 600 && !host.Events().Contains("START shared"); i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
        }

        await Task.Delay(2500).ConfigureAwait(false);
        Assert.That(host.Events(), Is.EqualTo(new[] { "START shared" }));
        Volatile.Write(ref confirmed, true);
        await start.ConfigureAwait(false);
        Assert.That(host.Events()[1], Does.StartWith("MOVE s6"));
    }

    /// <summary>
    /// The installer goes back to the old version before it confirmed the update: the old version finds its data as before,
    /// also on a host without Season 6.3 data, and the next update still changes the mode.
    /// </summary>
    /// <param name="hasSeasonSixData">Whether there's a world of Season 6.3 (which is switched off then).</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AnUpdateWhichIsTakenBackChangesNothingAsync(bool hasSeasonSixData)
    {
        await using var host = await Host.CreateAsync(seasonSix: false, newInstall: !hasSeasonSixData).ConfigureAwait(false);
        host.Launcher.IsUpdateConfirmedForTests = () => false;
        using var cancel = new CancellationTokenSource();
        var start = host.Launcher.StartGameDetailedAsync(cancel.Token);
        for (var i = 0; i < 600 && !host.Events().Contains("START shared"); i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
        }

        for (var i = 0; hasSeasonSixData && i < 600 && !host.Events().Contains("START s9"); i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
        }

        await Task.Delay(2500).ConfigureAwait(false);
        await cancel.CancelAsync().ConfigureAwait(false);
        try
        {
            await start.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), Has.None.StartsWith("MOVE"));
            Assert.That(host.Events().Contains("START s9"), Is.EqualTo(hasSeasonSixData), "without data to move, the games wait for the installer");
        });
        await host.StopAsync().ConfigureAwait(false);

        // The old version doesn't know the mode, and leaves it out when it writes the settings.
        void UseVersion(bool isOld)
        {
            host.Options.MovesWorldData = !isOld;
            host.Launcher.IsUpdateConfirmedForTests = () => true;
            host.ClearEvents();
        }

        UseVersion(isOld: true);
        var settings = host.Settings();
        settings.StandaloneSharedHostMode = false;
        HostSettingsStore.Save(host.SettingsPath, settings);
        host.Options.StandaloneSharedHostMode = false;
        await host.StartAsync().ConfigureAwait(false);
        Assert.That(host.Events(), Is.EqualTo(new[] { "START s9" }));
        await host.StopAsync().ConfigureAwait(false);

        UseVersion(isOld: false);
        await host.StartAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), Is.EqualTo(hasSeasonSixData ? new[] { "START shared", "START s9" } : ["START shared", "MOVE s6 1", "START s9"]));
            Assert.That(host.Settings().StandaloneSharedHostMode, Is.True);
        });
    }

    /// <summary>A start which the host stops before the move isn't a try.</summary>
    [Test]
    public async Task AStoppedStartIsNoTryAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: true).ConfigureAwait(false);
        host.Launcher.IsUpdateConfirmedForTests = () => false;
        using var cancel = new CancellationTokenSource();
        var start = host.Launcher.StartGameDetailedAsync(cancel.Token);
        for (var i = 0; i < 600 && !host.Events().Contains("START shared"); i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
        }

        await cancel.CancelAsync().ConfigureAwait(false);
        try
        {
            await start.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        var state = WorldDataMoveState.Read(host.SaveDir);
        Assert.Multiple(() =>
        {
            Assert.That(host.Events(), Has.None.StartsWith("MOVE"));
            Assert.That(state?.State, Is.EqualTo(WorldDataMoveState.Pending));
            Assert.That(state?.Tries, Is.Zero);
        });
    }

    /// <summary>
    /// The power went off between the two renames of a snapshot restore: the launcher creates no empty database in place of the
    /// data, and Season 6.3 neither moves nor starts until the server has put it back.
    /// </summary>
    [Test]
    public async Task ADatabaseWhichWaitsInACopyIsntCreatedAgainAsync()
    {
        await using var host = await Host.CreateAsync(seasonSix: false).ConfigureAwait(false);
        await host.StartAsync().ConfigureAwait(false);
        var copy = $"{HNMO.Persistence.EntityFramework.SnapshotCopyNames.GetPrefix("hnmo")}_old_{Guid.NewGuid():N}";
        await host.ExecAsync($"ALTER DATABASE hnmo RENAME TO {copy};").ConfigureAwait(false);
        await host.Launcher.EnsureSeasonDatabaseExistsForTestAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None).ConfigureAwait(false);
        var settings = host.Settings();
        settings.SeasonSixEnabled = true;
        HostSettingsStore.Save(host.SettingsPath, settings);
        host.ClearEvents();

        var (started, error) = await host.Launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonSix, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(started, Is.False);
            Assert.That(error, Does.Contain("couldn't read which of its databases is the right one"));
            Assert.That(host.Events(), Is.Empty, "neither moved nor started");
        });

        // This fails when an empty database took the name.
        await host.ExecAsync($"ALTER DATABASE {copy} RENAME TO hnmo;").ConfigureAwait(false);
    }

    /// <summary>
    /// The installer of the old version waits for the admin port of a season which ran there. Without a world of Season 6.3
    /// that season waits for the installer's confirmation, so the Shared Host answers for it until then.
    /// </summary>
    /// <param name="seasonNine">Whether Season 9 is on.</param>
    /// <param name="classic">Whether Classic is on.</param>
    /// <param name="hasSeasonSixData">Whether there's an old world of Season 6.3, which is off.</param>
    /// <param name="portOffset">The offset of the admin port which the installer waits for.</param>
    [TestCase(true, false, true, 1)]
    [TestCase(true, false, false, 1)]
    [TestCase(false, true, true, 3)]
    [TestCase(false, true, false, 3)]
    [TestCase(true, true, false, 1)]
    [TestCase(true, true, false, 5)]
    public async Task TheInstallerSeesAnUpdateWithoutSeasonSixAsync(bool seasonNine, bool classic, bool hasSeasonSixData, int portOffset)
    {
        InstallerAdminPort.ResetForTest();
        await using var host = await Host.CreateAsync(seasonSix: false, newInstall: !hasSeasonSixData, seasonNine, classic).ConfigureAwait(false);
        InstallerAdminPort.ResetForTest(); // A save of the old mode was started above; the update starts a new launcher.
        var root = Path.GetFullPath(Path.Combine(host.SaveDir, ".."));
        await File.WriteAllTextAsync(Path.Combine(root, "version.json"), "{\"version\":\"9.9.9\"}").ConfigureAwait(false);
        var admin = new Uri(host.Options.AdminUrl).Port;
        var folder = Directory.CreateDirectory(Path.Combine(host.SaveDir, "updates", "9.9.9")).FullName;
        var plan = new UpdatePlan(root, "9.9.8", "9.9.9", Path.Combine(folder, "files"), Path.Combine(folder, "backup"), [], [], null, host.Options.WebPort, admin + portOffset);
        await File.WriteAllTextAsync(Path.Combine(folder, "plan.json"), System.Text.Json.JsonSerializer.Serialize(plan)).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(folder, UpdateApplier.JournalFileName), string.Empty).ConfigureAwait(false);
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        using var runner = UpdateApplier.HoldRunnerLock(Directory.CreateDirectory(Path.Combine(host.SaveDir, "updates", UpdateApplier.RunnerFolderName)).FullName);
        Assert.That(UpdateApplier.FindStartedByInstaller(root), Is.EqualTo(folder));

        using var web = new System.Net.HttpListener();
        web.Prefixes.Add($"http://127.0.0.1:{host.Options.WebPort}/");
        web.Start();
        _ = Task.Run(async () =>
        {
            while (web.IsListening)
            {
                var context = await web.GetContextAsync().ConfigureAwait(false);
                context.Response.StatusCode = 200;
                context.Response.Close();
            }
        });

        string[] games = [.. new[] { seasonNine ? "START s9" : null, classic ? "START classic" : null }.OfType<string>()];
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var confirming = UpdateApplier.ConfirmWhenHealthyAsync(root, host.Options.WebPort, () => new Uri(host.Launcher.PrimaryAdminUrl).Port, stop.Token, host.Launcher.AdminPortsOfSeasonsWhichShouldRun);
        var start = host.Launcher.StartGameDetailedAsync(stop.Token);
        try
        {
            var seen = false;
            for (var i = 0; i < 90 && !seen; i++)
            {
                await Task.Delay(1000).ConfigureAwait(false);
                seen = await UpdateApplier.IsHealthyAsync(plan.WebPort, plan.AdminPort, null, null).ConfigureAwait(false);
            }

            Assert.That(seen, Is.True, string.Join(", ", host.Events()));
            if (!hasSeasonSixData)
            {
                Assert.That(host.Events(), Is.EqualTo(new[] { "START shared" }), "until the installer has confirmed it, the update can be taken back");
            }

            // What the installer does now.
            UpdateApplier.Confirm(plan);
            var (ok, error) = await start.WaitAsync(TimeSpan.FromMinutes(2)).ConfigureAwait(false);
            Assert.That(ok, Is.True, error);
            Assert.That(host.Events().Where(e => e.StartsWith("START ", StringComparison.Ordinal) && e != "START shared"), Is.EquivalentTo(games), "each season has got its port");
            Assert.That(host.Events().Contains("MOVE s6 1"), Is.EqualTo(!hasSeasonSixData));
            await confirming.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            web.Stop();
            await Task.WhenAny(Task.WhenAll(start, confirming), Task.Delay(TimeSpan.FromSeconds(30))).ConfigureAwait(false);
            InstallerAdminPort.ResetForTest();
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly TimeSpan _webReadyTimeout = GameLauncher.WebReadyTimeout;
        private readonly string _bin;
        private readonly string _folder;

        private Host(string bin, string folder, LauncherOptions options)
        {
            this._bin = bin;
            this._folder = folder;
            this.Options = options;
            GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(3);
            var web = Directory.CreateDirectory(Path.Combine(folder, "web")).FullName;
            this.Launcher = new GameLauncher(options, web, new StubLifetime(), new Lifecycle.TimedLogger())
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
        }

        public GameLauncher Launcher { get; }

        public LauncherOptions Options { get; }

        public string SaveDir => Path.Combine(this._folder, "save");

        public string ServerDir => Path.Combine(this._folder, "server");

        public string SettingsPath => Path.Combine(this.SaveDir, HostSettingsStore.FileName);

        public static async Task<Host> CreateAsync(bool seasonSix, bool newInstall = false, bool seasonNine = true, bool classic = false)
        {
            var bin = Lifecycle.PostgresBin();
            var folder = Lifecycle.NewTempFolder("hnmo-move");
            var (connect, admin, database, web) = Lifecycle.ReservePortGroup();
            var save = Directory.CreateDirectory(Path.Combine(folder, "save")).FullName;
            var server = Directory.CreateDirectory(Path.Combine(folder, "server")).FullName;
            Lifecycle.CompileStubExe(server, "HNMO.Startup.exe", ServerSource);
            var psql = Path.Combine(bin, OperatingSystem.IsWindows() ? "psql.exe" : "psql");
            await File.WriteAllLinesAsync(Path.Combine(server, "stub-config.txt"), [connect.ToString(), psql, database.ToString()]).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(server, "moved.sql"), MovedSql).ConfigureAwait(false);
            var settings = Path.Combine(save, HostSettingsStore.FileName);
            HostSettingsStore.Save(settings, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = connect,
                AdminPort = admin,
                DatabasePort = database,
                SeasonSixEnabled = seasonSix,
                SeasonNineEnabled = seasonNine,
                ClassicEnabled = classic,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                PostgresPath = bin,
                ServerPath = server,
                SavePath = save,
                SettingsFilePath = settings,
                DatabasePort = database,
                DatabasePassword = Lifecycle.TestPassword,
                HostSetupToken = "move-test-token",
                WebPort = web,
                AdminUrl = $"http://127.0.0.1:{admin}",
                ConnectServerPort = connect,
                SeasonSixEnabled = seasonSix,
                SeasonNineEnabled = seasonNine,
                ClassicEnabled = classic,
                SeasonNineDataAvailable = true,
            };
            var host = new Host(bin, folder, options);

            if (newInstall)
            {
                options.MovesWorldData = true;
                return host;
            }

            // A save of the old mode: one start without the move, and then the world of Season 6.3.
            await host.StartAsync().ConfigureAwait(false);
            await Lifecycle.ExecSqlAsync(bin, database, "postgres", "SELECT 1;").ConfigureAwait(false);
            if (!seasonSix)
            {
                var list = await GameLauncher.DiscoverHnmoDatabasesAsync(psql, database, Lifecycle.TestPassword, CancellationToken.None).ConfigureAwait(false);
                if (!list.Contains("hnmo"))
                {
                    await Lifecycle.ExecSqlAsync(bin, database, "postgres", "CREATE DATABASE hnmo;").ConfigureAwait(false);
                }
            }

            await Lifecycle.ExecSqlAsync(bin, database, "hnmo", LegacyWorldSql).ConfigureAwait(false);
            await host.StopAsync().ConfigureAwait(false);
            host.ClearEvents();
            options.MovesWorldData = true;
            return host;
        }

        public string[] Events()
        {
            var path = Path.Combine(this.ServerDir, "events.log");
            return File.Exists(path) ? File.ReadAllLines(path) : [];
        }

        public void ClearEvents() => File.Delete(Path.Combine(this.ServerDir, "events.log"));

        public void WriteServerFile(string name, string text) => File.WriteAllText(Path.Combine(this.ServerDir, name), text);

        public HostSettings Settings()
        {
            var settings = HostSettingsStore.TryLoad(this.SettingsPath);
            Assert.That(settings, Is.Not.Null);
            return settings!;
        }

        public Task ExecAsync(string sql, string database = "postgres") => Lifecycle.ExecSqlAsync(this._bin, this.Options.DatabasePort, database, sql);

        // It runs until its last session ends, but takes no new one.
        public void EndDatabase()
        {
            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(this._bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl")) { UseShellExecute = false };
            foreach (var argument in new[] { "stop", "-D", Path.Combine(this.SaveDir, "database"), "-m", "smart", "-W" })
            {
                start.ArgumentList.Add(argument);
            }

            using var process = System.Diagnostics.Process.Start(start)!;
            process.WaitForExit();
            Assert.That(process.ExitCode, Is.Zero);
        }

        public async Task StartAsync()
        {
            var (ok, error) = await this.Launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(ok, Is.True, error);
        }

        public async Task StopAsync()
        {
            var (ok, error) = await this.Launcher.StopGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(ok, Is.True, error);
        }

        public int? PlayersMovingData()
        {
            var answer = System.Text.Json.JsonSerializer.SerializeToElement(ControlEndpoints.BuildSeasonsPayload(this.Options, this.Launcher, null)).GetProperty("movingData");
            return answer.ValueKind == System.Text.Json.JsonValueKind.Null ? null : answer.GetInt32();
        }

        public async Task<BackupInfo> BackUpAsync(DateTimeOffset time)
        {
            var dump = Path.Combine(this.SaveDir, "backup-db.sql.tmp");
            await ControlEndpoints.RunPgDumpAsync(Path.Combine(this._bin, OperatingSystem.IsWindows() ? "pg_dump.exe" : "pg_dump"), this.Options.DatabasePort, Lifecycle.TestPassword, dump, CancellationToken.None).ConfigureAwait(false);
            var backup = ControlOperations.CreateBackupZip(this.SaveDir, dump, utcNow: time);
            File.Delete(dump);
            return backup;
        }

        public async Task RestoreAsync(BackupInfo backup)
        {
            var outcome = await this.Launcher.ExecuteBackupRestoreAsync(this.SaveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(outcome.Ok, Is.True, outcome.Error);
        }

        public async ValueTask DisposeAsync()
        {
            GameLauncher.WebReadyTimeout = this._webReadyTimeout;
            try
            {
                await this.Launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
            {
                Debug.WriteLine(ex);
            }

            Lifecycle.KillPidFilesBestEffort(this.SaveDir);
            Lifecycle.StopPostgresBestEffort(this._bin, Path.Combine(this.SaveDir, "database"));
            Lifecycle.DeleteTempFolder(this._folder);
        }
    }
}
