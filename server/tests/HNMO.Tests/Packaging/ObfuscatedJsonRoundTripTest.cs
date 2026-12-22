// <copyright file="ObfuscatedJsonRoundTripTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Packaging;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The release build renames private types. A private type which is written or read as JSON then fails, but only in the
/// package. These tests run such code from the assemblies after obfuscating them with the real release templates, and also
/// from the normal assemblies, as a control.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ObfuscatedJsonRoundTripTest
{
    private const string WebhookUrl = "https://discord.com/api/webhooks/1/fake-test-token";

    private string _workDirectory = null!;
    private string _repositoryRoot = null!;

    /// <summary>
    /// Creates the work directory.
    /// </summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        this._repositoryRoot = FindRepositoryRoot();
        this._workDirectory = Path.Combine(Path.GetTempPath(), "hnmo-obfuscated-json-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._workDirectory);
    }

    /// <summary>
    /// Removes the work directory.
    /// </summary>
    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        Directory.Delete(this._workDirectory, recursive: true);
    }

    /// <summary>
    /// Tests that the Discord webhook message has all its fields, and that the wait time of Discord's rate limit is read.
    /// </summary>
    /// <param name="obfuscated">If set to <c>true</c>, the obfuscated assembly is tested.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task DiscordWebhookMessageIsSentAsync(bool obfuscated)
    {
        var assembly = this.LoadAssembly("HNMO.Discord.dll", AppContext.BaseDirectory, "obfuscar.xml.in", obfuscated, isDesktop: false);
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

        var sender = Activator.CreateInstance(senderType, new Uri(WebhookUrl), httpClient, NullLogger.Instance, 10, null)!;
        await using (((IAsyncDisposable)sender).ConfigureAwait(false))
        {
            senderType.GetMethod("Enqueue")!.Invoke(sender, [embed]);
            await Task.WhenAny(secondRequest.Task, Task.Delay(TimeSpan.FromSeconds(15))).ConfigureAwait(false);
        }

        Assert.That(bodies, Has.Count.EqualTo(2), "The message must be posted, and posted again after the rate limit.");
        Assert.That(bodies[1], Is.EqualTo(bodies[0]));
        using var message = JsonDocument.Parse(bodies[0]);
        var sentEmbed = message.RootElement.GetProperty("embeds")[0];
        Assert.Multiple(() =>
        {
            Assert.That(sentEmbed.GetProperty("title").GetString(), Is.EqualTo("Title"));
            Assert.That(sentEmbed.GetProperty("description").GetString(), Is.EqualTo("Text"));
            Assert.That(sentEmbed.GetProperty("color").GetInt32(), Is.EqualTo(0x123456));
            Assert.That(sentEmbed.GetProperty("timestamp").GetDateTime().ToUniversalTime(), Is.EqualTo(timestamp));
            Assert.That(sentEmbed.GetProperty("footer").GetProperty("text").GetString(), Is.EqualTo("Footer"));
            Assert.That(message.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength(), Is.Zero);
        });
    }

    /// <summary>
    /// Tests that an interrupted download of the game client's update continues where it stopped, the next time it is started.
    /// </summary>
    /// <param name="obfuscated">If set to <c>true</c>, the obfuscated assembly is tested.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task InterruptedClientUpdateContinuesAsync(bool obfuscated)
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Name;
        var launcherDirectory = Path.Combine(this._repositoryRoot, "server", "src", "ClientLauncher", "bin", configuration);
        Assert.That(Path.Combine(launcherDirectory, "HNMO.dll"), Does.Exist, "Build server/src/HNMO.sln first.");

        var assembly = this.LoadAssembly("HNMO.dll", launcherDirectory, "obfuscar-client.xml.in", obfuscated, isDesktop: true);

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
        var directory = Path.Combine(this._workDirectory, "download-" + obfuscated);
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

        Assert.That(async () => await DownloadAsync(Path.Combine(directory, "first", "world.pak")).ConfigureAwait(false), Throws.InstanceOf<HttpRequestException>());

        isConnectionBroken = false;
        requests.Clear();
        var stagedFile = Path.Combine(directory, "second", "world.pak");
        await DownloadAsync(stagedFile).ConfigureAwait(false);

        Assert.That(requests, Is.EqualTo(new (string?, string?)[] { ($"bytes={interruptedAt}-", etag) }), "Only the missing part must be requested.");
        Assert.That(await File.ReadAllBytesAsync(stagedFile).ConfigureAwait(false), Is.EqualTo(payload));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "client", "web", "tools", "hnmo", "run-obfuscar.mjs")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    private Assembly LoadAssembly(string fileName, string sourceDirectory, string templateName, bool obfuscated, bool isDesktop)
    {
        var assemblyPath = Path.Combine(sourceDirectory, fileName);
        if (obfuscated)
        {
            assemblyPath = this.Obfuscate(assemblyPath, templateName, isDesktop);
        }

        var context = new AssemblyLoadContext($"{fileName}-{obfuscated}", isCollectible: true);
        if (isDesktop)
        {
            // The launcher isn't referenced by this project, so its dependencies come from its own folder.
            context.Resolving += (loadContext, name) =>
            {
                var path = Path.Combine(sourceDirectory, name.Name + ".dll");
                return File.Exists(path) ? loadContext.LoadFromAssemblyPath(path) : null;
            };
        }

        using var stream = new MemoryStream(File.ReadAllBytes(assemblyPath));
        return context.LoadFromStream(stream);
    }

    /// <summary>
    /// Obfuscates one assembly with its module settings of the release template.
    /// </summary>
    private string Obfuscate(string assemblyPath, string templateName, bool isDesktop)
    {
        var fileName = Path.GetFileName(assemblyPath);
        var inputDirectory = Path.Combine(this._workDirectory, "obfuscated-" + Path.GetFileNameWithoutExtension(fileName));
        Directory.CreateDirectory(inputDirectory);
        var result = Path.Combine(inputDirectory, fileName);
        File.Copy(assemblyPath, result);

        // The other modules are left out, because obfuscating all of them takes minutes.
        var toolsDirectory = Path.Combine(this._repositoryRoot, "client", "web", "tools", "hnmo");
        var template = XDocument.Load(Path.Combine(toolsDirectory, templateName));
        template.Descendants("Module").Where(module => !module.Attribute("file")!.Value.EndsWith("/" + fileName, StringComparison.Ordinal)).Remove();
        Assert.That(template.Descendants("Module").Count(), Is.EqualTo(1), $"{templateName} has to contain {fileName}.");
        var templatePath = Path.Combine(this._workDirectory, templateName);
        template.Save(templatePath);

        var startInfo = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in new[] { Path.Combine(toolsDirectory, "run-obfuscar.mjs"), "--config", templatePath, "--in-dir", inputDirectory, "--net-major", "10", "--extra-search", Path.GetDirectoryName(assemblyPath)! })
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (isDesktop)
        {
            startInfo.ArgumentList.Add("--desktop");
        }

        // The script installs the obfuscator, if it's missing. Both tests share it.
        startInfo.Environment.TryAdd("HNMO_OBFUSCAR_TOOL_DIR", Path.Combine(this._workDirectory, "tool"));

        using var process = StartNode(startInfo);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"Obfuscating {fileName} took too long.");
        }

        Assert.That(process.ExitCode, Is.Zero, $"Obfuscating {fileName} failed:\n{output.Result}\n{error.Result}");
        Assert.That(File.ReadAllBytes(result), Is.Not.EqualTo(File.ReadAllBytes(assemblyPath)), $"{fileName} wasn't obfuscated.");
        return result;
    }

    private static Process StartNode(ProcessStartInfo startInfo)
    {
        try
        {
            return Process.Start(startInfo)!;
        }
        catch (System.ComponentModel.Win32Exception) when (Environment.GetEnvironmentVariable("CI") is null)
        {
            Assert.Ignore("Node.js is required to run the obfuscator.");
            throw;
        }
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
