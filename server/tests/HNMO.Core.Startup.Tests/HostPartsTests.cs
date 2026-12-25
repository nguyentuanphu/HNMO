// <copyright file="HostPartsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Security.Cryptography;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Configuration;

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
}
