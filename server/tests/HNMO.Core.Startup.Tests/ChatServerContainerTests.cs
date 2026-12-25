// <copyright file="ChatServerContainerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;

/// <summary>Tests for <see cref="ChatServerContainer"/>.</summary>
[TestFixture]
internal sealed class ChatServerContainerTests
{
    private readonly List<string> _log = [];
    private readonly FakeHostSettings _host = new();
    private InMemoryPersistenceContextProvider _storage = null!;
    private ServerList _servers = null!;
    private FakeServer<IChatServer> _chat = null!;
    private TestLogger<ChatServerContainer> _logger = null!;
    private ChatServerContainer _container = null!;

    /// <summary>Makes a program with a chat server.</summary>
    [SetUp]
    public void SetUp()
    {
        this._log.Clear();
        this._host.ShouldStartGameServers = true;
        (this._storage, this._servers, this._logger) = (new(), new(), new());
        this._chat = FakeServer<IChatServer>.Make(1, this._log);
        this._container = new(this._servers, this._chat.Server, x => this._log.Add($"settings {x.Description}"), this._storage, this._host, this._logger);
    }

    /// <summary>Ends it.</summary>
    [TearDown]
    public void TearDown() => this._container.Dispose();

    /// <summary>The chat server is there from the start on, but runs only if the realm does.</summary>
    /// <param name="shouldRun">Whether the realm runs.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartAsync([Values] bool shouldRun)
    {
        this._host.ShouldStartGameServers = shouldRun;
        await this.StoreAsync().ConfigureAwait(false);
        await this._container.StartAsync(default).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { "settings Chat" }));
        Assert.That(this._servers.Servers, Is.EqualTo(new[] { this._chat.Server }));
        this._log.Clear();
        await this._container.RestartAllAsync(true, default).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(shouldRun ? ["1: ShutdownAsync", "settings Chat", "1: StartAsync"] : new[] { "1: ShutdownAsync", "settings Chat" }));
        await this._container.StopAsync(default).ConfigureAwait(false);
        Assert.That(this._servers.Servers, Is.Empty);
        Assert.That(this._logger.Errors, Is.Empty);
    }

    /// <summary>Without settings, there's no chat server.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoSettingsAsync()
    {
        await this._container.StartAsync(default).ConfigureAwait(false);
        await this._container.StartServersAsync(default).ConfigureAwait(false);
        await this._container.StopAsync(default).ConfigureAwait(false);
        Assert.That(this._log, Is.Empty);
        Assert.That(this._servers.Servers, Is.Empty);
    }

    /// <summary>If it doesn't run after its start, that's logged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedStartAsync()
    {
        this._chat.Start = () => Task.CompletedTask;
        await this.StoreAsync().ConfigureAwait(false);
        await this._container.StartAsync(default).ConfigureAwait(false);
        await this._container.StartServersAsync(default).ConfigureAwait(false);
        Assert.That(this._logger.Errors, Has.Count.EqualTo(1));
    }

    private async Task StoreAsync()
    {
        using var context = this._storage.CreateNewContext();
        context.CreateNew<ChatServerDefinition>().Description = "Chat";
        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}
