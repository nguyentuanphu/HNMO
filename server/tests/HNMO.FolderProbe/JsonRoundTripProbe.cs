// <copyright file="JsonRoundTripProbe.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Runs code of an obfuscated assembly for the <c>ObfuscatedJsonRoundTripTest</c>. It's done in this process, because a
/// second copy of an HNMO assembly in the test process breaks every later test which looks for plug-ins in all loaded
/// assemblies.
/// </summary>
internal static class JsonRoundTripProbe
{
    /// <summary>Sends one Discord message, which is answered with a rate limit first.</summary>
    /// <param name="assemblyPath">The path of the assembly to test.</param>
    /// <param name="sourceDirectory">The directory with its dependencies.</param>
    /// <returns>The bodies of the requests, as JSON.</returns>
    public static async Task<string> SendDiscordMessageAsync(string assemblyPath, string sourceDirectory)
    {
        var assembly = LoadAssembly(assemblyPath, sourceDirectory);
        var embedType = assembly.GetType("HNMO.Discord.DiscordEmbed", throwOnError: true)!;
        var senderType = assembly.GetType("HNMO.Discord.DiscordWebhookSender", throwOnError: true)!;
        var timestamp = new DateTime(2026, 12, 22, 3, 0, 0, DateTimeKind.Utc);
        var embed = Activator.CreateInstance(embedType, "Title", "Text", 0x123456, timestamp, "Footer")!;

        var bodies = new List<string>();
        var secondRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var httpClient = new HttpClient(new StubHandler(async request =>
        {
            bodies.Add(await request.Content!.ReadAsStringAsync().ConfigureAwait(false));
            if (bodies.Count == 1)
            {
                // Without the value of the body, the sender would wait for the 60 seconds of the header.
                var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("{\"message\":\"limited\",\"retry_after\":0.01,\"global\":false}", Encoding.UTF8, "application/json"),
                };
                limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
                return limited;
            }

            secondRequest.TrySetResult();
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }));

        var sender = Activator.CreateInstance(senderType, new Uri("https://discord.com/api/webhooks/1/fake-test-token"), httpClient, NullLogger.Instance, 10, null)!;
        await using (((IAsyncDisposable)sender).ConfigureAwait(false))
        {
            senderType.GetMethod("Enqueue")!.Invoke(sender, [embed]);
            await Task.WhenAny(secondRequest.Task, Task.Delay(TimeSpan.FromSeconds(15))).ConfigureAwait(false);
        }

        return JsonSerializer.Serialize(bodies);
    }

    /// <summary>Downloads a file of the game client; the connection is interrupted, and then it's started again.</summary>
    /// <param name="assemblyPath">The path of the assembly to test.</param>
    /// <param name="sourceDirectory">The directory with its dependencies.</param>
    /// <param name="workDirectory">The directory for the downloaded files.</param>
    /// <returns>The error of the first download, the requests of the second one, and if its file is complete, as JSON.</returns>
    public static async Task<string> ContinueClientUpdateAsync(string assemblyPath, string sourceDirectory, string workDirectory)
    {
        var assembly = LoadAssembly(assemblyPath, sourceDirectory);

        // The method is internal, so its name is changed, too; its parameters are unique.
        Type[] parameters = [typeof(HttpClient), typeof(string), typeof(string), typeof(string), typeof(long), typeof(CancellationToken), typeof(string)];
        var download = assembly.GetType("HNMO.ClientLauncher.ClientHostUpdater", throwOnError: true)!
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Single(method => method.ReturnType == typeof(Task) && method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters));

        const string url = "https://cdn.hnmo.test/world.pak";
        const string etag = "\"world-v1\"";
        const int interruptedAt = 100_000;
        var payload = new byte[262_144];
        new Random(42).NextBytes(payload);
        var hash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var directory = workDirectory;
        var cacheDirectory = Path.Combine(directory, "cache");
        var isConnectionBroken = true;
        var requests = new List<(string? Range, string? IfRange)>();
        using var httpClient = new HttpClient(new StubHandler(request =>
        {
            requests.Add((request.Headers.Range?.ToString(), request.Headers.IfRange?.ToString()));
            var start = (int)(request.Headers.Range?.Ranges.Single().From ?? 0);
            if (isConnectionBroken && start > 0)
            {
                throw new HttpRequestException("The connection is lost.");
            }

            var response = new HttpResponseMessage(start > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = isConnectionBroken ? new StreamContent(new InterruptedStream(payload, interruptedAt)) : new ByteArrayContent(payload, start, payload.Length - start),
            };
            response.Headers.ETag = new EntityTagHeaderValue(etag);
            response.Content.Headers.ContentLength = payload.Length - start;
            if (start > 0)
            {
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, payload.Length - 1, payload.Length);
            }

            return Task.FromResult(response);
        }));

        Task DownloadAsync(string stagedPath) => (Task)download.Invoke(null, [httpClient, url, stagedPath, hash, (long)payload.Length, CancellationToken.None, cacheDirectory])!;

        string? firstError = null;
        try
        {
            await DownloadAsync(Path.Combine(directory, "first", "world.pak")).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            firstError = ex.GetType().Name;
        }

        isConnectionBroken = false;
        requests.Clear();
        var stagedFile = Path.Combine(directory, "second", "world.pak");
        await DownloadAsync(stagedFile).ConfigureAwait(false);

        return JsonSerializer.Serialize(new
        {
            firstError,
            requests = requests.Select(request => $"{request.Range} {request.IfRange}"),
            isComplete = (await File.ReadAllBytesAsync(stagedFile).ConfigureAwait(false)).AsSpan().SequenceEqual(payload),
        });
    }

    private static Assembly LoadAssembly(string assemblyPath, string sourceDirectory)
    {
        var context = new AssemblyLoadContext(Path.GetFileName(assemblyPath));
        context.Resolving += (loadContext, name) =>
        {
            var path = Path.Combine(sourceDirectory, name.Name + ".dll");
            return File.Exists(path) ? loadContext.LoadFromAssemblyPath(path) : null;
        };

        return context.LoadFromAssemblyPath(assemblyPath);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respondAsync) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respondAsync(request);
    }

    /// <summary>
    /// A stream of a connection which breaks after some bytes.
    /// </summary>
    private sealed class InterruptedStream(byte[] payload, int length) : MemoryStream(payload, 0, length, writable: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            return read > 0 ? read : throw new IOException("The connection was interrupted.");
        }
    }
}
