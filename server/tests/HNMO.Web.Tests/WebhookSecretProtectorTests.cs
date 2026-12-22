// <copyright file="WebhookSecretProtectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.Discord;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.EventAlerts;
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
using Microsoft.Extensions.Logging;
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
        await File.WriteAllTextAsync(filePath, """{"Discord":{"Language":"en","Webhooks":{"Events":"https://discord.com/api/webhooks/1/legacy"}}}""").ConfigureAwait(false);

        var config = new ConfigurationBuilder().AddJsonFile(filePath, optional: false, reloadOnChange: false).Build();
        var noProtectorService = new DiscordConfigurationService(filePath, config);
        var legacyLoaded = await noProtectorService.LoadAsync().ConfigureAwait(false);
        Assert.That(legacyLoaded.Webhooks[DiscordChannelCategory.Events], Is.EqualTo("https://discord.com/api/webhooks/1/legacy"));

        // Saving editable secrets without a protector must fail closed instead of storing plaintext.
        var previousCurrent = WebhookSecretProtection.Current;
        try
        {
            WebhookSecretProtection.Configure(null);
            var refused = Assert.ThrowsAsync<InvalidOperationException>(async () => await noProtectorService.SaveAsync(legacyLoaded).ConfigureAwait(false));
            Assert.That(refused!.Message, Does.Contain("No webhook secret protector"));
        }
        finally
        {
            WebhookSecretProtection.Configure(previousCurrent);
        }

        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var service = new DiscordConfigurationService(filePath, config, protector);

        legacyLoaded.Webhooks[DiscordChannelCategory.Events] = "https://discord.com/api/webhooks/1/new-secret-webhook";
        legacyLoaded.Bot.Token = "synthetic-bot-token-value";
        await service.SaveAsync(legacyLoaded).ConfigureAwait(false);

        var diskJson = await File.ReadAllTextAsync(filePath).ConfigureAwait(false);
        Assert.That(diskJson, Does.Not.Contain("new-secret-webhook"));
        Assert.That(diskJson, Does.Not.Contain("synthetic-bot-token-value"));
        Assert.That(diskJson, Does.Contain(WebhookSecretProtection.ProtectedPrefix));

        var reloaded = await service.LoadAsync().ConfigureAwait(false);
        Assert.That(reloaded.Webhooks[DiscordChannelCategory.Events], Is.EqualTo("https://discord.com/api/webhooks/1/new-secret-webhook"));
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

    /// <summary>Verifies startup migration encrypts legacy plaintext Discord secrets once, emits one secret-free audit log line, and is idempotent on rerun.</summary>
    [Test]
    public async Task DiscordSecretStartupMigratorEncryptsPlaintextOnceAndIsIdempotentAsync()
    {
        var filePath = Path.Combine(this._tempDir, "appsettings.json");
        const string eventsSecret = "https://discord.example/api/webhooks/111/PLAINTEXT_EVENTS";
        var botSecret = "PLAINTEXT_BOT_" + Guid.NewGuid().ToString("N");
        const string envManagedSecret = "ENV_MANAGED_BOT_OR_WEBHOOK";
        const string alertSecret = "https://discord.example/api/webhooks/222/PLAINTEXT_ALERTS";
        const string bugSecret = "https://discord.example/api/webhooks/333/PLAINTEXT_BUGS";
        await File.WriteAllTextAsync(
            filePath,
            $$"""
            {
              "Discord": {
                "Language": "en",
                "Webhooks": {
                  "Events": "{{eventsSecret}}",
                  "Announcements": "{{envManagedSecret}}"
                },
                "Bot": {
                  "Token": "{{botSecret}}"
                }
              },
              "OtherSection": { "Keep": "value" }
            }
            """).ConfigureAwait(false);

        var config = new ConfigurationBuilder()
            .AddJsonFile(filePath, optional: false, reloadOnChange: false)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Discord:Webhooks:Announcements"] = envManagedSecret,
            })
            .Build();
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        var discordService = new DiscordConfigurationService(filePath, config, protector);

        var persistence = new InMemoryPersistenceContextProvider();
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var alertsRow = ctx.CreateNew<PlugInConfiguration>();
            alertsRow.TypeId = typeof(EventAlertsPlugIn).GUID;
            alertsRow.IsActive = true;
            alertsRow.CustomConfiguration = JsonSerializer.Serialize(new EventAlertsConfiguration
            {
                Enabled = true,
                LeadTimeMinutes = 5,
                DiscordWebhookUrl = alertSecret,
            });

            var bugsRow = ctx.CreateNew<PlugInConfiguration>();
            bugsRow.TypeId = typeof(BugReportsPlugIn).GUID;
            bugsRow.IsActive = true;
            bugsRow.CustomConfiguration = JsonSerializer.Serialize(new BugReportsConfiguration
            {
                AutomaticReports = true,
                DeveloperWebhookUrl = bugSecret,
            });

            var alertsRowSecond = ctx.CreateNew<PlugInConfiguration>();
            alertsRowSecond.TypeId = typeof(EventAlertsPlugIn).GUID;
            alertsRowSecond.IsActive = false;
            alertsRowSecond.CustomConfiguration = JsonSerializer.Serialize(new EventAlertsConfiguration
            {
                Enabled = false,
                LeadTimeMinutes = 10,
                DiscordWebhookUrl = alertSecret,
            });

            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var logger = new CapturingLogger<DiscordSecretStartupMigrator>();
        var strictPersistence = new RequireUncachedWithoutGameConfigProvider(persistence);
        var migrator = new DiscordSecretStartupMigrator(discordService, protector, strictPersistence, logger);

        // First startup migrates all 4 plaintext secrets and logs exactly one secret-free audit record.
        var firstMigrated = await migrator.MigrateOnceAsync().ConfigureAwait(false);
        Assert.That(strictPersistence.LastUseCache, Is.False, "startup migrator must pass useCache: false when gameConfiguration is null");
        Assert.That(
            firstMigrated,
            Is.EquivalentTo(new[]
            {
                "Discord:Webhooks:Events",
                "Discord:Bot:Token",
                "EventAlertsPlugIn.DiscordWebhookUrl",
                "EventAlertsPlugIn.DiscordWebhookUrl",
                "BugReportsPlugIn.DeveloperWebhookUrl",
            }));

        var diskAfterFirst = await File.ReadAllTextAsync(filePath).ConfigureAwait(false);
        Assert.That(diskAfterFirst, Does.Not.Contain(eventsSecret));
        Assert.That(diskAfterFirst, Does.Not.Contain(botSecret));
        Assert.That(diskAfterFirst, Does.Contain(envManagedSecret), "env-managed field must stay untouched");
        Assert.That(diskAfterFirst, Does.Contain("\"Keep\": \"value\""));

        var reloadedDiscord = await discordService.LoadAsync().ConfigureAwait(false);
        Assert.That(reloadedDiscord.Webhooks[DiscordChannelCategory.Events], Is.EqualTo(eventsSecret));
        Assert.That(reloadedDiscord.Bot.Token, Is.EqualTo(botSecret));

        string[] alertJsonsAfterFirst;
        string bugJsonAfterFirst;
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false))
        {
            var rows = (await ctx.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
            alertJsonsAfterFirst = rows.Where(r => r.TypeId == typeof(EventAlertsPlugIn).GUID).Select(r => r.CustomConfiguration!).ToArray();
            bugJsonAfterFirst = rows.First(r => r.TypeId == typeof(BugReportsPlugIn).GUID).CustomConfiguration!;
        }

        Assert.That(alertJsonsAfterFirst, Has.Length.EqualTo(2));
        foreach (var alertJson in alertJsonsAfterFirst)
        {
            Assert.That(alertJson, Does.Not.Contain(alertSecret).And.Contain(WebhookSecretProtection.ProtectedPrefix));
            var storedAlertUrl = JsonDocument.Parse(alertJson).RootElement.GetProperty("DiscordWebhookUrl").GetString();
            Assert.That(protector.Unprotect(storedAlertUrl, WebhookSecretProtection.EventAlertsWebhookContext), Is.EqualTo(alertSecret));
        }

        Assert.That(bugJsonAfterFirst, Does.Not.Contain(bugSecret).And.Contain(WebhookSecretProtection.ProtectedPrefix));
        var storedBugUrl = JsonDocument.Parse(bugJsonAfterFirst).RootElement.GetProperty("DeveloperWebhookUrl").GetString();
        Assert.That(protector.Unprotect(storedBugUrl, WebhookSecretProtection.BugReportsWebhookContext), Is.EqualTo(bugSecret));

        var infoLogs = logger.Entries.Where(e => e.Level == LogLevel.Information).ToList();
        Assert.That(infoLogs, Has.Count.EqualTo(1));
        Assert.That(infoLogs[0].Message, Does.Contain("5").And.Contain("Discord:Webhooks:Events").And.Contain("Discord:Bot:Token").And.Contain("EventAlertsPlugIn.DiscordWebhookUrl").And.Contain("BugReportsPlugIn.DeveloperWebhookUrl"));
        Assert.That(infoLogs[0].Message, Does.Not.Contain(eventsSecret).And.Not.Contain(botSecret).And.Not.Contain(alertSecret).And.Not.Contain(bugSecret));

        // Second startup is a complete no-op: no rewrite, no re-encryption, and no duplicate audit line.
        logger.Entries.Clear();
        var secondMigrated = await migrator.MigrateOnceAsync().ConfigureAwait(false);
        Assert.That(secondMigrated, Is.Empty);
        Assert.That(logger.Entries.Where(e => e.Level == LogLevel.Information), Is.Empty);
        Assert.That(await File.ReadAllTextAsync(filePath).ConfigureAwait(false), Is.EqualTo(diskAfterFirst));
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false))
        {
            var rows = (await ctx.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
            Assert.That(rows.Where(r => r.TypeId == typeof(EventAlertsPlugIn).GUID).Select(r => r.CustomConfiguration!).ToArray(), Is.EqualTo(alertJsonsAfterFirst));
            Assert.That(rows.First(r => r.TypeId == typeof(BugReportsPlugIn).GUID).CustomConfiguration, Is.EqualTo(bugJsonAfterFirst));
        }

        // Unreadable/missing file and missing protector never throw out of startup migration.
        var missingFileService = new DiscordConfigurationService(Path.Combine(this._tempDir, "missing.json"), config, protector);
        var noProtectorMigrator = new DiscordSecretStartupMigrator(missingFileService, null, strictPersistence, new CapturingLogger<DiscordSecretStartupMigrator>());
        var previousCurrent = WebhookSecretProtection.Current;
        try
        {
            WebhookSecretProtection.Configure(null);
            Assert.That(await noProtectorMigrator.MigrateOnceAsync().ConfigureAwait(false), Is.Empty);
        }
        finally
        {
            WebhookSecretProtection.Configure(previousCurrent);
        }
    }

    /// <summary>Verifies a malformed JSON PlugInConfiguration row logs a warning without aborting migration of remaining rows.</summary>
    [Test]
    public async Task DiscordSecretStartupMigratorSkipsMalformedRowAndMigratesRemainingRowsAsync()
    {
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        const string validSecret = "https://discord.example/api/webhooks/999/VALID_ALERT";
        var persistence = new InMemoryPersistenceContextProvider();
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false))
        {
            var badBugRow = ctx.CreateNew<PlugInConfiguration>();
            badBugRow.TypeId = typeof(BugReportsPlugIn).GUID;
            badBugRow.IsActive = true;
            badBugRow.CustomConfiguration = "{not-valid-json";

            var goodAlertRow = ctx.CreateNew<PlugInConfiguration>();
            goodAlertRow.TypeId = typeof(EventAlertsPlugIn).GUID;
            goodAlertRow.IsActive = true;
            goodAlertRow.CustomConfiguration = JsonSerializer.Serialize(new EventAlertsConfiguration { DiscordWebhookUrl = validSecret });

            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var logger = new CapturingLogger<DiscordSecretStartupMigrator>();
        var migrator = new DiscordSecretStartupMigrator(null, protector, new RequireUncachedWithoutGameConfigProvider(persistence), logger);
        var migrated = await migrator.MigrateOnceAsync().ConfigureAwait(false);

        Assert.That(migrated, Is.EqualTo(new[] { "EventAlertsPlugIn.DiscordWebhookUrl" }));
        Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("malformed JSON", StringComparison.OrdinalIgnoreCase)), Is.True);
        using var verifyCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var rows = (await verifyCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
        Assert.That(rows.First(r => r.TypeId == typeof(BugReportsPlugIn).GUID).CustomConfiguration, Is.EqualTo("{not-valid-json"));
        var storedAlert = JsonDocument.Parse(rows.First(r => r.TypeId == typeof(EventAlertsPlugIn).GUID).CustomConfiguration!).RootElement.GetProperty("DiscordWebhookUrl").GetString();
        Assert.That(protector.Unprotect(storedAlert, WebhookSecretProtection.EventAlertsWebhookContext), Is.EqualTo(validSecret));
    }

    private sealed class RequireUncachedWithoutGameConfigProvider(HNMO.Persistence.IPersistenceContextProvider inner) : HNMO.Persistence.IPersistenceContextProvider
    {
        public bool? LastUseCache { get; private set; }

        public HNMO.Persistence.IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public HNMO.Persistence.IContext CreateNewContext() => inner.CreateNewContext();

        public HNMO.Persistence.IContext CreateNewContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public HNMO.Persistence.IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public HNMO.Persistence.IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public HNMO.Persistence.IPlayerContext CreateNewPlayerContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);

        public HNMO.Persistence.IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public HNMO.Persistence.IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public HNMO.Persistence.IContext CreateNewTypedContext(Type editType, bool useCache, HNMO.DataModel.Configuration.GameConfiguration? gameConfiguration = null)
        {
            this.LastUseCache = useCache;
            if (useCache && gameConfiguration is null)
            {
                throw new ArgumentNullException(nameof(gameConfiguration), "When cache should be used, the game configuration must be provided.");
            }

            return inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            this.Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
