// <copyright file="ServerContainerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Threading;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for <see cref="ServerContainerBase"/>.</summary>
[TestFixture]
internal sealed class ServerContainerTests
{
    /// <summary>A second restart is refused at once, and the first one goes on (CNT-01).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondRestartAsync()
    {
        using var container = new Container();
        await container.StartAsync(default).ConfigureAwait(false);
        container.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = container.RestartAllAsync(true, default);
        Assert.That(() => container.RestartAllAsync(true, default), Throws.TypeOf<RestartInProgressException>());
        Assert.That(Cases.Expected("CNT-01").GetProperty("secondCallThrows").GetString(), Is.EqualTo(nameof(RestartInProgressException)));
        var stop = container.StopAsync(default);
        Assert.That((first.IsCompleted, stop.IsCompleted), Is.EqualTo((false, false)));
        container.Gate.SetResult();
        await first.ConfigureAwait(false);
        await stop.ConfigureAwait(false);
        Assert.That(container.Log, Is.EqualTo(new[] { "before", "start", "stop", "reload", "start", "servers", "stop" }));
    }

    /// <summary>The settings are only loaded again if they should be, and after an error another restart is possible.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartAfterErrorAsync()
    {
        using var container = new Container { Gate = new() };
        container.Gate.SetException(new InvalidOperationException("no"));
        Assert.That(() => container.RestartAllAsync(false, default), Throws.InvalidOperationException.With.Message.EqualTo("no"));
        container.Gate = null;
        container.Log.Clear();
        await container.RestartAllAsync(false, default).ConfigureAwait(false);
        Assert.That(container.Log, Is.EqualTo(new[] { "stop", "start", "servers" }));
    }

    private sealed class Container() : ServerContainerBase(NullLogger.Instance)
    {
        public List<string> Log { get; } = [];

        public TaskCompletionSource? Gate { get; set; }

        public override Task StartServersAsync(CancellationToken cancellationToken) => this.Note("servers");

        protected override Task BeforeStartAsync(CancellationToken cancellationToken) => this.Note("before");

        protected override Task StartInnerAsync(CancellationToken cancellationToken) => this.Note("start");

        protected override Task StopInnerAsync(CancellationToken cancellationToken)
        {
            this.Log.Add("stop");
            return this.Gate?.Task ?? Task.CompletedTask;
        }

        protected override Task ReloadAsync(CancellationToken cancellationToken) => this.Note("reload");

        private Task Note(string text)
        {
            this.Log.Add(text);
            return Task.CompletedTask;
        }
    }
}
