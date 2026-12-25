// <copyright file="RunningRealm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

/// <summary>A realm which runs in the process of the tests.</summary>
internal sealed class RunningRealm : IAsyncDisposable
{
    private readonly CancellationTokenSource _end = new();
    private readonly TaskCompletionSource<IServiceProvider> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private RunningRealm(string season, TestExtensions extensions, int portOffset, string? connectionSettings, TextReader? input, string? settingsFolder, string resolver, string[] args)
    {
        this.PortOffset = portOffset + new RealmProfile(season).PortOffset;
        this.Host = new(extensions)
        {
            GetVariable = x => x switch
            {
                "HNMO_SEASON" => season,
                "HNMO_PORT_OFFSET" => $"{portOffset}",
                "HNMO_TEST_ACCOUNTS" => "1",
                _ => null,
            },
            ConnectionSettingsPath = connectionSettings,
            Input = input,

            // There are no settings, so nothing is written into files.
            SettingsFolder = settingsFolder ?? TestContext.CurrentContext.WorkDirectory,
            Started = this._started.SetResult,
        };
        this.Completion = Task.Run(() => this.Host.RunAsync(resolver.Length == 0 ? args : [.. args, resolver], this._end.Token));
    }

    /// <summary>Gets the host.</summary>
    public RealmHost Host { get; }

    /// <summary>Gets the distance of the ports to the ones of the first realm.</summary>
    public int PortOffset { get; }

    /// <summary>Gets the exit code when the realm ends.</summary>
    public Task<int> Completion { get; }

    /// <summary>Gets the services of the realm.</summary>
    public IServiceProvider Services { get; private set; } = null!;

    /// <summary>Finds a distance at which the ports aren't used.</summary>
    /// <returns>The distance.</returns>
    /// <remarks>The ports are below the ones which the system gives to clients.</remarks>
    public static int FindPortOffset()
    {
        var used = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(x => x.Port).ToHashSet();
        while (true)
        {
            var offset = -34000 + (10 * Random.Shared.Next(700));
            var ports = new[] { 44405, 44406, 45901, 45902, 45903, 45980 }.SelectMany(x => new[] { x, x + 10000 }).SelectMany(x => new[] { x, x + 100, x + 200, x + 300 });
            if (!ports.Any(x => used.Contains(x + offset)))
            {
                return offset;
            }
        }
    }

    /// <summary>Starts a realm and waits until its servers run.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="extensions">The content.</param>
    /// <param name="portOffset">The value of HNMO_PORT_OFFSET.</param>
    /// <param name="connectionSettings">The file with the logins of the database.</param>
    /// <param name="input">The commands.</param>
    /// <param name="settingsFolder">The folder with the settings of the program. By default there are none.</param>
    /// <param name="resolver">The argument for the own address; empty without one.</param>
    /// <param name="args">The other arguments.</param>
    /// <returns>The realm.</returns>
    public static async Task<RunningRealm> StartAsync(string season, TestExtensions extensions, int portOffset, string? connectionSettings = null, TextReader? input = null, string? settingsFolder = null, string resolver = "-resolveIP:loopback", params string[] args)
    {
        var result = new RunningRealm(season, extensions, portOffset, connectionSettings, input, settingsFolder, resolver, args);
        await Task.WhenAny(result._started.Task, result.Completion).ConfigureAwait(false);
        if (!result._started.Task.IsCompleted)
        {
            Assert.Fail($"The realm ended with {await result.Completion.ConfigureAwait(false)}: {string.Join(Environment.NewLine, extensions.Problems)}");
        }

        result.Services = await result._started.Task.ConfigureAwait(false);
        return result;
    }

    /// <summary>Connects to a server and reads the first bytes it sends.</summary>
    /// <param name="port">The port at the first realm.</param>
    /// <param name="length">The number of bytes.</param>
    /// <returns>The bytes.</returns>
    public async Task<byte[]> ConnectAsync(int port, int length)
    {
        using var client = new TcpClient();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await client.ConnectAsync(IPAddress.Loopback, port + this.PortOffset, limit.Token).ConfigureAwait(false);
        var result = new byte[length];
        await client.GetStream().ReadExactlyAsync(result, limit.Token).ConfigureAwait(false);
        return result;
    }

    /// <summary>Ends the realm.</summary>
    /// <returns>The exit code.</returns>
    public async Task<int> EndAsync()
    {
        await this._end.CancelAsync().ConfigureAwait(false);
        return await this.Completion.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await this.EndAsync().ConfigureAwait(false);
        this._end.Dispose();
    }
}
