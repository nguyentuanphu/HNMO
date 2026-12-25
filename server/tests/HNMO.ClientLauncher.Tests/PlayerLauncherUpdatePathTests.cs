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
                    new { path = "version.txt", sha256 = newVersionSha, size = newVersionBytes.Length },
                },
            }));
            var manifestSig = ClientUpdaterHardeningTests.SignJsonDetached(kp, pubPem, manifestBytes);

            using var ctsCancel = new CancellationTokenSource();
            var cancelOnDownload = true;
            var simulateDiskFull = false;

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

                if (path == "/api/client-update/files/version.txt")
                {
                    if (cancelOnDownload)
                    {
                        ctsCancel.Cancel();
                        ctsCancel.Token.ThrowIfCancellationRequested();
                    }

                    if (simulateDiskFull)
                    {
                        throw new IOException("There is not enough space on the disk.") { HResult = unchecked((int)0x80070070) };
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(newVersionBytes) };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));

            // 1. Cancel in the middle -> Failed, version.txt untouched
            var progressEvents = new List<ClientUpdateProgress>();
            var progress = new Progress<ClientUpdateProgress>(p => progressEvents.Add(p));
            var cancelled = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://srv.test", null, dir, "en", progress, false, null, new[] { pubPem }, ctsCancel.Token).ConfigureAwait(false);
            Assert.That(cancelled.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
            Assert.That(File.ReadAllText(Path.Combine(dir, "version.txt")), Is.EqualTo("1.0.8"));

            // 2. No space left on disk -> Failed with clear disk-full message, version.txt untouched
            cancelOnDownload = false;
            simulateDiskFull = true;
            var diskFull = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://srv.test", null, dir, "en", progress, false, null, new[] { pubPem }).ConfigureAwait(false);
            Assert.That(diskFull.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
            Assert.That(diskFull.Message, Does.Contain("space").IgnoreCase.Or.Contain("disk").IgnoreCase);
            Assert.That(File.ReadAllText(Path.Combine(dir, "version.txt")), Is.EqualTo("1.0.8"));

            // 3. Again with success -> Updated, progress reported, version.txt = 1.0.9
            simulateDiskFull = false;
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

    private sealed class StubUpdateHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(responder(request));
        }
    }
}
