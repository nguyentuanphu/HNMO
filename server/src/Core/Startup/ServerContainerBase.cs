// <copyright file="ServerContainerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>Makes the servers of one kind, and starts and ends them with the program.</summary>
/// <param name="logger">The logger.</param>
public abstract class ServerContainerBase(ILogger logger) : IHostedService, IDisposable
{
    private readonly SemaphoreSlim _restart = new(1, 1);

    /// <summary>Gets the logger.</summary>
    protected ILogger Logger { get; } = logger;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await this.BeforeStartAsync(cancellationToken).ConfigureAwait(false);
        await this.StartInnerAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ends the servers. A restart which is running ends before.</summary>
    /// <param name="cancellationToken">Ends the waiting.</param>
    /// <returns>The task.</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await this._restart.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.StopInnerAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._restart.Release();
        }
    }

    /// <summary>Starts the servers which don't start with the program by themselves.</summary>
    /// <param name="cancellationToken">Ends the start.</param>
    /// <returns>The task.</returns>
    public virtual Task StartServersAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Ends all servers, makes them again and starts them.</summary>
    /// <param name="reloadConfiguration">Whether the settings are loaded again.</param>
    /// <param name="cancellationToken">Ends the restart.</param>
    /// <returns>The task.</returns>
    /// <exception cref="RestartInProgressException">Another restart is running.</exception>
    public async Task RestartAllAsync(bool reloadConfiguration, CancellationToken cancellationToken)
    {
        if (!await this._restart.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new RestartInProgressException();
        }

        try
        {
            await this.StopInnerAsync(cancellationToken).ConfigureAwait(false);
            if (reloadConfiguration)
            {
                await this.ReloadAsync(cancellationToken).ConfigureAwait(false);
            }

            await this.StartInnerAsync(cancellationToken).ConfigureAwait(false);
            await this.StartServersAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._restart.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Frees what this object holds.</summary>
    /// <param name="disposing">Whether it's called by <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._restart.Dispose();
        }
    }

    /// <summary>Called once, before the servers are made for the first time.</summary>
    /// <param name="cancellationToken">Ends the start.</param>
    /// <returns>The task.</returns>
    protected virtual Task BeforeStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Makes the servers.</summary>
    /// <param name="cancellationToken">Ends the start.</param>
    /// <returns>The task.</returns>
    protected abstract Task StartInnerAsync(CancellationToken cancellationToken);

    /// <summary>Ends and forgets the servers.</summary>
    /// <param name="cancellationToken">Ends the stop.</param>
    /// <returns>The task.</returns>
    protected abstract Task StopInnerAsync(CancellationToken cancellationToken);

    /// <summary>Forgets the settings, so that they are loaded again.</summary>
    /// <param name="cancellationToken">Ends the loading.</param>
    /// <returns>The task.</returns>
    protected virtual Task ReloadAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Ends a server. An error is only logged, so that the other servers end, too.</summary>
    /// <param name="server">The server.</param>
    /// <returns>The task.</returns>
    protected async Task ShutdownAsync(IManageableServer server)
    {
        try
        {
            await server.ShutdownAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The other servers have to end, too.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "The server {Server} couldn't be ended.", server.Description);
        }
    }
}
