// <copyright file="HostPartsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Security.Cryptography;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Tables;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>Tests for the small parts of the host.</summary>
[TestFixture]
internal class HostPartsTests
{
    private string _folder = null!;

    [SetUp]
    public void SetUp() => this._folder = Directory.CreateTempSubdirectory("hnmo").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(this._folder, true);

    [TestCase("s6", "logs/log.txt")]
    [TestCase("arena", "logs/log-arena.txt")]
    public void EachRealmHasItsLog(string season, string expected)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Serilog:WriteTo:0:Name"] = "Console",
            ["Serilog:WriteTo:1:Args:path"] = "logs/log.txt",
            ["Serilog:WriteTo:File:Args:path"] = "logs/log.txt",
            ["Serilog:WriteTo:2:Args:path"] = "logs/errors.txt",
            ["Other:Args:path"] = "logs/log.txt",
        });
        RealmLog.MovePaths(configuration, new(season));
        Assert.That(
            new[] { "Serilog:WriteTo:0:Name", "Serilog:WriteTo:1:Args:path", "Serilog:WriteTo:File:Args:path", "Serilog:WriteTo:2:Args:path", "Other:Args:path" }.Select(x => configuration[x]),
            Is.EqualTo(new[] { "Console", expected, expected, "logs/errors.txt", "logs/log.txt" }));
    }

    /// <summary>An argument can choose another version than the one of the realm. Then the data come from the folder of that version.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="key">The key of the version.</param>
    /// <param name="expected">The folder.</param>
    [TestCase("s6", "season6", "s6")]
    [TestCase("s6", "0.97d", "classic")]
    [TestCase("s9", "season6", "s9")]
    [TestCase("arena", "season6", "arena")]
    [TestCase("classic", "season6", "s6")]
    [TestCase("classic", "0.97d", "classic")]
    public async Task ChosenVersionHasItsContentAsync(string season, string key, string expected)
    {
        var configuration = new ConfigurationManager();
        var services = new ServiceCollection().AddLogging();
        services.AddRealm(new RealmProfile(season), [], new StartupOptions([], _ => null), configuration, new NamedContents());
        services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        await using var provider = services.BuildServiceProvider();
        var version = provider.GetRequiredService<IReadOnlyCollection<IDataInitializationPlugIn>>().Single(x => x.Key == key);
        var exception = Assert.ThrowsAsync<InvalidOperationException>(() => version.CreateInitialDataAsync(1, false));
        Assert.That(exception!.Message, Is.EqualTo($"The content of {expected}"));
    }

    [Test]
    public void SerialIsChecked()
    {
        byte[] serial = [1, 2, 3];
        var hash = Convert.ToHexStringLower(SHA256.HashData(serial));
        var content = new GameContentFolder(this._folder).GetContent("s6");
        Assert.Throws<StartupCancelledException>(() => content.GetClientSerial(hash));
        Directory.CreateDirectory(Path.Combine(this._folder, "clients"));
        var file = Path.Combine(this._folder, "clients", $"{hash}.bin");
        File.WriteAllBytes(file, serial);
        Assert.That(content.GetClientSerial(hash), Is.EqualTo(serial));
        File.WriteAllBytes(file, [1, 2, 4]);
        Assert.Throws<StartupCancelledException>(() => content.GetClientSerial(hash));
    }

    [Test]
    public void ContentIsMissing()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        var exception = Assert.ThrowsAsync<StartupCancelledException>(() => new GameContentFolder(this._folder).GetContent("s9").AddToAsync(context, configuration, false).AsTask());
        Assert.That(exception!.Message, Does.Contain(Path.Combine(this._folder, "s9")));
    }

    /// <summary>The files are read, and it's told which one is missing.</summary>
    [Test]
    public void TablesComeFromTheFolder()
    {
        var folder = Directory.CreateDirectory(Path.Combine(this._folder, "s6")).FullName;
        var content = new GameContentFolder(this._folder).GetContent("s6");
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        Assert.That(GetMistakes(), Does.Contain("GameConfiguration.json is missing").And.Contain("Skill.json is missing"));
        File.WriteAllText(Path.Combine(folder, "Skill.json"), "nonsense");
        Assert.That(GetMistakes(), Does.Contain("GameConfiguration.json is missing").And.Not.Contain("Skill.json is missing"));

        string GetMistakes() => Assert.CatchAsync(() => content.AddToAsync(context, configuration, false).AsTask())!.Message;
    }

    /// <summary>The newest settings are used. There is one line about the unknown plug-ins, but the ones with their own code are named.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnknownPlugInsAreCountedAsync()
    {
        var update = IncludedUpdates.All.First();
        var source = new Source();
        var loggers = new TestLoggers();
        var manager = new PlugInManager(null, loggers, new ServiceCollection().BuildServiceProvider(), null);
        manager.DiscoverAndRegisterPlugIns(typeof(WeatherUpdatePlugIn).Assembly);
        var loader = new PlugInLoader(manager, source, new Logger<PlugInLoader>(loggers));
        await loader.LoadAsync().ConfigureAwait(false);
        Assert.That((source.Discards, loggers.Lines), Is.EqualTo((1, Array.Empty<string>())));

        source.Owner.PlugInConfigurations.Add(new HNMO.Persistence.BasicModel.PlugInConfiguration { TypeId = typeof(WeatherUpdatePlugIn).GUID });
        source.Owner.PlugInConfigurations.Add(new HNMO.Persistence.BasicModel.PlugInConfiguration { TypeId = update, IsActive = true });
        await loader.LoadAsync().ConfigureAwait(false);
        Assert.That(manager.IsPlugInActive(typeof(WeatherUpdatePlugIn)), Is.False);
        Assert.That(source.Discards, Is.EqualTo(2));
        Assert.That(loggers.Lines, Is.EqualTo(new[]
        {
            "Information: 1 stored plug-ins aren't in this program: 1 updates which the data has already, 0 other active ones and 0 other inactive ones.",
            $"Debug: The stored plug-in {update} isn't in this program. Update: True, active: True.",
        }));

        // A single other one is worth a warning already.
        loggers.Lines.Clear();
        var others = Enumerable.Range(0, 3).Select(i => new HNMO.Persistence.BasicModel.PlugInConfiguration { TypeId = Guid.NewGuid(), IsActive = i > 0 }).ToList();
        source.Owner.PlugInConfigurations.Add(others[0]);
        await loader.LoadAsync().ConfigureAwait(false);
        Assert.That(loggers.Lines[0], Is.EqualTo("Warning: 2 stored plug-ins aren't in this program: 1 updates which the data has already, 0 other active ones and 1 other inactive ones."));

        loggers.Lines.Clear();
        others.Skip(1).ToList().ForEach(source.Owner.PlugInConfigurations.Add);
        source.Owner.PlugInConfigurations.Add(new HNMO.Persistence.BasicModel.PlugInConfiguration { TypeId = Guid.NewGuid(), CustomPlugInSource = "class A;" });
        source.Owner.PlugInConfigurations.Add(new HNMO.Persistence.BasicModel.PlugInConfiguration { TypeId = Guid.NewGuid(), ExternalAssemblyName = "A.dll" });
        await loader.LoadAsync().ConfigureAwait(false);
        Assert.That(loggers.Lines[0], Is.EqualTo("Warning: 4 stored plug-ins aren't in this program: 1 updates which the data has already, 2 other active ones and 1 other inactive ones."));
        Assert.That(loggers.Lines.Where(x => x.StartsWith("Warning", StringComparison.Ordinal)).Skip(1).Count(x => x.Contains("disabled in Core", StringComparison.Ordinal)), Is.EqualTo(2));
        Assert.That(others.Select(x => loggers.Lines.Count(y => y.Contains(x.TypeId.ToString(), StringComparison.Ordinal))), Is.All.EqualTo(1));
        Assert.That(IncludedUpdates.All, Has.Count.EqualTo(271));
    }

    [Test]
    public async Task ChangesArePassedOnWhileConnectedAsync()
    {
        var target = new Target();
        var publisher = new ConfigurationChangeSwitch();
        await TellAsync().ConfigureAwait(false);
        Assert.That(target.Calls, Is.Empty);
        publisher.Connect(target);
        await TellAsync().ConfigureAwait(false);
        Assert.That(target.Calls, Is.EqualTo(new[] { "added", "changed", "removed" }));
        publisher.Disconnect();
        await TellAsync().ConfigureAwait(false);
        Assert.That(target.Calls, Has.Count.EqualTo(3));

        async Task TellAsync()
        {
            await publisher.ConfigurationAddedAsync(typeof(int), Guid.Empty, 1).ConfigureAwait(false);
            await publisher.ConfigurationChangedAsync(typeof(int), Guid.Empty, 1).ConfigureAwait(false);
            await publisher.ConfigurationRemovedAsync(typeof(int), Guid.Empty).ConfigureAwait(false);
        }
    }

    /// <summary>The default host settings allow game servers without extra limits.</summary>
    [Test]
    public void DefaultHostSettings()
    {
        IServerHostSettings settings = new MinimalHostSettings();
        Assert.That(settings.ShouldStartGameServers, Is.True);
        Assert.That(settings.PortOffset, Is.Zero);
        Assert.That(settings.ConnectServerPort, Is.Null);
        Assert.That(settings.ConnectionIdleTimeout, Is.Null);
        Assert.That(settings.PlayerLimit, Is.Null);
        Assert.That(settings.PreAuthGate, Is.Not.Null);
    }

    private sealed class Source : IDataSource<GameConfiguration>
    {
        public GameConfiguration Owner { get; } = new HNMO.Persistence.BasicModel.GameConfiguration();

        public int Discards { get; private set; }

        public ValueTask<GameConfiguration> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default) => new(this.Owner);

        async ValueTask<object> IDataSource.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken) => await this.GetOwnerAsync(ownerId, cancellationToken).ConfigureAwait(false);

        public ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public bool IsSupporting(Type type) => false;

        public System.Collections.IEnumerable GetAll(Type type) => Array.Empty<object>();

        public IEnumerable<T> GetAll<T>() => [];

        public object? Get(Guid id) => null;

        public ValueTask DiscardChangesAsync(CancellationToken cancellationToken = default) => default;

        public ValueTask InvalidateAsync(CancellationToken cancellationToken = default) => default;

        public void Dispose()
        {
        }

        public ValueTask ForceDiscardChangesAsync(CancellationToken cancellationToken = default)
        {
            this.Discards++;
            return default;
        }
    }

    private sealed class TestLoggers : ILoggerFactory, ILogger
    {
        public List<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => this.Lines.Add($"{logLevel}: {formatter(state, exception)}");

        public void Dispose()
        {
        }
    }

    private sealed class Target : IConfigurationChangePublisher
    {
        public List<string> Calls { get; } = [];

        public Task ConfigurationChangedAsync(Type type, Guid id, object configuration) => this.AddAsync("changed");

        public Task ConfigurationAddedAsync(Type type, Guid id, object configuration) => this.AddAsync("added");

        public Task ConfigurationRemovedAsync(Type type, Guid id) => this.AddAsync("removed");

        private Task AddAsync(string call)
        {
            this.Calls.Add(call);
            return Task.CompletedTask;
        }
    }

    /// <summary>Contents which can't be read, but tell which one it is.</summary>
    private sealed class NamedContents : HostExtensions
    {
        public override IGameContent GetContent(string season, IConfiguration configuration)
        {
            return new TableGameContent(Read, Read);

            byte[] Read(string name) => throw new InvalidOperationException($"The content of {season}");
        }

        public override void AddPlugIns(PlugInManager plugInManager)
        {
        }
    }

    private sealed class MinimalHostSettings : IServerHostSettings;
}
