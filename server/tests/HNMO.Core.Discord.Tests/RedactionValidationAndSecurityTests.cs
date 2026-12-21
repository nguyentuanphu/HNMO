// <copyright file="RedactionValidationAndSecurityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

/// <summary>
/// Verifies all 16 vectors in <c>redaction-and-validation.json</c> (10 runtime + 6 static) plus
/// OQ-1 SSRF validation, OQ-3 descriptions, OQ-5/OQ-6 localization hygiene, OQ-9 redaction, OQ-10 30s cooldown, and OQ-14 UseBot default.
/// </summary>
[TestFixture]
public sealed class RedactionValidationAndSecurityTests
{
    /// <summary>Executes all 8 bot token parsing vectors.</summary>
    [Test]
    public void BotTokenParsingVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("redaction-and-validation.json");
        var vectors = doc.RootElement.GetProperty("botTokenParsing");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(8));

        foreach (var item in vectors.EnumerateArray())
        {
            var label = item.GetProperty("Label").GetString()!;
            var token = label switch
            {
                "valid-unpadded" => "MTIzNDU2Nzg5MDEyMzQ1Njc4.fake.fake",
                "valid-17-digits" => "MTIzNDU2Nzg5MDEyMzQ1Njc.a.b",
                "too-few-parts" => "only-one-part",
                "two-parts-only" => "MTIzNDU2Nzg5MDEyMzQ1Njc4.second",
                "non-numeric-id" => "bm90LWEtbnVtYmVy.a.b",
                "empty-first-segment" => ".a.b",
                "empty" => string.Empty,
                "null" => null,
                _ => throw new InvalidOperationException(label),
            };

            var expected = item.GetProperty("applicationId").ValueKind == JsonValueKind.Null
                ? (ulong?)null
                : ulong.Parse(item.GetProperty("applicationId").GetString()!, CultureInfo.InvariantCulture);
            Assert.That(DiscordBotToken.GetApplicationId(token), Is.EqualTo(expected), label);
        }
    }

    /// <summary>Executes the invite URL and permissions bitmask vector (8858463312).</summary>
    [Test]
    public void InviteUrlVectorMatchesSpec()
    {
        using var doc = TestSupport.LoadVector("redaction-and-validation.json");
        var v = doc.RootElement.GetProperty("inviteUrlVector");
        var appId = ulong.Parse(v.GetProperty("applicationId").GetString()!, CultureInfo.InvariantCulture);
        Assert.That(DiscordBotToken.RequiredPermissions, Is.EqualTo(v.GetProperty("permissionsBitmask").GetUInt64()));
        Assert.That(DiscordBotToken.CreateInviteUrl(appId), Is.EqualTo(v.GetProperty("url").GetString()));
    }

    /// <summary>Executes account link code rules and OQ-10 shared 30-second cooldown across packet and chat command.</summary>
    [Test]
    public async Task AccountLinkCodeRulesAndOq10CooldownMatchSpecAsync()
    {
        using var doc = TestSupport.LoadVector("redaction-and-validation.json");
        var rules = doc.RootElement.GetProperty("accountLinkCodeRules");
        Assert.That((int)AccountLinkManager.CodeValidity.TotalMinutes, Is.EqualTo(rules.GetProperty("validityMinutes").GetInt32()));
        Assert.That((int)AccountLinkManager.LinkCodeCooldown.TotalSeconds, Is.EqualTo(rules.GetProperty("linkCodeCooldownSeconds").GetInt32()));

        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var accId = Guid.NewGuid();
        var clock = TestSupport.CreateFixedClock();
        var mgr = new AccountLinkManager(() => ctx, clock);
        var chatCmd = new DiscordChatCommandHandler(mgr);
        var playerObj = new object();

        // Packet path generates code; immediate /discord link hits shared 30s cooldown (OQ-10).
        var (firstResult, code) = await mgr.TryCreateCodeWithCooldownAsync(accId, "Hero", playerObj).ConfigureAwait(false);
        Assert.That(firstResult, Is.EqualTo(DiscordLinkCodeResult.Created));
        Assert.That(Regex.IsMatch(code!, "^[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}-[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}$"), Is.True);

        var (tooSoonResult, _) = await chatCmd.ExecuteAsync(accId, "Hero", playerObj, "link", null, DiscordLocalization.ResolveCulture("en")).ConfigureAwait(false);
        Assert.That(tooSoonResult, Is.EqualTo(DiscordLinkCodeResult.TooSoon));

        // Stored hash is uppercase SHA-256 of normalized code, never plaintext.
        var stored = ctx.Links.Single();
        Assert.That(stored.CodeHash, Is.EqualTo(AccountLinkManager.HashNormalizedCode(AccountLinkManager.NormalizeCode(code!))));
        Assert.That(stored.CodeHash, Is.Not.EqualTo(code));

        // Rejected at 10m + 1s.
        clock.Advance(TimeSpan.FromMinutes(10).Add(TimeSpan.FromSeconds(1)));
        Assert.That(await mgr.LinkAsync(code!, "42", "u42").ConfigureAwait(false), Is.Null);

        // Fresh code via chat command after cooldown, accepted lowercase without dash at exact 10m boundary.
        var (chatCreated, chatMessage) = await chatCmd.ExecuteAsync(accId, "Hero", playerObj, "link", null, DiscordLocalization.ResolveCulture("en")).ConfigureAwait(false);
        Assert.That(chatCreated, Is.EqualTo(DiscordLinkCodeResult.Created));
        var codeMatch = Regex.Match(chatMessage, "[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}-[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}");
        Assert.That(codeMatch.Success, Is.True, chatMessage);
        Assert.That(chatMessage, Does.Contain("10 minutes"));
        var normalizedLower = codeMatch.Value.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        clock.Advance(TimeSpan.FromMinutes(10));
        var linked = await mgr.LinkAsync(normalizedLower, "42", "u42").ConfigureAwait(false);
        Assert.That(linked, Is.Not.Null);
        Assert.That(ctx.Links.Single().CodeHash, Is.Null);
        Assert.That(ctx.Links.Single().CodeExpiresAt, Is.Null);
    }

    /// <summary>Executes all 6 static configServiceManagedKeys vectors against real temp JSON + external provider.</summary>
    [Test]
    public async Task ConfigServiceManagedKeysVectorsMatchSpecAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-core-discord-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "appsettings.json");
            await File.WriteAllTextAsync(path, """{"Discord":{"Webhooks":{"Notices":"https://discord.com/api/webhooks/1/old"}}}""").ConfigureAwait(false);

            var config = new ConfigurationBuilder()
                .AddJsonFile(path, optional: false, reloadOnChange: false)
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Discord:Bot:Token"] = "MTIzNDU2Nzg5MDEyMzQ1Njc4.fake.extern",
                    ["Discord:Webhooks:Notices"] = "https://discord.com/api/webhooks/9/extern",
                    ["Discord:EventAnnouncingServerIds:0"] = "0",
                })
                .Build();

            var service = new DiscordConfigurationService(path, config);
            Assert.That(DiscordConfigurationService.GetEnvironmentKey("Bot:Token"), Is.EqualTo("Discord__Bot__Token"));
            Assert.That(service.IsDefinedElsewhere("Bot:Token"), Is.True);
            Assert.That(service.IsDefinedElsewhere("Webhooks:Notices"), Is.True);
            Assert.That(service.IsDefinedElsewhere("EventAnnouncingServerIds"), Is.True);
            Assert.That(service.IsDefinedElsewhere("Webhooks:Events"), Is.False);

            var toSave = new DiscordSettings
            {
                Bot = new DiscordBotSettings { Token = "MTIzNDU2Nzg5MDEyMzQ1Njc4.fake.extern" },
                Webhooks = new Dictionary<DiscordChannelCategory, string>
                {
                    [DiscordChannelCategory.Notices] = "   ",
                    [DiscordChannelCategory.Events] = TestSupport.FakeWebhookUrl,
                },
                EventAnnouncingServerIds = [0, 1],
            };

            await service.SaveAsync(toSave).ConfigureAwait(false);
            var savedText = await File.ReadAllTextAsync(path).ConfigureAwait(false);
            using var savedDoc = JsonDocument.Parse(savedText);
            var discord = savedDoc.RootElement.GetProperty("Discord");

            Assert.That(discord.TryGetProperty("IsNotificationEnabled", out _), Is.False);
            Assert.That(discord.GetProperty("Bot").TryGetProperty("Token", out _), Is.False);
            Assert.That(discord.GetProperty("Bot").TryGetProperty("IsEnabled", out _), Is.False);
            Assert.That(discord.GetProperty("Webhooks").TryGetProperty("Notices", out _), Is.False);
            Assert.That(discord.GetProperty("Webhooks").GetProperty("Events").GetString(), Is.EqualTo(TestSupport.FakeWebhookUrl));
            Assert.That(discord.TryGetProperty("EventAnnouncingServerIds", out _), Is.False);

            // OQ-1: saving an invalid webhook URL throws ArgumentException and redacts it.
            var bad = new DiscordSettings
            {
                Webhooks = new Dictionary<DiscordChannelCategory, string>
                {
                    [DiscordChannelCategory.WorldNews] = "http://evil.example.test/api/webhooks/1/secret",
                },
            };
            var ex = Assert.ThrowsAsync<ArgumentException>(async () => await service.SaveAsync(bad).ConfigureAwait(false));
            Assert.That(ex!.Message, Does.Not.Contain("evil.example.test"));
            Assert.That(ex.Message, Does.Not.Contain("secret"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>Verifies OQ-1 HTTPS + Discord host allowlist + /api/webhooks/ path validation.</summary>
    [TestCase("https://discord.com/api/webhooks/123/abc", true)]
    [TestCase("https://discordapp.com/api/webhooks/123/abc", true)]
    [TestCase("https://ptb.discord.com/api/webhooks/123/abc", true)]
    [TestCase("https://canary.discord.com/api/webhooks/123/abc", true)]
    [TestCase("http://discord.com/api/webhooks/123/abc", false)]
    [TestCase("https://evil.example.test/api/webhooks/123/abc", false)]
    [TestCase("https://discord.com.evil.test/api/webhooks/123/abc", false)]
    [TestCase("https://discord.com/api/v10/users/@me", false)]
    [TestCase("https://user:pass@discord.com/api/webhooks/123/abc", false)]
    [TestCase("https://discord.com:8443/api/webhooks/123/abc", false)]
    [TestCase("https://discord.com/api/webhooks/", false)]
    [TestCase("not-a-uri", false)]
    public void WebhookValidatorEnforcesOq1Allowlist(string url, bool expected)
    {
        Assert.That(DiscordWebhookValidator.IsValid(url), Is.EqualTo(expected));
    }

    /// <summary>Verifies OQ-9 token/webhook redaction, OQ-3 descriptions, OQ-6 no de satellite, and OQ-14 UseBot default.</summary>
    [Test]
    public async Task SecurityRedactionAndLifecycleContractsMatchSpecAsync()
    {
        var fakeBotToken = string.Join('.', new string('A', 24), new string('B', 6), new string('C', 28));
        var raw = $"Failed calling {TestSupport.FakeWebhookUrl} with Authorization: Bot {fakeBotToken} and raw {fakeBotToken}";
        var redacted = DiscordSecretRedactor.Redact(raw, TestSupport.FakeWebhookUrl, fakeBotToken);
        Assert.That(redacted, Does.Not.Contain("fake-webhook-token-value"));
        Assert.That(redacted, Does.Not.Contain(fakeBotToken));
        Assert.That(redacted, Does.Contain(DiscordSecretRedactor.Placeholder));

        // OQ-14: UseBot null auto-enables when token exists; false forces webhook-only.
        Assert.That(new DiscordSettings { UseBot = null, Bot = new DiscordBotSettings { Token = fakeBotToken } }.IsNotificationEnabled, Is.True);
        Assert.That(new DiscordSettings { UseBot = false, Bot = new DiscordBotSettings { Token = fakeBotToken } }.IsNotificationEnabled, Is.False);

        // OQ-3: DiscordIntegration.Description is "Discord Bot" across all 4 realms; SettingsError redacts secrets (OQ-9).
        foreach (var season in new[] { "s6", "s9", "arena", "classic" })
        {
            var cfg = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Discord:Bot:LayoutFile"] = $"missing-{fakeBotToken}.json",
                    ["Discord:Bot:Token"] = fakeBotToken,
                    ["Discord:UseBot"] = "false",
                })
                .Build();
            await using var integration = new DiscordIntegration(cfg.GetSection("Discord"), DiscordRealmProfile.ForSeason(season));
            Assert.That(integration.Description, Is.EqualTo("Discord Bot"));
            await integration.ApplySettingsAsync().ConfigureAwait(false);
            Assert.That(integration.SettingsError, Is.Not.Null);
            Assert.That(integration.SettingsError, Does.Not.Contain(fakeBotToken));
        }

        // OQ-6: No German satellite resource assembly exists for HNMO.Core.Discord (only EN neutral + VI satellite).
        var asmDir = Path.GetDirectoryName(typeof(DiscordLocalization).Assembly.Location)!;
        Assert.That(File.Exists(Path.Combine(asmDir, "de", "HNMO.Core.Discord.resources.dll")), Is.False);
        Assert.That(File.Exists(Path.Combine(asmDir, "vi", "HNMO.Core.Discord.resources.dll")), Is.True);
    }
}
