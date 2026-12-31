// <copyright file="BrokenPacketsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipelines;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nito.AsyncEx;

/// <summary>
/// Players of a real world send broken packets to every handler: wrong lengths and unknown values, next to an NPC, in a
/// trade, and one right after the other.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BrokenPacketsTest
{
    private const int PacketsPerSession = 150;

    /// <summary>Names and values of the commands with JSON.</summary>
    private static readonly string[] Words =
    [
        "accept", "account-required", "action", "actor", "addon-provider", "amount", "applicants", "arena", "attack", "bots", "busy",
        "cancel", "card-minimum", "category", "checkout", "checkout-closed", "cmd", "combine", "confirmHighValue", "domain",
        "downloadBase", "error", "events", "exec", "feature-disabled", "files", "finish", "folder", "folder-capacity", "follow", "halt",
        "id", "info", "join", "kid", "kind", "leader", "lifetime-plan", "limit", "list", "machine", "machine-mismatch", "manifestVersion",
        "match", "maxLevel", "method-disabled", "minLevel", "name", "nearby", "no-trial", "notes", "npc", "offline", "other-folder",
        "other-machine", "password", "path", "payload", "payos", "pickup", "ping", "post", "proof-key-mismatch", "q", "reject", "remove",
        "repair", "retryAfterSeconds", "rev", "say", "schemaVersion", "sections", "setup-required", "since", "size", "skill", "slot",
        "slots", "spawn", "spot", "start", "state", "stop", "stripe", "talk", "target", "text", "throw", "title", "token", "trial-used",
        "used", "walk", "warp",
    ];

    /// <summary>No packet raises an exception, takes long, or makes money or items out of nothing.</summary>
    [Test]
    public async Task NoPacketRaisesAnExceptionAsync()
    {
        var duration = TimeSpan.FromSeconds(int.TryParse(Environment.GetEnvironmentVariable("HNMO_FUZZ_SECONDS"), out var s) ? s : 5);
        var only = Environment.GetEnvironmentVariable("HNMO_FUZZ_ONLY");
        var seed = int.TryParse(Environment.GetEnvironmentVariable("HNMO_FUZZ_SEED"), out var given) ? given : 1;
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var configuration = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var log = new ErrorLog();
        var maps = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var manager = new PlugInManager([.. configuration.PlugInConfigurations], new NullLoggerFactory(), null, new ByDataSourceReferenceHandler(new GameConfigurationCopySource(configuration, provider)));
        await using var context = new GameServerContext(
            new GameServerDefinition { GameConfiguration = configuration, ServerConfiguration = new GameServerConfiguration() },
            Moq.Mock.Of<IGuildServer>(),
            Moq.Mock.Of<IEventPublisher>(),
            Moq.Mock.Of<ILoginServer>(),
            Moq.Mock.Of<IFriendServer>(),
            provider,
            maps,
            log,
            manager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        maps.PlugInManager = context.PlugInManager;
        maps.PathFinderPool = context.PathFinderPool;

        var targets = typeof(IPacketHandlerPlugInBase).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false }
                           && typeof(IPacketHandlerPlugInBase).IsAssignableFrom(type) && !typeof(GroupPacketHandlerPlugIn).IsAssignableFrom(type)
                           && !type.Name.Contains("LogOut", StringComparison.OrdinalIgnoreCase)
                           && (only is null || type.Name.Contains(only, StringComparison.OrdinalIgnoreCase)))
            .Select(type => (type.Name, Group: type.GetCustomAttribute<BelongsToGroupAttribute>()?.GroupKey, ((IPacketHandlerPlugInBase)Activator.CreateInstance(type, true)!).Key))
            .ToList();
        var counts = new ConcurrentDictionary<string, int>();
        var faults = new ConcurrentDictionary<string, string>();
        var sessions = 0;
        using var end = new CancellationTokenSource(duration);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(worker => Task.Run(async () =>
        {
            var random = new Random(seed + worker);
            while (!end.IsCancellationRequested)
            {
                Interlocked.Increment(ref sessions);
                await this.PlayAsync(context, log, $"test{worker * 3 + random.Next(0, 3)}", targets, random, counts, faults, end.Token).ConfigureAwait(false);
            }
        }))).ConfigureAwait(false);

        TestContext.Out.WriteLine($"FUZZ {counts.Values.Sum()} packets to {counts.Count} of {targets.Select(t => t.Name).Distinct().Count()} handlers in {sessions} sessions, {log.Errors.Count} kinds of errors in the log");
        foreach (var (key, (count, example)) in log.Errors.OrderByDescending(e => e.Value.Count))
        {
            TestContext.Out.WriteLine($"ERROR x{count} {key} || {example}");
        }

        foreach (var (key, example) in faults)
        {
            TestContext.Out.WriteLine($"FAULT {key} || {example}");
        }

        Assert.That(log.Errors.Keys.Concat(faults.Keys), Is.Empty);
    }

    private static byte[] CreatePacket((string Name, byte? Group, byte Key) target, Random random, Player player, IReadOnlyList<ushort> ids)
    {
        var isLong = random.Next(6) == 0;
        var header = isLong ? 4 : 3;
        var json = target.Name.StartsWith("Hnmo", StringComparison.Ordinal) && random.Next(2) == 0 ? System.Text.Encoding.UTF8.GetBytes(CreateJson(random, 0)) : [];
        isLong |= json.Length > 230;
        header = isLong ? 4 : 3;
        var prefix = random.Next(0, 3);
        var payload = json.Length > 0 ? json.Length + prefix : random.Next(8) switch
        {
            0 => 0,
            1 => random.Next(100, isLong ? 1500 : 240),
            _ => random.Next(0, 40),
        };
        var packet = new byte[header + (target.Group is null ? 0 : 1) + payload];
        var style = random.Next(6);
        for (var i = 0; i < packet.Length; i++)
        {
            packet[i] = style switch
            {
                0 => 0,
                1 => 0xFF,
                2 => (byte)random.Next(0, 5),
                3 => (byte)random.Next(0, 80),
                4 => random.Next(2) == 0 ? (byte)0 : (byte)random.Next(256),
                _ => (byte)random.Next(256),
            };
        }

        var start = header + (target.Group is null ? 0 : 1);
        json.CopyTo(packet, packet.Length - json.Length);
        if (json.Length == 0 && ids.Count > 0 && packet.Length >= start + 2 && random.Next(3) == 0)
        {
            var id = random.Next(4) == 0 ? player.Id : ids[random.Next(ids.Count)];
            var at = start + (random.Next(3) == 0 && packet.Length >= start + 4 ? 2 : 0);
            (packet[at], packet[at + 1]) = random.Next(2) == 0 ? ((byte)(id >> 8), (byte)id) : ((byte)id, (byte)(id >> 8));
        }

        packet[0] = (byte)(isLong ? 0xC4 : 0xC3);
        if (isLong)
        {
            (packet[1], packet[2], packet[3]) = ((byte)(packet.Length >> 8), (byte)packet.Length, target.Group ?? target.Key);
        }
        else
        {
            (packet[1], packet[2]) = ((byte)packet.Length, target.Group ?? target.Key);
        }

        if (target.Group is not null)
        {
            packet[header] = target.Key;
        }

        return packet;
    }

    private static string CreateJson(Random random, int depth)
    {
        string Value() => random.Next(depth > 2 ? 8 : 10) switch
        {
            0 => "null",
            1 => "true",
            2 => random.NextInt64(long.MinValue, long.MaxValue).ToString(),
            3 => "1e999",
            4 => random.Next(-3, 300).ToString(),
            5 => "\"\"",
            6 => $"\"{Words[random.Next(Words.Length)]}\"",
            7 => "\"\\ud800" + new string('x', random.Next(0, 300)) + "\"",
            8 => $"[{CreateJson(random, depth + 1)},null]",
            _ => CreateJson(random, depth + 1),
        };

        return random.Next(12) == 0 ? Value() : "{" + string.Join(',', Enumerable.Range(0, random.Next(0, 7)).Select(_ => $"\"{Words[random.Next(Words.Length)]}\":{Value()}")) + "}";
    }

    private async Task PlayAsync(GameServerContext context, ErrorLog log, string login, List<(string Name, byte? Group, byte Key)> targets, Random random, ConcurrentDictionary<string, int> counts, ConcurrentDictionary<string, string> faults, CancellationToken end)
    {
        using var connection = new FakeConnection();
        var player = new RemotePlayer(context, connection, new ClientVersion(106, 3, ClientLanguage.English));
        try
        {
            player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false) ?? throw new InvalidOperationException("test setup: " + login);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await context.AddPlayerAsync(player).ConfigureAwait(false);
            await player.SetSelectedCharacterAsync(player.Account.Characters.ElementAt(random.Next(player.Account.Characters.Count))).ConfigureAwait(false);
            if (player.CurrentMap is null)
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }

            player.TryAddMoney(random.Next(0, 5_000_000));
            for (var i = 0; i < PacketsPerSession && !end.IsCancellationRequested && player.PlayerState.CurrentState != PlayerState.Finished && player.PlayerState.CurrentState != PlayerState.Disconnected; i++)
            {
                if (player.CurrentMap is null)
                {
                    await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                }

                var ids = player.CurrentMap is { } around ? around.GetNpcsInRange(player.Position, 12).Cast<GameLogic.IIdentifiable>().Concat(around.GetAttackablesInRange(player.Position, 12)).Select(o => o.Id).ToList() : [];
                if (i % 12 == 0 && player.CurrentMap is { } map && player.IsAlive)
                {
                    var spawns = map.Definition.MonsterSpawns.Where(m => m.MonsterDefinition is { ObjectKind: NpcObjectKind.PassiveNpc, IsActive: true }).ToList();
                    if (spawns.Count > 0)
                    {
                        var spawn = spawns[random.Next(spawns.Count)];
                        await player.MoveAsync(new Pathfinding.Point(spawn.X1, spawn.Y1)).ConfigureAwait(false);
                        if (map.GetNpcsInRange(player.Position, 3).FirstOrDefault() is { } npc)
                        {
                            await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
                        }
                    }
                }

                var target = targets[random.Next(targets.Count)];
                var packet = CreatePacket(target, random, player, ids);
                counts.AddOrUpdate(target.Name, 1, (_, count) => count + 1);
                var before = player.PlayerState.CurrentState;
                log.Current.Value = $"{target.Name} {Convert.ToHexString(packet.AsSpan(0, Math.Min(packet.Length, 48)))} ({packet.Length} bytes, state {before})";
                var start = Stopwatch.GetTimestamp();
                await connection.ReceiveAsync(packet).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
                if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(1.5))
                {
                    faults.TryAdd($"SLOW {target.Name}", $"{Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms: {log.Current.Value}");
                }

                if (player.Money < 0)
                {
                    faults.TryAdd($"MONEY {target.Name}", log.Current.Value);
                }

                if (new[] { player.SelectedCharacter?.Inventory, player.Account?.Vault }.SelectMany(storage => storage?.Items.GroupBy(item => item.ItemSlot) ?? []).FirstOrDefault(g => g.Count() > 1) is { } twice)
                {
                    faults.TryAdd($"TWO ITEMS IN ONE PLACE {target.Name}", $"slot {twice.Key}: {string.Join(", ", twice)} {log.Current.Value}");
                    break;
                }
            }
        }
        catch (TimeoutException)
        {
            faults.TryAdd($"HANGS {log.Current.Value?.Split(' ')[0]}", log.Current.Value ?? string.Empty);
        }
        finally
        {
            log.Current.Value = "end of the session after " + log.Current.Value;
            await player.DisconnectAsync().ConfigureAwait(false);
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class FakeConnection : IConnection
    {
        public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived;

        public event AsyncEventHandler? Disconnected;

        public Guid Id { get; } = Guid.NewGuid();

        public bool Connected { get; private set; } = true;

        public System.Net.EndPoint? EndPoint => null;

        public System.Net.EndPoint? LocalEndPoint => null;

        public PipeWriter Output { get; } = PipeWriter.Create(Stream.Null);

        public AsyncLock OutputLock { get; } = new();

        public Task BeginReceiveAsync() => Task.CompletedTask;

        public async Task ReceiveAsync(byte[] packet)
        {
            if (this.PacketReceived is { } received)
            {
                await received(new ReadOnlySequence<byte>(packet)).ConfigureAwait(false);
            }
        }

        public async ValueTask DisconnectAsync()
        {
            if (this.Connected)
            {
                this.Connected = false;
                if (this.Disconnected is { } disconnected)
                {
                    await disconnected().ConfigureAwait(false);
                }
            }
        }

        public void AddCaptureSink(IPacketCaptureSink sink)
        {
        }

        public void RemoveCaptureSink(IPacketCaptureSink sink)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class ErrorLog : ILoggerFactory, ILogger
    {
        public AsyncLocal<string?> Current { get; } = new();

        public ConcurrentDictionary<string, (int Count, string Example)> Errors { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is null)
            {
                return;
            }

            while (exception is AggregateException { InnerException: { } inner })
            {
                exception = inner;
            }

            var frames = exception?.StackTrace?.Split('\n').Select(line => line.Trim()).Where(line => line.Contains("HNMO", StringComparison.Ordinal)).Take(3).Select(line => line[(line.LastIndexOf("/src/", StringComparison.Ordinal) is var i && i > 0 ? i + 5 : 0)..]);
            var message = System.Text.RegularExpressions.Regex.Replace(exception!.Message, "[0-9]+", "#");
            var key = $"{exception.GetType().Name}: {message[..Math.Min(message.Length, 90)]} [{string.Join(" < ", frames ?? [])}]";
            this.Errors.AddOrUpdate(key[..Math.Min(key.Length, 520)], (1, this.Current.Value ?? "-"), (_, old) => (old.Count + 1, old.Example));
        }
    }
}
