// <copyright file="AdvertisedAddressRefreshService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Network;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Runs the <see cref="AdvertisedAddressRefresher"/> of this server's address resolver while the host runs, with the
/// interval of <see cref="AdvertisedAddressRefresher.IntervalVariable"/> (default 5 minutes, 0 turns it off).
/// </summary>
internal sealed class AdvertisedAddressRefreshService : IHostedService, IDisposable
{
    private readonly IIpAddressResolver _resolver;
    private readonly ILoggerFactory _loggerFactory;
    private AdvertisedAddressRefresher? _refresher;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdvertisedAddressRefreshService"/> class.
    /// </summary>
    /// <param name="resolver">The address resolver of the servers.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public AdvertisedAddressRefreshService(IIpAddressResolver resolver, ILoggerFactory loggerFactory)
    {
        this._resolver = resolver;
        this._loggerFactory = loggerFactory;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (this._resolver is ConfigurableIpResolver { IsRefreshable: true } configurable)
        {
            var interval = AdvertisedAddressRefresher.ParseInterval(Environment.GetEnvironmentVariable(AdvertisedAddressRefresher.IntervalVariable));
            this._refresher = new AdvertisedAddressRefresher(configurable, interval, this._loggerFactory.CreateLogger<AdvertisedAddressRefresher>());
            this._refresher.Start();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        this.Dispose();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._refresher?.Dispose();
        this._refresher = null;
    }
}
