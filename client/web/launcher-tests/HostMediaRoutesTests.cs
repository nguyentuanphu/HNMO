using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace HNMO.Launcher.Tests;

[NonParallelizable]
public sealed class HostMediaRoutesTests
{
    [Test]
    public async Task BrandPackEnforcesSignatureHostIdExpiryAndDefaultOffAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-host-media-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var brandPath = Path.Combine(save, "hub-brain", "brand-pack.json");
        Directory.CreateDirectory(Path.GetDirectoryName(brandPath)!);
        File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), "{}");

        var (pubPem, privKey) = GenerateTestKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        const string thisHost = "0123456789abcdef";

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("read", opt =>
        {
            opt.PermitLimit = 100;
            opt.Window = TimeSpan.FromMinutes(1);
        }));
        await using var app = builder.Build();
        app.UseRateLimiter();
        HostMediaRoutes.Map(app, new PortalOptions { SettingsFilePath = Path.Combine(save, "hnmo-settings.json") }, "read");
        await app.StartAsync().ConfigureAwait(false);
        var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        try
        {
            File.WriteAllText(brandPath, SignBrandEnvelope(privKey, kid, thisHost, now.AddMinutes(-5), now.AddHours(1)));

            // 1. Default OFF: returns enabled=false even when a valid signed file exists.
            using var offBrand = await http.GetFromJsonAsync<JsonDocument>("/api/website/brand-pack").ConfigureAwait(false);
            Assert.That(offBrand!.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(offBrand.RootElement.GetProperty("assets").GetArrayLength(), Is.EqualTo(0));

            HostMediaRoutes.OverrideFeatureForTests = key => key == "hub-brain:cloud-brand-studio";
            HostMediaRoutes.OverrideTrustedKeysForTests = [pubPem];
            HostMediaRoutes.OverrideHostIdForTests = thisHost;
            HostMediaRoutes.OverrideNowUtcForTests = now;

            // 2. Valid signed envelope (rev 2) for this host: served.
            File.WriteAllText(brandPath, SignBrandEnvelope(privKey, kid, thisHost, now.AddMinutes(-5), now.AddHours(1), revision: 2));
            using var validBrand = await http.GetFromJsonAsync<JsonDocument>("/api/website/brand-pack").ConfigureAwait(false);
            Assert.That(validBrand!.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(validBrand.RootElement.GetProperty("serverName").GetString(), Is.EqualTo("HNMO Host"));
            Assert.That(validBrand.RootElement.GetProperty("assets").GetArrayLength(), Is.EqualTo(1));

            // 2b. Older revision (rev 1 < rev 2): rejected (cannot roll back).
            File.WriteAllText(brandPath, SignBrandEnvelope(privKey, kid, thisHost, now.AddMinutes(-5), now.AddHours(1), revision: 1));
            using var olderRev = await http.GetFromJsonAsync<JsonDocument>("/api/website/brand-pack").ConfigureAwait(false);
            Assert.That(olderRev!.RootElement.GetProperty("serverName").GetString(), Is.Empty);
            Assert.That(olderRev.RootElement.GetProperty("assets").GetArrayLength(), Is.EqualTo(0));

            // 3. Wrong signature: rejected (shows nothing).
            var tampered = SignBrandEnvelope(privKey, kid, thisHost, now.AddMinutes(-5), now.AddHours(1))
                .Replace("HNMO Host", "Tampered Host", StringComparison.Ordinal);
            File.WriteAllText(brandPath, tampered);
            using var badSig = await http.GetFromJsonAsync<JsonDocument>("/api/website/brand-pack").ConfigureAwait(false);
            Assert.That(badSig!.RootElement.GetProperty("serverName").GetString(), Is.Empty);
            Assert.That(badSig.RootElement.GetProperty("assets").GetArrayLength(), Is.EqualTo(0));

            // 4. Another host's signed pack: rejected (shows nothing).
            File.WriteAllText(brandPath, SignBrandEnvelope(privKey, kid, "fedcba9876543210", now.AddMinutes(-5), now.AddHours(1)));
            using var otherHost = await http.GetFromJsonAsync<JsonDocument>("/api/website/brand-pack").ConfigureAwait(false);
            Assert.That(otherHost!.RootElement.GetProperty("serverName").GetString(), Is.Empty);
            Assert.That(otherHost.RootElement.GetProperty("assets").GetArrayLength(), Is.EqualTo(0));

            // 5. Expired signed pack: rejected (shows nothing).
            File.WriteAllText(brandPath, SignBrandEnvelope(privKey, kid, thisHost, now.AddHours(-2), now.AddMinutes(-1)));
            using var expired = await http.GetFromJsonAsync<JsonDocument>("/api/website/brand-pack").ConfigureAwait(false);
            Assert.That(expired!.RootElement.GetProperty("serverName").GetString(), Is.Empty);
            Assert.That(expired.RootElement.GetProperty("assets").GetArrayLength(), Is.EqualTo(0));
        }
        finally
        {
            HostMediaRoutes.OverrideFeatureForTests = null;
            HostMediaRoutes.OverrideTrustedKeysForTests = null;
            HostMediaRoutes.OverrideHostIdForTests = null;
            HostMediaRoutes.OverrideNowUtcForTests = null;
            await app.StopAsync().ConfigureAwait(false);
            Directory.Delete(root, recursive: true);
        }
    }

    private static (byte[] PublicKeyPem, Ed25519PrivateKeyParameters PrivateKey) GenerateTestKeyPair()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        var pub = (Ed25519PublicKeyParameters)pair.Public;
        var spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pub).GetEncoded();
        var pem = "-----BEGIN PUBLIC KEY-----\n" + Convert.ToBase64String(spki) + "\n-----END PUBLIC KEY-----\n";
        return (Encoding.ASCII.GetBytes(pem), (Ed25519PrivateKeyParameters)pair.Private);
    }

    private static string SignBrandEnvelope(
        Ed25519PrivateKeyParameters privateKey,
        string kid,
        string hostId,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        long revision = 1)
    {
        var payloadObj = new
        {
            featureSwitch = "hub-brain:cloud-brand-studio",
            hostId,
            tier = "tier_1_brand",
            revision,
            issuedAtUtc,
            expiresAtUtc,
            nonce = "nonce-1",
            serverName = "HNMO Host",
            tagline = new { en = "Welcome", vi = "Chào mừng" },
            assets = new[]
            {
                new
                {
                    slot = "logo",
                    url = "https://download.hnmo.au/brand/logo.png",
                    sha256 = new string('a', 64),
                    bytes = 1024,
                },
            },
        };
        using var payloadDoc = JsonDocument.Parse(JsonSerializer.Serialize(payloadObj));
        var canonicalPayload = CanonicalJsonCodec.SerializeCanonical(payloadDoc.RootElement);
        var prefix = Encoding.UTF8.GetBytes(SignedStudioDomains.BrandPackPrefix);

        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        signer.BlockUpdate(prefix, 0, prefix.Length);
        signer.BlockUpdate(canonicalPayload, 0, canonicalPayload.Length);
        var sig = signer.GenerateSignature();
        var sigB64Url = Convert.ToBase64String(sig).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            domain = SignedStudioDomains.BrandPackDomain,
            kid,
            signatureBase64Url = sigB64Url,
            payload = payloadObj,
        });
    }
}
