// <copyright file="PlayerLauncherUpdatePathTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher;
using NUnit.Framework;

[TestFixture]
public sealed class PlayerLauncherUpdatePathTests
{
    [Test]
    public async Task MadeUpNewerVersion_CoversProgressCancelDiskFullAndSuccessAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-upd-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.8");
            var (kp, pubPem) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();

            var payloadBytes = new byte[64 * 1024];
            new Random(42).NextBytes(payloadBytes);
            var payloadSha = Convert.ToHexString(SHA256.HashData(payloadBytes)).ToLowerInvariant();
            var newVersionBytes = Encoding.UTF8.GetBytes("1.0.9");
            var newVersionSha = Convert.ToHexString(SHA256.HashData(newVersionBytes)).ToLowerInvariant();
            var manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                version = "1.0.9",
                minVersion = "1.0.0",
                forceUpdate = false,
                brandName = "HNMO",
                files = new[]
                {
                    new { path = "Data/patch.bin", sha256 = payloadSha, size = payloadBytes.Length },
                    new { path = "version.txt", sha256 = newVersionSha, size = newVersionBytes.Length },
                },
            }));
            var manifestSig = ClientUpdaterHardeningTests.SignJsonDetached(kp, pubPem, manifestBytes);

            using var ctsCancel = new CancellationTokenSource();
            var mode = "cancel-half";

            using var http = new HttpClient(new StubUpdateHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path == "/api/client-update/manifest.json")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) };
                }

                if (path == "/api/client-update/manifest.json.sig")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestSig) };
                }

                if (path == "/api/client-update/files/Data/patch.bin")
                {
                    if (mode == "cancel-half")
                    {
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new PartialChunkedContent(payloadBytes, failAfterBytes: payloadBytes.Length / 2, onThreshold: () => ctsCancel.Cancel()),
                        };
                    }

                    if (mode == "disk-full-stream")
                    {
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new PartialChunkedContent(
                                payloadBytes,
                                failAfterBytes: 16 * 1024,
                                onThreshold: () => throw new IOException("write error") { HResult = unchecked((int)0x80070070) }),
                        };
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payloadBytes) };
                }

                if (path == "/api/client-update/files/version.txt")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(newVersionBytes) };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));

            // 1. Send half of the file, then cancel -> Failed with "cancelled", version.txt untouched
            var progressEvents = new List<ClientUpdateProgress>();
            var progress = new Progress<ClientUpdateProgress>(p => progressEvents.Add(p));
            var cancelled = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://srv.test", null, dir, "en", progress, false, null, new[] { pubPem }, ctsCancel.Token).ConfigureAwait(false);
            Assert.That(cancelled.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
            Assert.That(cancelled.Message, Does.Contain("cancelled").IgnoreCase);
            Assert.That(File.ReadAllText(Path.Combine(dir, "version.txt")), Is.EqualTo("1.0.8"));

            // 2. Stream fails after 16 KB with disk-full HResult and message "write error" -> whole sentence check
            mode = "disk-full-stream";
            var diskFull = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://srv.test", null, dir, "en", progress, false, null, new[] { pubPem }).ConfigureAwait(false);
            Assert.That(diskFull.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
            Assert.That(diskFull.Message, Does.Contain("Not enough free disk space to update"));
            Assert.That(File.ReadAllText(Path.Combine(dir, "version.txt")), Is.EqualTo("1.0.8"));

            // 3. Retry with success -> Updated, progress reported, version.txt = 1.0.9
            mode = "ok";
            progressEvents.Clear();
            var ok = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://srv.test", null, dir, "en", progress, false, null, new[] { pubPem }).ConfigureAwait(false);
            Assert.That(ok.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated));
            Assert.That(ok.TargetVersion, Is.EqualTo("1.0.9"));
            Assert.That(File.ReadAllText(Path.Combine(dir, "version.txt")), Is.EqualTo("1.0.9"));
            await Task.Delay(50).ConfigureAwait(false);
            Assert.That(progressEvents.Count, Is.GreaterThan(0));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class PartialChunkedContent(byte[] data, int failAfterBytes, Action onThreshold) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(data.AsMemory(0, failAfterBytes)).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
            onThreshold();
            await stream.WriteAsync(data.AsMemory(failAfterBytes)).ConfigureAwait(false);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = data.Length;
            return true;
        }
    }

    private sealed class StubUpdateHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(responder(request));
        }
    }
}
