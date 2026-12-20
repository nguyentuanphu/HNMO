// <copyright file="ServerContainerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Base class for a server container, which reacts on database recreations.
/// </summary>
public abstract class ServerContainerBase : IHostedService
{
    private readonly SetupService _setupService;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _restartGate = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerContainerBase"/> class.
    /// </summary>
    /// <param name="setupService">The setup service.</param>
    /// <param name="logger">The logger.</param>
    protected ServerContainerBase(SetupService setupService, ILogger logger)
    {
        this._setupService = setupService;
        this._logger = logger;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await this.StartInnerAsync(cancellationToken).ConfigureAwait(false);
        this._setupService.DatabaseInitializing += this.OnDatabaseInitializingAsync;
        this._setupService.DatabaseInitialized += this.OnDatabaseInitializedAsync;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await this.StopInnerAsync(cancellationToken).ConfigureAwait(false);
        this._setupService.DatabaseInitializing -= this.OnDatabaseInitializingAsync;
        this._setupService.DatabaseInitialized -= this.OnDatabaseInitializedAsync;
    }

    /// <summary>
    /// Restarts all servers of this container.
    /// </summary>
    /// <param name="onDatabaseInit">If set to <c>true</c>, this method is called during a database initialization.</param>
    public virtual ValueTask RestartAllAsync(bool onDatabaseInit)
        => this.RestartAllAsync(onDatabaseInit, default);

    /// <summary>
    /// Restarts all servers of this container while honoring <paramref name="cancellationToken"/>.
    /// </summary>
    /// <param name="onDatabaseInit">If set to <c>true</c>, this method is called during a database initialization.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public virtual async ValueTask RestartAllAsync(bool onDatabaseInit, CancellationToken cancellationToken)
    {
        if (!await this._restartGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new RestartInProgressException();
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await this.StopAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await this.BeforeStartAsync(onDatabaseInit, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await this.StartAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await this.StartListenersAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._restartGate.Release();
        }
    }

    /// <summary>
    /// Starts the hosted service.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task StartInnerAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Stops the hosted service.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task StopInnerAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Starts the listeners of the hosted service.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected abstract Task StartListenersAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Befores the start asynchronous.
    /// </summary>
    /// <param name="onDatabaseInit">If set to <c>true</c>, this method is called during a database initialization.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected virtual async ValueTask BeforeStartAsync(bool onDatabaseInit, CancellationToken cancellationToken)
    {
        // can be overwritten
    }

    private async ValueTask OnDatabaseInitializingAsync()
    {
        try
        {
            // The database is dropped and created again. We stop the servers before that happens,
            // so that they don't run into errors while they access the non-existing database.
            // They are started again when the initialization finished.
            await this.StopInnerAsync(default).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            this._logger.LogError(exception, "Unexpected error when stopping the servers for the database creation.");
        }
    }

    private async ValueTask OnDatabaseInitializedAsync()
    {
        try
        {
            await this.RestartAllAsync(true).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            this._logger.LogError(exception, "Unexpected error when handling database creation.");
        }
    }
}