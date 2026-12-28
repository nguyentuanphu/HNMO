// <copyright file="DiscordCoreUnitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using HNMO.Discord;
using HNMO.Discord.Provisioning;
using NUnit.Framework;

/// <summary>Unit tests for <see cref="HNMO.Discord"/> Batch 1 contracts.</summary>
[TestFixture]
public sealed class DiscordCoreUnitTests
{
    /// <summary>Verifies <see cref="DiscordSettings"/> bounds and computed flags (§2.1).</summary>
    [Test]
    public void SettingsBoundsAndFlagsMatchSpec()
    {
        var settings = new DiscordSettings
        {
            MaximumQueuedMessages = 0,
            Bot =
            {
                Token = "   ",
                StatusUpdateInterval = TimeSpan.Zero,
                ChatBridge =
                {
                    MaximumMessageLength = -5,
                    MaximumMessagesPerMinute = 0,
                },
            },
        };

        Assert.That(settings.MaximumQueuedMessages, Is.EqualTo(1));
        Assert.That(settings.Bot.IsEnabled, Is.False);
        Assert.That(settings.IsNotificationEnabled, Is.False);
        Assert.That(settings.Bot.StatusUpdateInterval, Is.EqualTo(TimeSpan.FromMinutes(1)));
        Assert.That(settings.Bot.ChatBridge.MaximumMessageLength, Is.EqualTo(1));
        Assert.That(settings.Bot.ChatBridge.MaximumMessagesPerMinute, Is.EqualTo(1));

        settings.Bot.Token = "MTIzNDU2Nzg5MDEyMzQ1Njc4.fake.fake";
        Assert.That(settings.Bot.IsEnabled, Is.True);
        Assert.That(settings.IsNotificationEnabled, Is.True);

        settings.UseBot = false;
        Assert.That(settings.IsNotificationEnabled, Is.False);

        settings.Webhooks[DiscordChannelCategory.Events] = "https://discord.com/api/webhooks/1/abc";
        Assert.That(settings.IsNotificationEnabled, Is.True);
    }

    /// <summary>Verifies <see cref="DiscordBotToken"/> parsing and invite URL permissions bitmask (§5.5).</summary>
    [Test]
    public void BotTokenAndInviteUrlMatchSpec()
    {
        Assert.That(DiscordBotToken.GetApplicationId("MTIzNDU2Nzg5MDEyMzQ1Njc4.fake.fake"), Is.EqualTo(123456789012345678UL));
        Assert.That(DiscordBotToken.GetApplicationId("bad.token"), Is.Null);
        Assert.That(DiscordBotToken.GetApplicationId("not-base64!.a.b"), Is.Null);
        Assert.That(DiscordBotToken.GetApplicationId(null), Is.Null);

        var url = DiscordBotToken.CreateInviteUrl(123456789012345678UL);
        Assert.That(url, Is.EqualTo("https://discord.com/oauth2/authorize?client_id=123456789012345678&scope=bot+applications.commands&permissions=8858463312"));
    }

    /// <summary>Verifies <see cref="DiscordWebhookValidator"/> SSRF allowlist and secret redaction (§8.1, §8.2).</summary>
    [Test]
    public void WebhookValidatorAndRedactionWork()
    {
        Assert.That(DiscordWebhookValidator.IsValidWebhookUrl("https://discord.com/api/webhooks/123/secret"), Is.True);
        Assert.That(DiscordWebhookValidator.IsValidWebhookUrl("https://ptb.discord.com/api/webhooks/123/secret"), Is.True);
        Assert.That(DiscordWebhookValidator.IsValidWebhookUrl("https://canary.discord.com/api/webhooks/123/secret"), Is.True);
        Assert.That(DiscordWebhookValidator.IsValidWebhookUrl("https://discordapp.com/api/webhooks/123/secret"), Is.True);
        Assert.That(DiscordWebhookValidator.IsValidWebhookUrl("http://discord.com/api/webhooks/123/secret"), Is.False);
        Assert.That(DiscordWebhookValidator.IsValidWebhookUrl("https://evil.example/api/webhooks/123/secret"), Is.False);
        Assert.That(DiscordWebhookValidator.IsValidWebhookUrl("https://discord.com/api/other/123/secret"), Is.False);

        var redacted = DiscordWebhookValidator.RedactSecrets(
            "POST https://discord.com/api/webhooks/1/tok failed with token abc.def.ghi",
            ["https://discord.com/api/webhooks/1/tok", "abc.def.ghi"]);
        Assert.That(redacted, Is.EqualTo("POST [REDACTED] failed with token [REDACTED]"));
    }

    /// <summary>Verifies <see cref="DiscordFormatting"/> escaping, footers, truncation, and chat sanitization (§5.3, §5.8).</summary>
    [Test]
    public void FormattingAndChatSanitizationMatchSpec()
    {
        Assert.That(DiscordFormatting.EscapeMarkdown(@"*a_b~c`d|e>f[g]h(i)#j\k"), Is.EqualTo(@"\*a\_b\~c\`d\|e\>f\[g\]h\(i\)\#j\\k"));
        Assert.That(DiscordFormatting.TruncateWithEllipsis("abcdef", 4), Is.EqualTo("abc…"));
        Assert.That(DiscordFormatting.BuildFooter(string.Empty, "Sub-1"), Is.EqualTo("Server: Sub-1"));
        Assert.That(DiscordFormatting.BuildFooter("S9", null), Is.EqualTo("S9"));
        Assert.That(DiscordFormatting.BuildFooter("S9", "Sub-1"), Is.EqualTo("[S9] Server: Sub-1"));
        Assert.That(DiscordFormatting.FormatBridgedSender("LongCharacterName"), Is.EqualTo("@LongChara"));
        Assert.That(DiscordFormatting.ToDiscordChatLine("Hero*", "hi _all_"), Is.EqualTo("**Hero\\***: hi \\_all\\_"));

        var cleaned = DiscordFormatting.ToGameChatText("Hello <@12345> @everyone <:wave:999>  **world**\n!", 25);
        Assert.That(cleaned, Is.EqualTo("Hello :wave: world !"));
    }

    /// <summary>Verifies <see cref="DiscordServerLayout"/> loads embedded DefaultLayout.json (§3.2).</summary>
    [Test]
    public void DefaultLayoutLoadsWithExpectedRolesAndCategories()
    {
        var layout = DiscordServerLayout.LoadDefault();
        Assert.That(layout.Roles.Select(r => r.Key), Is.EqualTo(new[] { "gm", "linked" }));
        Assert.That(layout.Categories.Select(c => c.Key), Is.EqualTo(new[] { "info", "community", "guilds", "staff" }));

        var staff = layout.Categories.Single(c => c.Key == "staff");
        Assert.That(staff.VisibleTo, Is.EqualTo(new[] { "gm" }));
        Assert.That(staff.Channels.Select(ch => ch.Key), Is.EqualTo(new[] { "staff-alerts", "gm-commands" }));
    }

    /// <summary>Verifies <see cref="DiscordRealmContext"/> across all 4 realms (§5.12).</summary>
    [Test]
    public void RealmContextMatchesMultiRealmTable()
    {
        var s6 = new DiscordRealmContext(null);
        Assert.That(s6.BindingProvider, Is.EqualTo("discord"));
        Assert.That(s6.BotDescription, Is.EqualTo("Discord Bot"));
        Assert.That(s6.FormatStatusTitle("Server status"), Is.EqualTo("Server status"));

        var s9 = new DiscordRealmContext("s9");
        Assert.That(s9.BindingProvider, Is.EqualTo("discord:s9"));
        Assert.That(s9.BotDescription, Is.EqualTo("Discord Bot [S9]"));
        Assert.That(s9.FormatStatusTitle("Server status"), Is.EqualTo("Server status [S9]"));

        var arena = new DiscordRealmContext("arena");
        Assert.That(arena.BindingProvider, Is.EqualTo("discord:arena"));
        Assert.That(arena.BotDescription, Is.EqualTo("Discord Bot [Arena]"));

        var classic = new DiscordRealmContext("classic");
        Assert.That(classic.BindingProvider, Is.EqualTo("discord:classic"));
        Assert.That(classic.BotDescription, Is.EqualTo("Discord Bot [Classic]"));

        Assert.Throws<ArgumentException>(() => _ = new DiscordRealmContext("unknown"));
    }
}
