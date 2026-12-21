// <copyright file="DiscordSecurityHardeningTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Discord;

using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using HNMO.Discord;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests for Discord webhook URL validation, redirect refusal, and secret redaction.
/// </summary>
[TestFixture]
public class DiscordSecurityHardeningTest
{
    /// <summary>
    /// Verifies valid Discord webhook URLs are accepted.
    /// </summary>
    /// <param name="url">A valid synthetic webhook URL.</param>
    [TestCase("https://discord.com/api/webhooks/123456789012345678/fake_webhook-token1")]
    [TestCase("https://discordapp.com/api/webhooks/123456/fake-token")]
    [TestCase("https://ptb.discord.com/api/webhooks/123456/fake-token")]
    [TestCase("https://canary.discord.com/api/webhooks/123456/fake-token?wait=true")]
    [TestCase("https://discord.com/api/webhooks/123456/fake-token?thread_id=999")]
    [TestCase("  https://DISCORD.COM/api/webhooks/123456/fake-token  ")]
    public void TryValidateDiscordWebhookAcceptsAllowedUrls(string url)
    {
        Assert.That(BugReportForwarder.TryValidateDiscordWebhook(url, out var uri), Is.True);
        Assert.That(uri, Is.Not.Null);
        Assert.That(uri!.Scheme, Is.EqualTo(Uri.UriSchemeHttps));
    }

    /// <summary>
    /// Verifies disallowed webhook URLs are rejected.
    /// </summary>
    /// <param name="url">An invalid or unsafe webhook URL.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("http://discord.com/api/webhooks/1/fake")]
    [TestCase("https://evil.example/api/webhooks/1/fake")]
    [TestCase("https://sub.discord.com/api/webhooks/1/fake")]
    [TestCase("https://discord.com.evil.example/api/webhooks/1/fake")]
    [TestCase("https://evil-discord.com/api/webhooks/1/fake")]
    [TestCase("https://127.0.0.1/api/webhooks/1/fake")]
    [TestCase("https://user:pass@discord.com/api/webhooks/1/fake")]
    [TestCase("https://evil.example@discord.com/api/webhooks/1/fake")]
    [TestCase("https://@discord.com/api/webhooks/1/fake")]
    [TestCase("https://discord.com:8443/api/webhooks/1/fake")]
    [TestCase("https://discord.com:443/api/webhooks/1/fake")]
    [TestCase("https://discord.com/api/webhooks/")]
    [TestCase("https://discord.com/api/webhooks/1")]
    [TestCase("https://discord.com/api/webhooks/1/")]
    [TestCase("https://discord.com/api/webhooks//fake")]
    [TestCase("https://discord.com/api/webhooks/1/fake/extra")]
    [TestCase("https://discord.com/api/webhooks/../users/@me")]
    [TestCase("https://discord.com/api/webhooks/1/../2")]
    [TestCase("https://discord.com/api/webhooks/1/%2e%2e")]
    [TestCase("https://discord.com/api/webhooks/1/fake%2fmore")]
    [TestCase("https://discord.com/api/webhooks/1\\fake")]
    [TestCase("https://discord.com/api/webhooks/1/fake#frag")]
    [TestCase("\rhttps://discord.com/api/webhooks/1/fake")]
    [TestCase("https://discord.com/api/webhooks/1/fake\n")]
    [TestCase("\thttps://discord.com/api/webhooks/1/fake")]
    [TestCase("https://discord.com/api/webhooks/1/fake\t")]
    [TestCase("https://discord.com/api/webhooks/1/fake?wait=true\r\n")]
    [TestCase("https://discord.com/api/webhooks/1/fake?thread_id=1\u0007")]
    public void TryValidateDiscordWebhookRejectsDisallowedUrls(string? url)
    {
        Assert.That(BugReportForwarder.TryValidateDiscordWebhook(url, out var uri), Is.False);
        Assert.That(uri, Is.Null);
    }

    /// <summary>
    /// Verifies webhook HTTP clients disable automatic redirects so redirects cannot bypass host validation.
    /// </summary>
    [Test]
    public void WebhookHttpClientsDisableAutoRedirect()
    {
        using var discordClient = DiscordHttpClient.Create();
        var discordHandler = GetInnerHandler(discordClient);
        Assert.That(discordHandler, Is.InstanceOf<HttpClientHandler>());
        Assert.That(((HttpClientHandler)discordHandler!).AllowAutoRedirect, Is.False);

        var forwarderClientField = typeof(BugReportForwarder).GetField("DefaultClient", BindingFlags.Static | BindingFlags.NonPublic);
        var forwarderClient = (HttpClient)forwarderClientField!.GetValue(null)!;
        var forwarderHandler = GetInnerHandler(forwarderClient);
        Assert.That(forwarderHandler, Is.InstanceOf<HttpClientHandler>());
        Assert.That(((HttpClientHandler)forwarderHandler!).AllowAutoRedirect, Is.False);
    }

    /// <summary>
    /// Verifies <see cref="DiscordWebhookSender"/> refuses invalid webhook URLs on construction and single sends.
    /// </summary>
    [Test]
    public void WebhookSenderRejectsInvalidWebhookUrls()
    {
        var invalid = new Uri("https://evil.example/api/webhooks/1/fake");
        using var client = new HttpClient(new ThrowingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var embed = new DiscordEmbed("Title", "Body", 0, DateTime.UtcNow, null);

        Assert.Throws<ArgumentException>(() => _ = new DiscordWebhookSender(invalid, client, NullLogger.Instance, 10));
        Assert.ThrowsAsync<ArgumentException>(async () => await DiscordWebhookSender.PostOnceAsync(invalid, client, [embed], CancellationToken.None).ConfigureAwait(false));
    }

    /// <summary>
    /// Verifies <see cref="DiscordNotifier"/> skips invalid webhook URLs without making outbound requests.
    /// </summary>
    [Test]
    public async Task NotifierSkipsInvalidWebhookUrlsAsync()
    {
        var called = false;
        using var client = new HttpClient(new ThrowingHandler(_ =>
        {
            called = true;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }));
        var settings = new DiscordSettings();
        settings.Webhooks[DiscordChannelCategory.WorldNews] = "https://evil.example/api/webhooks/1/fake-secret";
        await using var notifier = new DiscordNotifier(
            settings,
            client,
            null,
            _ => null,
            _ => ValueTask.FromResult<string?>(null),
            NullLoggerFactory.Instance);

        await notifier.OnGameEventAsync(new BossKilledEvent(0, DateTime.UtcNow, "Hero", "Kundun", "Kalima 7")).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);

        Assert.That(called, Is.False);
    }

    /// <summary>
    /// Verifies <see cref="DiscordSecretRedactor"/> redacts webhook paths, URLs, configured bot tokens, and Discord token patterns.
    /// </summary>
    [Test]
    public void SecretRedactorRedactsWebhooksAndBotTokens()
    {
        const string configuredToken = "custom-configured-bot-secret-value";
        var syntheticBotToken = string.Join('.', "MTIzNDU2Nzg5MDEyMzQ1Njc4", "fake01", "fakehmacvalue" + new string('0', 18));
        var syntheticShortToken = string.Join('.', "MTIzNDU2Nzg5MDEyMzQ1Njc4", "abc", "def");
        const string webhookPath = "/api/webhooks/987654321/fakeWebhookSecretToken";
        const string webhookUrl = "https://discord.com/api/webhooks/987654321/fakeWebhookSecretToken?wait=true";

        var input = $"err={configuredToken} jwt={syntheticBotToken} short={syntheticShortToken} path={webhookPath} url={webhookUrl} hdr=Authorization: Bot otherFakeSecret cls=DiscordConfigurationService.SaveAsync.Test";
        var redacted = DiscordSecretRedactor.Redact(input, configuredToken);

        Assert.That(redacted, Does.Not.Contain(configuredToken));
        Assert.That(redacted, Does.Not.Contain(syntheticBotToken));
        Assert.That(redacted, Does.Not.Contain(syntheticShortToken));
        Assert.That(redacted, Does.Not.Contain("fakeWebhookSecretToken"));
        Assert.That(redacted, Does.Not.Contain("987654321"));
        Assert.That(redacted, Does.Not.Contain("otherFakeSecret"));
        Assert.That(redacted, Does.Contain(DiscordSecretRedactor.Placeholder));
        Assert.That(redacted, Does.Contain("DiscordConfigurationService.SaveAsync.Test"));
    }

    /// <summary>
    /// Verifies <see cref="DiscordIntegration.SendTestMessageAsync"/> redacts webhook secrets in UI errors and logs.
    /// </summary>
    [Test]
    public async Task IntegrationSendTestRedactsWebhookInResultAndLogsAsync()
    {
        const string webhook = "https://discord.com/api/webhooks/555555555/fake-test-webhook-secret";
        var logger = new CapturingLogger<DiscordIntegration>();
        var (integration, _) = await StartIntegrationAsync(
            new Dictionary<string, string?> { ["Discord:Webhooks:WorldNews"] = webhook },
            logger).ConfigureAwait(false);
        await using (integration.ConfigureAwait(false))
        {
            integration.CreateHttpClient = () => new HttpClient(new ThrowingHandler(_ => throw new HttpRequestException($"POST failed for {webhook}")));

            var result = await integration.SendTestMessageAsync(DiscordChannelCategory.WorldNews).ConfigureAwait(false);

            Assert.That(result.Outcome, Is.EqualTo(DiscordTestOutcome.Failed));
            Assert.That(result.Detail, Does.Not.Contain("fake-test-webhook-secret"));
            Assert.That(result.Detail, Does.Contain(DiscordSecretRedactor.Placeholder));
            Assert.That(string.Join("\n", logger.Messages), Does.Not.Contain("fake-test-webhook-secret"));
            Assert.That(string.Join("\n", logger.Messages), Does.Contain(DiscordSecretRedactor.Placeholder));
        }
    }

    /// <summary>
    /// Verifies <see cref="DiscordIntegration.ApplySettingsAsync"/> redacts bot tokens in <see cref="DiscordIntegration.SettingsError"/> and logs.
    /// </summary>
    [Test]
    public async Task IntegrationApplySettingsRedactsBotTokenInErrorAndLogsAsync()
    {
        var fakeBotToken = string.Join('.', "MTIzNDU2Nzg5MDEyMzQ1Njc4", "fake01", "fakehmacvalue" + new string('0', 18));
        var logger = new CapturingLogger<DiscordIntegration>();
        var (integration, _) = await StartIntegrationAsync(
            new Dictionary<string, string?>
            {
                ["Discord:Bot:Token"] = fakeBotToken,
                ["Discord:Bot:LayoutFile"] = $"missing-{fakeBotToken}.json",
            },
            logger).ConfigureAwait(false);
        await using (integration.ConfigureAwait(false))
        {
            Assert.That(integration.SettingsError, Is.Not.Null);
            Assert.That(integration.SettingsError, Does.Not.Contain(fakeBotToken));
            Assert.That(integration.SettingsError, Does.Contain(DiscordSecretRedactor.Placeholder));
            var logged = string.Join("\n", logger.Messages);
            Assert.That(logged, Does.Not.Contain(fakeBotToken));
            Assert.That(logged, Does.Contain(DiscordSecretRedactor.Placeholder));
        }
    }

    /// <summary>
    /// Verifies <see cref="DiscordWebhookSender"/> redacts webhook secrets in error logs when Discord returns 400 or throws.
    /// </summary>
    [Test]
    public async Task WebhookSenderRedactsSecretsInErrorLogsAsync()
    {
        var webhook = new Uri("https://discord.com/api/webhooks/777777777/fake-sender-secret");
        var logger = new CapturingLogger<DiscordWebhookSender>();
        using var client = new HttpClient(new ThrowingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent($"Invalid payload at {webhook}"),
        }));
        await using (var sender = new DiscordWebhookSender(webhook, client, logger, 10))
        {
            sender.Enqueue(new DiscordEmbed("Title", "Body", 0, DateTime.UtcNow, null));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (logger.Messages.Count == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        Assert.That(logger.Messages, Is.Not.Empty);
        var combined = string.Join("\n", logger.Messages);
        Assert.That(combined, Does.Not.Contain("fake-sender-secret"));
        Assert.That(combined, Does.Contain(DiscordSecretRedactor.Placeholder));
    }

    /// <summary>
    /// Verifies JSON-escaped, URL-encoded, versioned webhook paths, quoted/bare auth headers, case-insensitive mfa tokens,
    /// snowflake-gated bot tokens, and standalone extracted webhook token segments.
    /// </summary>
    [Test]
    public void SecretRedactorCoversEncodedVersionedAuthHeadersAndTokenSegments()
    {
        var snowflakeB64 = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("123456789012345678")).TrimEnd('=');
        var syntheticBotToken = string.Join('.', snowflakeB64, "fake02", "hmacPart" + new string('z', 20));
        var syntheticMfaToken = string.Join('.', "MFA", "syntheticMfaBody" + new string('a', 12));
        var bareBotSecret = "syntheticBare" + "1234567890";
        var bearerSecret = "syntheticBearer" + "Value99";
        var basicSecret = "dXNlcjpwYXNz" + "MTIzNDU=";
        var webhookTokenSeg = "segTok_" + "9876543210";
        var webhookUrl = "https://discord.com/api/v10/webhooks/111222333444/" + webhookTokenSeg;
        var jsonEscaped = @"https:\/\/discord.com\/api\/webhooks\/222333444555\/jsonEscapedSecret";
        var jsonEscapedV10 = @"\/api\/v10\/webhooks\/333444555666\/jsonV10Secret";
        var urlEncoded = "https%3A%2F%2Fdiscord.com%2Fapi%2Fwebhooks%2F444555666777%2FurlEncodedSecret";
        var urlEncodedV10 = "%2Fapi%2Fv10%2Fwebhooks%2F555666777888%2FurlV10Secret";
        const string nonSnowflakeDotted = "ConfigurationBuilder.Extensions.DependencyInjectionValueLongEnough";

        var input = string.Join(
            " | ",
            jsonEscaped,
            jsonEscapedV10,
            urlEncoded,
            urlEncodedV10,
            "{\"Authorization\": \"Bot " + syntheticBotToken + "\"}",
            "Authorization: Bearer " + bearerSecret,
            "\"Authorization\":\"Basic " + basicSecret + "\"",
            "Bot " + bareBotSecret,
            syntheticMfaToken,
            "standalone=" + webhookTokenSeg,
            nonSnowflakeDotted,
            "Discord Bot disconnected");

        var redacted = DiscordSecretRedactor.Redact(input, additionalSecrets: DiscordSecretRedactor.ExpandWebhookSecrets([webhookUrl]));

        Assert.That(redacted, Does.Not.Contain("jsonEscapedSecret"));
        Assert.That(redacted, Does.Not.Contain("jsonV10Secret"));
        Assert.That(redacted, Does.Not.Contain("urlEncodedSecret"));
        Assert.That(redacted, Does.Not.Contain("urlV10Secret"));
        Assert.That(redacted, Does.Not.Contain(syntheticBotToken));
        Assert.That(redacted, Does.Not.Contain(bearerSecret));
        Assert.That(redacted, Does.Not.Contain(basicSecret));
        Assert.That(redacted, Does.Not.Contain(bareBotSecret));
        Assert.That(redacted, Does.Not.Contain(syntheticMfaToken));
        Assert.That(redacted, Does.Not.Contain(webhookTokenSeg));
        Assert.That(redacted, Does.Contain(nonSnowflakeDotted));
        Assert.That(redacted, Does.Contain("Discord Bot disconnected"));
    }

    /// <summary>
    /// Verifies <see cref="DiscordSecretRedactor.FormatException"/> walks all inner exceptions of an <see cref="AggregateException"/>
    /// and guards against cycles.
    /// </summary>
    [Test]
    public void SecretRedactorFormatsAggregateExceptionAndHandlesCycles()
    {
        var tokenA = "aggSecret" + "TokenAlpha";
        var tokenB = "aggSecret" + "TokenBeta";
        var ex1 = new InvalidOperationException("Failed with /api/webhooks/111111111/" + tokenA);
        var ex2 = new InvalidOperationException("Failed with /api/v10/webhooks/222222222/" + tokenB);
        var aggregate = new AggregateException("Outer", ex1, ex2);

        var formatted = DiscordSecretRedactor.FormatException(aggregate);

        Assert.That(formatted, Does.Not.Contain(tokenA));
        Assert.That(formatted, Does.Not.Contain(tokenB));
        Assert.That(formatted, Does.Contain(DiscordSecretRedactor.Placeholder));

        var cyclic = new InvalidOperationException("Cycle with /api/webhooks/333333333/" + tokenA);
        typeof(Exception).GetField("_innerException", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cyclic, cyclic);
        var cyclicFormatted = DiscordSecretRedactor.FormatException(cyclic);
        Assert.That(cyclicFormatted, Does.Not.Contain(tokenA));
        Assert.That(cyclicFormatted, Does.Contain(nameof(InvalidOperationException)));
    }

    /// <summary>
    /// Verifies regex timeout fails closed to <see cref="DiscordSecretRedactor.Placeholder"/>
    /// and adversarial long input completes quickly without catastrophic backtracking.
    /// </summary>
    [Test]
    public void SecretRedactorHandlesTimeoutFailClosedAndAdversarialInputFast()
    {
        var timedOut = DiscordSecretRedactor.ApplyPatternsFailClosed(
            "sensitive-input",
            _ => throw new System.Text.RegularExpressions.RegexMatchTimeoutException("input", "pattern", TimeSpan.FromMilliseconds(250)));
        Assert.That(timedOut, Is.EqualTo(DiscordSecretRedactor.Placeholder));

        var adversarial = string.Concat(Enumerable.Repeat("https://a", 8000)) + "/api/webhooks/123456789/advSecret" + new string('.', 200);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = DiscordSecretRedactor.Redact(adversarial);
        sw.Stop();

        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
        Assert.That(result, Does.Not.Contain("advSecret"));
    }

    /// <summary>
    /// Verifies HTTP 400 body reads in <see cref="DiscordWebhookSender"/> are capped at 16 KiB and redacted before logging.
    /// </summary>
    [Test]
    public async Task WebhookSenderCapsHttp400BodyAndRedactsSecretAsync()
    {
        const string webhookSecret = "cappedSenderSecretToken";
        const string trailingSecret = "beyondSixteenKiBSecret";
        var webhook = new Uri($"https://discord.com/api/webhooks/777777777/{webhookSecret}");
        var logger = new CapturingLogger<DiscordWebhookSender>();
        var largeBody = $"prefix {webhookSecret} " + new string('x', 20 * 1024) + $" {trailingSecret}";
        using var client = new HttpClient(new ThrowingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(largeBody),
        }));
        await using (var sender = new DiscordWebhookSender(webhook, client, logger, 10))
        {
            sender.Enqueue(new DiscordEmbed("Title", "Body", 0, DateTime.UtcNow, null));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (logger.Messages.Count == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        Assert.That(logger.Messages, Is.Not.Empty);
        var logged = string.Join("\n", logger.Messages);
        Assert.That(logged, Does.Not.Contain(webhookSecret));
        Assert.That(logged, Does.Not.Contain(trailingSecret));
        Assert.That(logged, Does.Contain("truncated"));
        Assert.That(logged.Length, Is.LessThan(18 * 1024));
    }

    /// <summary>
    /// Verifies <see cref="BugReportForwarder.SendAsync"/> redacts webhook URLs and tokens from exception messages.
    /// </summary>
    [Test]
    public async Task BugReportForwarderRedactsExceptionMessageAsync()
    {
        const string secretSegment = "bugReportSecretToken123";
        var webhookUrl = $"https://discord.com/api/webhooks/888888888/{secretSegment}";
        var report = new BugReport
        {
            Id = "r1",
            CreatedUtc = DateTime.UtcNow,
            Category = "bug",
            Server = "s6",
            Place = "Lorencia",
            Character = "Hero",
            Text = "desc",
            Info = "info",
            Status = BugReportStatus.New,
        };
        using var client = new HttpClient(new ThrowingHandler(_ => throw new HttpRequestException($"POST {webhookUrl} failed ({secretSegment})")));

        var (ok, error) = await BugReportForwarder.SendAsync(webhookUrl, report, "test", false, client).ConfigureAwait(false);

        Assert.That(ok, Is.False);
        Assert.That(error, Is.Not.Null);
        Assert.That(error, Does.Not.Contain(secretSegment));
        Assert.That(error, Does.Contain(DiscordSecretRedactor.Placeholder));
    }

    /// <summary>
    /// Verifies <see cref="DiscordMessageQueue"/>, <see cref="HNMO.Discord.ChatBridge.DiscordChatQueue"/>,
    /// <see cref="DiscordBackgroundQueue"/>, and <see cref="HNMO.Discord.Provisioning.DiscordServerProvisioner"/>
    /// redact exceptions instead of logging raw exception objects.
    /// </summary>
    [Test]
    public async Task DiscordQueuesAndProvisionerRedactExceptionsAsync()
    {
        const string secret = "queueProvisionSecret99";
        var leakedUrl = $"https://discord.com/api/webhooks/999999999/{secret}";

        var msgLogger = new CapturingLogger<ThrowingMessageQueue>();
        await using (var msgQueue = new ThrowingMessageQueue(msgLogger, new InvalidOperationException($"Boom {leakedUrl}")))
        {
            msgQueue.Enqueue(new DiscordEmbed("T", "B", 0, DateTime.UtcNow, null));
            await WaitForLogAsync(msgLogger.Messages).ConfigureAwait(false);
        }

        Assert.That(string.Join("\n", msgLogger.Messages), Does.Not.Contain(secret));

        var chatLogger = new CapturingLogger<HNMO.Discord.ChatBridge.DiscordChatQueue>();
        var messenger = new Mock<HNMO.Discord.ChatBridge.IDiscordChatMessenger>();
        messenger.Setup(m => m.SendTextAsync(It.IsAny<ulong>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException($"Chat boom {leakedUrl}"));
        await using (var chatQueue = new HNMO.Discord.ChatBridge.DiscordChatQueue(1, messenger.Object, chatLogger, 10))
        {
            chatQueue.Enqueue("hello");
            await WaitForLogAsync(chatLogger.Messages).ConfigureAwait(false);
        }

        Assert.That(string.Join("\n", chatLogger.Messages), Does.Not.Contain(secret));

        var bgLogger = new CapturingLogger<DiscordBackgroundQueue>();
        await using (var bgQueue = new DiscordBackgroundQueue(bgLogger))
        {
            bgQueue.Enqueue(_ => Task.FromException(new InvalidOperationException($"Bg boom {leakedUrl}")));
            await WaitForLogAsync(bgLogger.Messages).ConfigureAwait(false);
        }

        Assert.That(string.Join("\n", bgLogger.Messages), Does.Not.Contain(secret));

        var provLogger = new CapturingLogger<HNMO.Discord.Provisioning.DiscordServerProvisioner>();
        var server = new Mock<HNMO.Discord.Provisioning.IDiscordServer>();
        server.Setup(s => s.GetRoles()).Returns([]);
        server.Setup(s => s.GetChannels()).Returns([]);
        server.Setup(s => s.CreateRoleAsync(It.IsAny<HNMO.Discord.Provisioning.DiscordRoleLayout>()))
            .ThrowsAsync(new InvalidOperationException($"Role boom {leakedUrl}"));
        var layout = new HNMO.Discord.Provisioning.DiscordServerLayout
        {
            Roles = [new HNMO.Discord.Provisioning.DiscordRoleLayout { Key = "gm", Name = "GM" }],
        };
        var provResult = await new HNMO.Discord.Provisioning.DiscordServerProvisioner(provLogger).ProvisionAsync(server.Object, layout).ConfigureAwait(false);
        Assert.That(string.Join("\n", provLogger.Messages), Does.Not.Contain(secret));
        Assert.That(provResult.Failed.Single().Reason, Does.Not.Contain(secret));
    }

    private static async Task WaitForLogAsync(List<string> messages)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (messages.Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class ThrowingMessageQueue(ILogger logger, Exception toThrow) : DiscordMessageQueue(logger, 4)
    {
        protected override Task SendAsync(IReadOnlyList<DiscordEmbed> embeds, CancellationToken cancellationToken)
            => Task.FromException(toThrow);
    }

    private static HttpMessageHandler? GetInnerHandler(HttpClient client)
    {
        var field = typeof(HttpMessageInvoker).GetField("_handler", BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(client) as HttpMessageHandler;
    }

    private static async Task<(DiscordIntegration Integration, IConfigurationRoot Configuration)> StartIntegrationAsync(
        Dictionary<string, string?> values,
        ILogger<DiscordIntegration> logger)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(new List<IManageableServer>());
        var services = new ServiceCollection()
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton(logger)
            .AddSingleton(serverProvider.Object)
            .AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider())
            .AddSingleton(Mock.Of<IFriendServer>())
            .AddSingleton(Mock.Of<IGuildServer>())
            .AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null))
            .AddDiscordIntegration(configuration.GetSection(DiscordSettings.SectionName), () => TimeZoneInfo.Utc)
            .BuildServiceProvider();
        var integration = services.GetRequiredService<DiscordIntegration>();
        await ((IHostedService)integration).StartAsync(CancellationToken.None).ConfigureAwait(false);
        return (integration, configuration);
    }

    private sealed class ThrowingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var entry = formatter(state, exception);
            if (exception is not null)
            {
                entry += " | " + exception;
            }

            this.Messages.Add(entry);
        }
    }
}
