// <copyright file="WebhookSecretProtectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.Discord;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Unit tests for DataProtection-backed webhook secret protection across Discord, Direct VND escrow, and Bank top-ups.
/// </summary>
[TestFixture]
public sealed class WebhookSecretProtectorTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temporary directory.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-whsec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Removes temporary test artifacts.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Verifies protect/unprotect round-trip, idempotency, legacy plaintext reads, tamper rejection, and wrong key ring.</summary>
    [Test]
    public void ProtectsRoundTripsAcceptsLegacyAndRejectsTamperOrWrongKey()
    {
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var otherKeyProtector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());

        const string secret = "https://hooks.example/services/synthetic-token-123";
        var protectedValue = protector.Protect(secret);

        Assert.That(protectedValue, Does.StartWith(WebhookSecretProtection.ProtectedPrefix));
        Assert.That(protectedValue, Does.Not.Contain("synthetic-token-123"));
        Assert.That(protector.IsProtected(protectedValue), Is.True);
        Assert.That(protector.Protect(protectedValue), Is.EqualTo(protectedValue), "protect must be idempotent");
        Assert.That(protector.Unprotect(protectedValue), Is.EqualTo(secret));
        Assert.That(protector.TryUnprotect(protectedValue, out var recovered), Is.True);
        Assert.That(recovered, Is.EqualTo(secret));

        Assert.That(protector.Protect("   "), Is.Empty);

        // Legacy plaintext read.
        Assert.That(protector.Unprotect("legacy-plain-webhook"), Is.EqualTo("legacy-plain-webhook"));
        Assert.That(protector.TryUnprotect("legacy-plain-webhook", out var legacy), Is.True);
        Assert.That(legacy, Is.EqualTo("legacy-plain-webhook"));

        // Tampered payload fails closed.
        var tampered = protectedValue[..^2] + (protectedValue.EndsWith("AA", StringComparison.Ordinal) ? "BB" : "AA");
        Assert.That(() => protector.Unprotect(tampered), Throws.InstanceOf<CryptographicException>());
        Assert.That(protector.TryUnprotect(tampered, out var tamperedOut), Is.False);
        Assert.That(tamperedOut, Is.Empty);

        // Wrong key ring fails closed.
        Assert.That(() => otherKeyProtector.Unprotect(protectedValue), Throws.InstanceOf<CryptographicException>());
        Assert.That(otherKeyProtector.TryUnprotect(protectedValue, out var wrongKeyOut), Is.False);
        Assert.That(wrongKeyOut, Is.Empty);
    }

    /// <summary>Verifies DiscordConfigurationService protects webhooks and bot token on disk while decrypting on load.</summary>
    [Test]
    public async Task DiscordConfigurationServiceProtectsSecretsAtRestAndReadsLegacyAsync()
    {
        var filePath = Path.Combine(this._tempDir, "appsettings.json");
        await File.WriteAllTextAsync(filePath, """{"Discord":{"Language":"en","Webhooks":{"Events":"https://hooks.example/legacy"}}}""").ConfigureAwait(false);

        var config = new ConfigurationBuilder().AddJsonFile(filePath, optional: false, reloadOnChange: false).Build();
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var service = new DiscordConfigurationService(filePath, config, protector);

        var legacyLoaded = await service.LoadAsync().ConfigureAwait(false);
        Assert.That(legacyLoaded.Webhooks[DiscordChannelCategory.Events], Is.EqualTo("https://hooks.example/legacy"));

        legacyLoaded.Webhooks[DiscordChannelCategory.Events] = "https://hooks.example/new-secret-webhook";
        legacyLoaded.Bot.Token = "synthetic-bot-token-value";
        await service.SaveAsync(legacyLoaded).ConfigureAwait(false);

        var diskJson = await File.ReadAllTextAsync(filePath).ConfigureAwait(false);
        Assert.That(diskJson, Does.Not.Contain("new-secret-webhook"));
        Assert.That(diskJson, Does.Not.Contain("synthetic-bot-token-value"));
        Assert.That(diskJson, Does.Contain(WebhookSecretProtection.ProtectedPrefix));

        var reloaded = await service.LoadAsync().ConfigureAwait(false);
        Assert.That(reloaded.Webhooks[DiscordChannelCategory.Events], Is.EqualTo("https://hooks.example/new-secret-webhook"));
        Assert.That(reloaded.Bot.Token, Is.EqualTo("synthetic-bot-token-value"));
    }

    /// <summary>Verifies EscrowDirectVndEngine stores protected webhook secrets, verifies HMAC transparently, and never exposes ciphertext.</summary>
    [Test]
    public void EscrowDirectVndEngineProtectsSecretVerifiesSignatureAndMasksCiphertext()
    {
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var storeFile = Path.Combine(this._tempDir, "escrow.json");
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            DirectVndEnabled = true,
            DirectVndComplianceAcknowledged = true,
            DirectVndMaxSellerBondCoins = 0,
        };
        var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(storeFile), protector);
        var now = DateTime.UtcNow;

        var (createErr, created) = engine.CreateDirectVndContract(
            "seller1",
            "S1",
            string.Empty,
            [new EscrowItemSnapshot { Group = 0, Number = 22, Level = 13, NameEn = "Sword" }],
            0,
            null,
            100_000,
            "970407",
            "SyntheticBank",
            "123456789",
            "TEST SELLER",
            0,
            "per-seller-hmac-secret",
            12,
            confirmHighValue: true,
            now);

        Assert.That(createErr, Is.EqualTo("Ok"));
        Assert.That(created, Is.Not.Null);
        Assert.That(created!.DirectVnd!.WebhookSecret, Does.StartWith(WebhookSecretProtection.ProtectedPrefix));
        Assert.That(File.ReadAllText(storeFile), Does.Not.Contain("per-seller-hmac-secret"));

        // Without protector, raw ciphertext is masked as "****" instead of leaked.
        var withoutProtector = EscrowDirectVndEngine.ProjectForViewer(created, "seller1", isAdmin: false, redactForList: false, secretProtector: null);
        Assert.That(withoutProtector.DirectVnd!.WebhookSecret, Is.EqualTo("****"));

        // With protector, seller receives the unprotected/masked secret.
        var withProtector = EscrowDirectVndEngine.ProjectForViewer(created, "seller1", isAdmin: false, redactForList: true, secretProtector: protector);
        Assert.That(withProtector.DirectVnd!.WebhookSecret, Is.EqualTo("****cret"));

        var (reserveErr, reserved) = engine.ReserveForPayment("buyer1", "B1", created.ContractId, now, _ => true);
        Assert.That(reserveErr, Is.EqualTo("Ok"));

        var ts = new DateTimeOffset(now).ToUnixTimeSeconds();
        var body = JsonSerializer.Serialize(new { amount = 100_000, reference = reserved!.DirectVnd!.PaymentReference });
        var sig = EscrowDirectVndEngine.ComputeWebhookSignature("per-seller-hmac-secret", ts, "n1", body);

        var (hookErr, completed) = engine.VerifyAndCompleteWebhook(created.ContractId, body, sig, ts, "n1", 100_000, reserved.DirectVnd.PaymentReference, now);
        Assert.That(hookErr, Is.EqualTo("Ok"));
        Assert.That(completed!.DirectVnd!.WebhookVerified, Is.True);
    }

    /// <summary>Verifies TopUpController validates encrypted webhook tokens and rejects tampered ciphertext with 401.</summary>
    [Test]
    public async Task TopUpControllerUnprotectsTokensAndRejectsTamperedCiphertextAsync()
    {
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var persistence = new InMemoryPersistenceContextProvider();
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = ctx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(BankTopUpPlugIn).GUID;
            row.IsActive = true;
            row.CustomConfiguration = JsonSerializer.Serialize(new BankTopUpConfiguration
            {
                CassoSecureToken = protector.Protect("casso-secret-key"),
                SepayApiKey = protector.Protect("sepay-api-key"),
            });
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var services = new ServiceCollection()
            .AddSingleton<IWebhookSecretProtector>(protector)
            .BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Request.Headers["secure-token"] = "casso-secret-key";

        var controller = new TopUpController(persistence, null!, NullLogger<TopUpController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
        var body = JsonDocument.Parse("""{"data":[]}""").RootElement;
        var okResult = await controller.CassoAsync(body).ConfigureAwait(false);
        Assert.That(okResult, Is.InstanceOf<OkObjectResult>());

        // Tampered encrypted token must return 401.
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = (await ctx.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).First(r => r.TypeId == typeof(BankTopUpPlugIn).GUID);
            row.CustomConfiguration = JsonSerializer.Serialize(new BankTopUpConfiguration
            {
                CassoSecureToken = "dp:v1:tampered-payload",
            });
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var unauthResult = await controller.CassoAsync(body).ConfigureAwait(false);
        Assert.That(unauthResult, Is.InstanceOf<UnauthorizedObjectResult>());
    }
}
