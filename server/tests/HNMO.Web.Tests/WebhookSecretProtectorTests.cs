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

    /// <summary>Verifies protect/unprotect round-trip, cross-context transplant rejection, dp:v1: re-encryption, legacy reads, tamper rejection, and wrong key ring.</summary>
    [Test]
    public void ProtectsRoundTripsAcceptsLegacyAndRejectsTamperOrWrongKey()
    {
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var otherKeyProtector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());

        const string secret = "https://hooks.example/services/synthetic-token-123";
        var protectedValue = protector.Protect(secret, WebhookSecretProtection.DiscordWebhookContext);

        Assert.That(protectedValue, Does.StartWith(WebhookSecretProtection.ProtectedPrefix));
        Assert.That(protectedValue, Does.Not.Contain("synthetic-token-123"));
        Assert.That(protector.IsProtected(protectedValue), Is.True);
        Assert.That(protector.Unprotect(protectedValue, WebhookSecretProtection.DiscordWebhookContext), Is.EqualTo(secret));
        Assert.That(protector.TryUnprotect(protectedValue, WebhookSecretProtection.DiscordWebhookContext, out var recovered), Is.True);
        Assert.That(recovered, Is.EqualTo(secret));

        // Cross-context ciphertext transplant must fail closed.
        Assert.That(() => protector.Unprotect(protectedValue, WebhookSecretProtection.DiscordBotTokenContext), Throws.InstanceOf<CryptographicException>());
        Assert.That(protector.TryUnprotect(protectedValue, WebhookSecretProtection.DiscordBotTokenContext, out var wrongCtx), Is.False);
        Assert.That(wrongCtx, Is.Empty);
        Assert.That(protector.TryUnprotect(protectedValue, WebhookSecretProtection.BankTopUpCassoContext, out _), Is.False);

        // External input starting with dp:v1: must ALWAYS be encrypted rather than stored verbatim.
        const string spoofedPrefixedInput = "dp:v1:forged-or-transplanted-payload";
        var wrapped = protector.Protect(spoofedPrefixedInput, WebhookSecretProtection.DiscordWebhookContext);
        Assert.That(wrapped, Is.Not.EqualTo(spoofedPrefixedInput));
        Assert.That(wrapped, Does.StartWith(WebhookSecretProtection.ProtectedPrefix));
        Assert.That(protector.Unprotect(wrapped, WebhookSecretProtection.DiscordWebhookContext), Is.EqualTo(spoofedPrefixedInput));

        Assert.That(protector.Protect("   ", WebhookSecretProtection.DiscordWebhookContext), Is.Empty);

        // Legacy plaintext read.
        Assert.That(protector.Unprotect("legacy-plain-webhook", WebhookSecretProtection.DiscordWebhookContext), Is.EqualTo("legacy-plain-webhook"));
        Assert.That(protector.TryUnprotect("legacy-plain-webhook", WebhookSecretProtection.DiscordWebhookContext, out var legacy), Is.True);
        Assert.That(legacy, Is.EqualTo("legacy-plain-webhook"));

        // Tampered payload fails closed.
        var tampered = protectedValue[..^2] + (protectedValue.EndsWith("AA", StringComparison.Ordinal) ? "BB" : "AA");
        Assert.That(() => protector.Unprotect(tampered, WebhookSecretProtection.DiscordWebhookContext), Throws.InstanceOf<CryptographicException>());
        Assert.That(protector.TryUnprotect(tampered, WebhookSecretProtection.DiscordWebhookContext, out var tamperedOut), Is.False);
        Assert.That(tamperedOut, Is.Empty);

        // Wrong key ring fails closed.
        Assert.That(() => otherKeyProtector.Unprotect(protectedValue, WebhookSecretProtection.DiscordWebhookContext), Throws.InstanceOf<CryptographicException>());
        Assert.That(otherKeyProtector.TryUnprotect(protectedValue, WebhookSecretProtection.DiscordWebhookContext, out var wrongKeyOut), Is.False);
        Assert.That(wrongKeyOut, Is.Empty);
    }

    /// <summary>Verifies DiscordConfigurationService protects secrets with sub-purposes, preserves undecryptable ciphertext on unrelated saves, and fails closed without a protector.</summary>
    [Test]
    public async Task DiscordConfigurationServiceProtectsSecretsAtRestAndReadsLegacyAsync()
    {
        var filePath = Path.Combine(this._tempDir, "appsettings.json");
        await File.WriteAllTextAsync(filePath, """{"Discord":{"Language":"en","Webhooks":{"Events":"https://hooks.example/legacy"}}}""").ConfigureAwait(false);

        var config = new ConfigurationBuilder().AddJsonFile(filePath, optional: false, reloadOnChange: false).Build();
        var noProtectorService = new DiscordConfigurationService(filePath, config);
        var legacyLoaded = await noProtectorService.LoadAsync().ConfigureAwait(false);
        Assert.That(legacyLoaded.Webhooks[DiscordChannelCategory.Events], Is.EqualTo("https://hooks.example/legacy"));

        // Saving editable secrets without a protector must fail closed instead of storing plaintext.
        var previousCurrent = WebhookSecretProtection.Current;
        try
        {
            WebhookSecretProtection.Configure(null);
            Assert.ThrowsAsync<InvalidOperationException>(async () => await noProtectorService.SaveAsync(legacyLoaded).ConfigureAwait(false));
        }
        finally
        {
            WebhookSecretProtection.Configure(previousCurrent);
        }

        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var service = new DiscordConfigurationService(filePath, config, protector);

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

        // Key rotation / undecryptable ciphertext must be preserved across unrelated saves instead of wiped.
        var rotatedProtector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var rotatedService = new DiscordConfigurationService(filePath, config, rotatedProtector);
        var beforeSave = JsonDocument.Parse(await File.ReadAllTextAsync(filePath).ConfigureAwait(false)).RootElement
            .GetProperty("Discord").GetProperty("Webhooks").GetProperty("Events").GetString();
        var loadedWithRotated = await rotatedService.LoadAsync().ConfigureAwait(false);
        loadedWithRotated.Language = "de";
        await rotatedService.SaveAsync(loadedWithRotated).ConfigureAwait(false);
        var afterSave = JsonDocument.Parse(await File.ReadAllTextAsync(filePath).ConfigureAwait(false)).RootElement
            .GetProperty("Discord").GetProperty("Webhooks").GetProperty("Events").GetString();
        Assert.That(afterSave, Is.EqualTo(beforeSave));
    }

    /// <summary>Verifies EscrowDirectVndEngine binds secrets to contract ID, encrypts dp:v1: inputs, verifies HMAC transparently, and never exposes ciphertext.</summary>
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

        // Ciphertext from this contract must NOT decrypt under another contract ID.
        Assert.That(
            protector.TryUnprotect(created.DirectVnd.WebhookSecret, WebhookSecretProtection.EscrowContractContext("DV-OTHER"), out _),
            Is.False);

        // Untrusted dp:v1: prefix supplied by a player must be encrypted rather than stored verbatim.
        var (spoofErr, spoofed) = engine.CreateDirectVndContract(
            "seller2",
            "S2",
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
            created.DirectVnd.WebhookSecret,
            12,
            confirmHighValue: true,
            now);
        Assert.That(spoofErr, Is.EqualTo("Ok"));
        Assert.That(spoofed!.DirectVnd!.WebhookSecret, Is.Not.EqualTo(created.DirectVnd.WebhookSecret));
        Assert.That(
            protector.Unprotect(spoofed.DirectVnd.WebhookSecret, WebhookSecretProtection.EscrowContractContext(spoofed.ContractId)),
            Is.EqualTo(created.DirectVnd.WebhookSecret));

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

    /// <summary>Verifies TopUpController validates encrypted webhook tokens and rejects cross-context or tampered ciphertext with 401.</summary>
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
                CassoSecureToken = protector.Protect("casso-secret-key", WebhookSecretProtection.BankTopUpCassoContext),
                SepayApiKey = protector.Protect("sepay-api-key", WebhookSecretProtection.BankTopUpSepayContext),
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

        // Cross-context transplant (SePay ciphertext placed in CassoSecureToken) must return 401.
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = (await ctx.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).First(r => r.TypeId == typeof(BankTopUpPlugIn).GUID);
            row.CustomConfiguration = JsonSerializer.Serialize(new BankTopUpConfiguration
            {
                CassoSecureToken = protector.Protect("casso-secret-key", WebhookSecretProtection.BankTopUpSepayContext),
            });
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(await controller.CassoAsync(body).ConfigureAwait(false), Is.InstanceOf<UnauthorizedObjectResult>());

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

    /// <summary>Verifies EventAlerts test dispatch wraps dp:v1: input as literal instead of decrypting it as a stored secret.</summary>
    [Test]
    public void EventAlertsTestWebhookTreatsSpoofedProtectedInputAsLiteral()
    {
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        const string storedSecretUrl = "https://discord.example/api/webhooks/123/REAL_SECRET";
        var existingCipher = protector.Protect(storedSecretUrl, WebhookSecretProtection.EventAlertsWebhookContext);

        // Passing an existing dp:v1: ciphertext as new test input must re-encrypt it so dispatch sees the literal ciphertext string.
        var resolvedSpoof = HNMO.Web.AdminPanel.Pages.EventAlerts.ResolveTestDiscordWebhookUrl(
            existingCipher,
            removeDiscordWebhook: false,
            savedDiscordWebhookUrl: string.Empty,
            protector);
        Assert.That(resolvedSpoof, Is.Not.EqualTo(existingCipher));
        Assert.That(resolvedSpoof, Does.StartWith(WebhookSecretProtection.ProtectedPrefix));
        Assert.That(WebhookSecretProtection.TryUnprotect(resolvedSpoof, WebhookSecretProtection.EventAlertsWebhookContext, out var dispatchLiteral, protector), Is.True);
        Assert.That(dispatchLiteral, Is.EqualTo(existingCipher));
        Assert.That(dispatchLiteral, Is.Not.EqualTo(storedSecretUrl));

        // Normal literal URL round-trips for test dispatch.
        const string freshUrl = "https://discord.example/api/webhooks/456/TEST_URL";
        var resolvedFresh = HNMO.Web.AdminPanel.Pages.EventAlerts.ResolveTestDiscordWebhookUrl(freshUrl, false, existingCipher, protector);
        Assert.That(WebhookSecretProtection.TryUnprotect(resolvedFresh, WebhookSecretProtection.EventAlertsWebhookContext, out var freshPlain, protector), Is.True);
        Assert.That(freshPlain, Is.EqualTo(freshUrl));

        // Blank input preserves saved ciphertext; remove clears it.
        Assert.That(HNMO.Web.AdminPanel.Pages.EventAlerts.ResolveTestDiscordWebhookUrl("   ", false, existingCipher, protector), Is.EqualTo(existingCipher));
        Assert.That(HNMO.Web.AdminPanel.Pages.EventAlerts.ResolveTestDiscordWebhookUrl(string.Empty, true, existingCipher, protector), Is.Empty);
    }
}
