// <copyright file="InstallerAdminPort.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using Microsoft.AspNetCore.Hosting;

/// <summary>
/// Answers the installer of an update on the admin port it waits for, when the admin panel is on another one now.
/// The installer is the one of the old version. The one of 1.0.7 always waits for Season 6.3's admin port and goes back to
/// 1.0.7, with the save game from before, if nobody answers there. Since 1.0.8 Season 6.3 stays off on a host who only has
/// characters in Season 9 or Classic. This port exists only while the installer waits, only for this computer, and it
/// sends the installer on to the real admin panel, so an admin panel which doesn't work isn't hidden.
/// </summary>
internal sealed class InstallerAdminPort : IAsyncDisposable
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static InstallerAdminPort? _open;
    private static readonly HashSet<int> ReleasedPorts = [];

    private WebApplication? _app;
    private int _port;
    private int _adminPort;

    /// <summary>Gets a value indicating whether the port is open.</summary>
    public bool IsOpen => this._app is not null;

    /// <summary>
    /// Gives the port back to a season which starts on it now; it isn't opened again while this program runs. The season
    /// answers the installer itself then.
    /// </summary>
    /// <param name="port">The season's admin port.</param>
    /// <returns>The task.</returns>
    public static async Task ReleaseAsync(int port)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            ReleasedPorts.Add(port);
            if (_open is { } open && open._port == port)
            {
                await open.CloseAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Opens or closes the port.</summary>
    /// <param name="plannedPort">The port the installer waits for; 0 when no installer waits.</param>
    /// <param name="adminPort">The port of the admin panel.</param>
    /// <returns>What the update log should say when the port can't be opened; otherwise <c>null</c>.</returns>
    public async Task<string?> UpdateAsync(int plannedPort, int adminPort)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            this._adminPort = adminPort;
            var port = plannedPort == adminPort || ReleasedPorts.Contains(plannedPort) || plannedPort is < 1 or > 65535 ? 0 : plannedPort;
            if (port == this._port)
            {
                return null;
            }

            await this.CloseAsync().ConfigureAwait(false);
            return port == 0 ? null : await this.OpenAsync(port).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await this.CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Forgets the released ports (tests).</summary>
    internal static void ResetForTest() => ReleasedPorts.Clear();

    private async Task<string?> OpenAsync(int port)
    {

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        var app = builder.Build();

        // Only the installer's question ("/"): any other program must not take this for Season 6.3's admin panel.
        app.Run(context =>
        {
            if (HttpMethods.IsGet(context.Request.Method) && context.Request.Path == "/")
            {
                context.Response.Redirect($"http://127.0.0.1:{this._adminPort}/");
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            }

            return Task.CompletedTask;
        });
        try
        {
            await app.StartAsync().ConfigureAwait(false);
            this._app = app;
            this._port = port;
            _open = this;
            return null;
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException)
        {
            // Another program has it (if it answers, the installer is content), or the system keeps it.
            await app.DisposeAsync().ConfigureAwait(false);
            return $"The installer waits for port {port}, which another program holds or the system keeps ({ex.Message}).";
        }
    }

    private async Task CloseAsync()
    {
        var app = this._app;
        this._app = null;
        this._port = 0;
        if (app is not null)
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
