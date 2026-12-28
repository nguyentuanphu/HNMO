// <copyright file="DiscordBatch3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using HNMO.Discord;
using HNMO.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>Unit tests for <see cref="HNMO.Discord"/> Batch 3 (localization, event formatting, integration/bot lifecycle, DI).</summary>
[TestFixture]
public sealed class DiscordBatch3Tests
{
    /// <summary>Verifies <see cref="DiscordTextCatalog"/> EN, VI, and unknown-culture fallback (§3.5, §6).</summary>
    [Test]
    public void TextCatalogSupportsEnViAndFallback()
    {
        Assert.That(DiscordTextCatalog.IsVietnamese("vi"), Is.True);
        Assert.That(DiscordTextCatalog.IsVietnamese("en"), Is.False);
        Assert.That(DiscordTextCatalog.IsVietnamese("xx-invalid"), Is.False);

        Assert.That(DiscordTextCatalog.Get("CastleSiege_Title", "en"), Is.EqualTo("Castle Siege"));
        Assert.That(DiscordTextCatalog.Get("CastleSiege_Title", "vi"), Is.EqualTo("Công thành chiến"));
        Assert.That(DiscordTextCatalog.Get("ItemDropped_Title", "vi"), Is.EqualTo("Vật phẩm hiếm"));
        Assert.That(DiscordTextCatalog.Get("CastleSiege_Title", "de"), Is.EqualTo("Castle Siege"));
    }

    /// <summary>Verifies <see cref="DiscordGameEventFormatter"/> formats and filters all event types (§3.4, §5.2).</summary>
    [Test]
    public void GameEventFormatterCoversAllContractEvents()
    {
        var settings = new DiscordSettings
        {
            Language = "en",
            EventAnnouncingServerIds = [1],
        };
        var realm = new DiscordRealmContext("s9");
        var formatter = new DiscordGameEventFormatter(settings, realm, new DiscordEventDeduplicator(), id => $"Sub-{id}");
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(formatter.TryFormat(new MiniGameEntranceOpenedEvent(2, now, "BC", 15, 100, TimeSpan.FromMinutes(5))), Is.Null);
        var bc = formatter.TryFormat(new MiniGameEntranceOpenedEvent(1, now, "BC", 15, 100, TimeSpan.FromMinutes(5)));
        Assert.That(bc, Is.Not.Null);
        Assert.That(bc!.Value.Category, Is.EqualTo(DiscordChannelCategory.Events));
        Assert.That(bc.Value.Embed.Footer, Is.EqualTo("[S9] Server: Sub-1"));
        Assert.That(formatter.TryFormat(new MiniGameEntranceOpenedEvent(1, now, "BC", 15, 100, TimeSpan.FromMinutes(5))), Is.Null);

        Assert.That(formatter.TryFormat(new MiniGameStartedEvent(1, now, "BC", 5)), Is.Null);
        Assert.That(formatter.TryFormat(new MiniGameEndedEvent(1, now, "BC", null)), Is.Null);
        Assert.That(formatter.TryFormat(new MiniGameEndedEvent(1, now, "BC", "Hero*"))!.Value.Embed.Description, Does.Contain("Hero\\*"));

        Assert.That(formatter.TryFormat(new InvasionStartedEvent(1, now, "Red Dragon", "Lorencia"))!.Value.Category, Is.EqualTo(DiscordChannelCategory.Events));
        Assert.That(formatter.TryFormat(new InvasionEndedEvent(1, now, "Red Dragon"))!.Value.Category, Is.EqualTo(DiscordChannelCategory.Events));

        Assert.That(formatter.TryFormat(new CastleSiegeStateChangedEvent(0, now, "RegisterGuild", null))!.Value.Embed.Description, Does.Contain(":f>"));
        Assert.That(formatter.TryFormat(new CastleSiegeStateChangedEvent(0, now, "End", "Alpha"))!.Value.Embed.Description, Does.Contain("Alpha"));
        Assert.That(formatter.TryFormat(new CastleSiegeStateChangedEvent(0, now, "Unknown", null)), Is.Null);

        Assert.That(formatter.TryFormat(new MonsterItemDroppedEvent(1, now, "Jewel of Bless", "Budge Dragon", "Lorencia", "Hero"))!.Value.Embed.Color, Is.EqualTo(DiscordColors.SuccessGreen));
        Assert.That(formatter.TryFormat(new BossKilledEvent(1, now, "Hero", "Kundun", "Kalima"))!.Value.Embed.Color, Is.EqualTo(DiscordColors.DangerRed));
        Assert.That(formatter.TryFormat(new CharacterLevelMilestoneEvent(1, now, "Hero", "DW", 400, false))!.Value.Embed.Color, Is.EqualTo(DiscordColors.MilestoneGold));
        Assert.That(formatter.TryFormat(new WorldBossAnnouncedEvent(2, now, "Selupan", "Raklion", 10, 20, false, now.AddMinutes(5)))!.Value.Category, Is.EqualTo(DiscordChannelCategory.Events));
        Assert.That(formatter.TryFormat(new CommunityHighlightEvent(2, now, "RareDrop", "EN", "VI", null, null))!.Value.Embed.Color, Is.EqualTo(DiscordColors.SuccessGreen));
        Assert.That(formatter.TryFormat(new GlobalNoticeEvent(1, now, "!Hello world", default))!.Value.Embed.Color, Is.EqualTo(DiscordColors.NoticePurple));
    }

    /// <summary>Verifies <see cref="DiscordIntegration"/> and <see cref="DiscordServiceCollectionExtensions.AddDiscordIntegration"/> (§2.2).</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task IntegrationLifecycleAndDiRegistrationMatchContract()
    {
        var cfg = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDiscordIntegration(cfg, "arena");

        await using var sp = services.BuildServiceProvider();
        var integration = sp.GetRequiredService<DiscordIntegration>();
        Assert.That(integration.Id, Is.EqualTo(0));
        Assert.That(integration.ConfigurationId, Is.EqualTo(Guid.Empty));
        Assert.That(integration.Type, Is.EqualTo(ServerType.Discord));
        Assert.That(integration.MaximumConnections, Is.EqualTo(int.MaxValue));
        Assert.That(integration.Description, Is.EqualTo("Discord Bot"));
        Assert.That(sp.GetServices<IManageableServer>(), Has.Some.SameAs(integration));
        Assert.That(sp.GetServices<IGameEventListener>(), Has.Some.SameAs(integration));

        await integration.StartAsync().ConfigureAwait(false);
        Assert.That(integration.ServerState, Is.EqualTo(ServerState.Started));
        Assert.That((await integration.SendTestMessageAsync(DiscordChannelCategory.Events).ConfigureAwait(false)).Outcome, Is.EqualTo(DiscordTestOutcome.NoChannel));
        await integration.ShutdownAsync().ConfigureAwait(false);
        Assert.That(integration.ServerState, Is.EqualTo(ServerState.Stopped));
    }
}
