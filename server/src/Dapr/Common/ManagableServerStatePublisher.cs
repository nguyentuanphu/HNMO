// <copyright file="ManagableServerStatePublisher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Dapr.Common;

using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using global::Dapr.Client;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;
using Nito.AsyncEx.Synchronous;

/// <summary>
/// A state publisher for the <see cref="IManageableServer"/>s of this process,
/// which can be handled with a corresponding <see cref="ManagableServerRegistry"/>.
/// The server registration is deferred to <see cref="StartedAsync"/> which is called after the web application
/// has started (i.e. the HTTP API is already available), breaking the circular startup dependency with the Dapr sidecar.
/// </summary>
public sealed class ManagableServerStatePublisher : IHostedLifecycleService, IDisposable
{
    /// <summary>
    /// The topic name for the state updates.
    /// </summary>
    public const string TopicName = "ServerState";

    private readonly ILogger<ManagableServerStatePublisher> _logger;
    private readonly DaprClient _daprClient;
    private readonly IServiceProvider _serviceProvider;
    private readonly AsyncLock _lock = new();

    private IReadOnlyList<(IManageableServer Server, ServerStateData Data)>? _servers;

    private Task? _heartbeatTask;
    private CancellationTokenSource? _heartbeatCancellationTokenSource;

    /// <summary>
    /// Initializes a new instance of the <see cref="ManagableServerStatePublisher"/> class.
    /// </summary>
    /// <param name="daprClient">The dapr client.</param>
    /// <param name="serviceProvider">The service provider used to lazily resolve the <see cref="IManageableServer"/>s.</param>
    /// <param name="logger">The logger.</param>
    public ManagableServerStatePublisher(DaprClient daprClient, IServiceProvider serviceProvider, ILogger<ManagableServerStatePublisher> logger)
    {
        this._daprClient = daprClient;
        this._serviceProvider = serviceProvider;
        this._logger = logger;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.StopAsync(default).WaitAndUnwrapException();
    }

    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken)
    {
        this._heartbeatCancellationTokenSource = new CancellationTokenSource();

        async Task RunHeartbeatTaskAsync()
        {
            try
            {
                await this.HeartbeatLoopAsync(this._heartbeatCancellationTokenSource.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Error in heartbeat loop.");
            }
        }

        this._heartbeatTask = Task.Run(RunHeartbeatTaskAsync);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var cts = Interlocked.Exchange(ref this._heartbeatCancellationTokenSource, null);
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            cts.Dispose();
        }

        if (Interlocked.Exchange(ref this._heartbeatTask, null) is { } heartbeatTask)
        {
            try
            {
                await heartbeatTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Shutdown timeout expired while awaiting heartbeat cleanup.
            }
        }
    }

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task HeartbeatLoopAsync(CancellationToken cancellationToken)
    {
        await this.InitializeServerAsync(cancellationToken).ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested)
        {
            await this.PublishCurrentStateAsync(cancellationToken).ConfigureAwait(false);
            await Task.Delay(5000, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task InitializeServerAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && this._servers is null)
        {
            try
            {
                var servers = this._serviceProvider.GetManageableServers().ToList();
                foreach (var server in servers)
                {
                    server.PropertyChanged -= this.OnPropertyChanged; // Ensure single subscription in case of retry
                    server.PropertyChanged += this.OnPropertyChanged;
                }

                this._servers = servers.Select(server => (server, new ServerStateData(server))).ToList();
            }
            catch (Exception ex)
            {
                this._logger.LogWarning(ex, "Could not resolve IManageableServer yet, retrying...");
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task PublishCurrentStateAsync(CancellationToken cancellationToken = default)
    {
        if (this._servers is not { } servers)
        {
            return;
        }

        using var asyncLock = await this._lock.LockAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        if (asyncLock is null || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        foreach (var (server, data) in servers)
        {
            try
            {
                data.UpdateState(server);
                await this._daprClient.PublishEventAsync("pubsub", TopicName, data, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Error sending server status update of server {0}", server.Id);
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Exceptions are catched.")]
    private async void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        try
        {
            if (e.PropertyName == nameof(IManageableServer.ServerState))
            {
                await this.PublishCurrentStateAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error when publishing current state after property change");
        }
    }
}