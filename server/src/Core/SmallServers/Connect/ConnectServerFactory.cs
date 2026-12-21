// <copyright file="ConnectServerFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Creates <see cref="ConnectServer"/> instances from <see cref="IConnectServerSettings"/>.
/// </summary>
public class ConnectServerFactory
{
    private readonly ILoggerFactory _loggerFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectServerFactory"/> class.
    /// </summary>
    /// <param name="loggerFactory">The logger factory injected into created servers.</param>
    public ConnectServerFactory(ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        this._loggerFactory = loggerFactory;
    }

    /// <summary>
    /// Creates a new <see cref="ConnectServer"/> instance using the supplied settings and logger factory.
    /// </summary>
    /// <param name="settings">The connect-server settings.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <returns>The created <see cref="ConnectServer"/>.</returns>
    public static ConnectServer CreateConnectServer(IConnectServerSettings settings, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        var version = new ClientVersion(settings.Client.Season, settings.Client.Episode, ClientLanguage.Invariant);
        return new ConnectServer(settings, version, loggerFactory);
    }

    /// <summary>
    /// Creates a new <see cref="ConnectServer"/> instance using the supplied settings.
    /// </summary>
    /// <param name="settings">The connect-server settings.</param>
    /// <returns>The created <see cref="ConnectServer"/>.</returns>
    public ConnectServer CreateConnectServer(IConnectServerSettings settings) =>
        CreateConnectServer(settings, this._loggerFactory);
}
