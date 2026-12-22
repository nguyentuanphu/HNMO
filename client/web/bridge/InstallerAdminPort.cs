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
    private WebApplication? _app;
    private int _port;
    private int _adminPort;

    /// <summary>Gets a value indicating whether the port is open.</summary>
    public bool IsOpen => this._app is not null;

    /// <summary>Opens or closes the port.</summary>
    /// <param name="plannedPort">The port the installer waits for; 0 when no installer waits.</param>
    /// <param name="adminPort">The port of the admin panel.</param>
    /// <returns>The task.</returns>
    public async Task UpdateAsync(int plannedPort, int adminPort)
    {
        this._adminPort = adminPort;
        var port = plannedPort == adminPort ? 0 : plannedPort;
        if (port == this._port)
        {
            return;
        }

        await this.DisposeAsync().ConfigureAwait(false);
        if (port is < 1 or > 65535)
        {
            return;
        }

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
        }
        catch (IOException)
        {
            // Another program answers there, for example Season 6.3's own admin panel.
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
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
