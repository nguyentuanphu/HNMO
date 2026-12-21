// <copyright file="FakeDiscordHttpServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;

/// <summary>
/// Recorded HTTP request captured by <see cref="FakeDiscordHttpServer"/>.
/// </summary>
/// <param name="Method">HTTP method.</param>
/// <param name="PathAndQuery">Request path and query string.</param>
/// <param name="ContentType">Request Content-Type header.</param>
/// <param name="Body">UTF-8 request body.</param>
public sealed record CapturedDiscordRequest(string Method, string PathAndQuery, string? ContentType, string Body);

/// <summary>
/// Configured response returned by <see cref="FakeDiscordHttpServer"/>.
/// </summary>
/// <param name="StatusCode">HTTP status code.</param>
/// <param name="Body">Response body string.</param>
/// <param name="ContentType">Response Content-Type header.</param>
/// <param name="Headers">Additional response headers.</param>
public sealed record FakeDiscordResponse(
    int StatusCode,
    string Body = "",
    string ContentType = "application/json",
    IReadOnlyDictionary<string, string>? Headers = null);

/// <summary>
/// Lightweight real loopback HTTP server standing in for Discord webhook endpoints during contract tests.
/// Production <see cref="DiscordWebhookValidator"/> checks still run unmodified via <see cref="CreateClient"/>.
/// </summary>
public sealed class FakeDiscordHttpServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loopTask;
    private readonly ConcurrentQueue<FakeDiscordResponse> _responses = new();
    private readonly ConcurrentQueue<CapturedDiscordRequest> _requests = new();
    private readonly int _port;

    /// <summary>
    /// Initializes a new instance of the <see cref="FakeDiscordHttpServer"/> class on an ephemeral loopback port.
    /// </summary>
    public FakeDiscordHttpServer()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        this._port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();

        this._listener = new HttpListener();
        this._listener.Prefixes.Add($"http://127.0.0.1:{this._port}/");
        this._listener.Start();
        this._loopTask = Task.Run(() => this.AcceptLoopAsync(this._cts.Token), CancellationToken.None);
    }

    /// <summary>Gets all captured requests in arrival order.</summary>
    public IReadOnlyList<CapturedDiscordRequest> Requests => [.. this._requests];

    /// <summary>Gets the loopback base URI.</summary>
    public Uri BaseUri => new($"http://127.0.0.1:{this._port}/");

    /// <summary>Queues a response to return for the next request.</summary>
    /// <param name="response">Response specification.</param>
    public void EnqueueResponse(FakeDiscordResponse response) => this._responses.Enqueue(response);

    /// <summary>
    /// Creates an <see cref="HttpClient"/> with redirects disabled that forwards validated Discord HTTPS webhook URLs
    /// to this local loopback server without bypassing <see cref="DiscordWebhookValidator"/>.
    /// </summary>
    /// <returns>Configured client.</returns>
    public HttpClient CreateClient()
    {
        var inner = new HttpClientHandler { AllowAutoRedirect = false };
        var rewrite = new LoopbackRewriteHandler(this.BaseUri, inner);
        return new HttpClient(rewrite, disposeHandler: true) { Timeout = DiscordWebhookClient.RequestTimeout };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._cts.Cancel();
        this._listener.Stop();
        try
        {
            this._loopTask.GetAwaiter().GetResult();
        }
        catch
        {
            // Ignore listener shutdown errors.
        }

        this._listener.Close();
        this._cts.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await this._listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                break;
            }

            string body;
            using (var reader = new System.IO.StreamReader(ctx.Request.InputStream, Encoding.UTF8))
            {
                body = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            }

            this._requests.Enqueue(new CapturedDiscordRequest(
                ctx.Request.HttpMethod,
                ctx.Request.RawUrl ?? "/",
                ctx.Request.ContentType,
                body));

            var resp = this._responses.TryDequeue(out var queued) ? queued : new FakeDiscordResponse(204);
            ctx.Response.StatusCode = resp.StatusCode;
            if (resp.Headers is not null)
            {
                foreach (var (name, value) in resp.Headers)
                {
                    ctx.Response.Headers[name] = value;
                }
            }

            if (!string.IsNullOrEmpty(resp.Body))
            {
                ctx.Response.ContentType = resp.ContentType;
                var bytes = Encoding.UTF8.GetBytes(resp.Body);
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            }

            ctx.Response.Close();
        }
    }

    private sealed class LoopbackRewriteHandler : DelegatingHandler
    {
        private readonly Uri _loopbackBase;

        public LoopbackRewriteHandler(Uri loopbackBase, HttpMessageHandler inner)
            : base(inner)
        {
            this._loopbackBase = loopbackBase;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is { } original)
            {
                request.RequestUri = new Uri(this._loopbackBase, original.PathAndQuery.TrimStart('/'));
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
