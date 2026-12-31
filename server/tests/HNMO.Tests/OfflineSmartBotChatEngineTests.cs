// <copyright file="OfflineSmartBotChatEngineTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using HNMO.GameLogic.Bots;
using ChatContext = HNMO.GameLogic.Bots.OfflineSmartBotChatEngine.ChatContext;
using Language = HNMO.GameLogic.Bots.OfflineSmartBotChatEngine.Language;
using Options = HNMO.GameLogic.Bots.OfflineSmartBotChatEngine.Options;
using Persona = HNMO.GameLogic.Bots.OfflineSmartBotChatEngine.Persona;
using SuppressionReason = HNMO.GameLogic.Bots.OfflineSmartBotChatEngine.SuppressionReason;
using Trigger = HNMO.GameLogic.Bots.OfflineSmartBotChatEngine.Trigger;

/// <summary>
/// Unit tests for <see cref="OfflineSmartBotChatEngine"/>.
/// </summary>
[TestFixture]
public sealed class OfflineSmartBotChatEngineTests
{
    private static readonly string[] PersonaKeys = ["friendly", "merchant", "veteran", "grumpy"];
    private static readonly string[] TriggerKeys = ["item_plus_15", "boss_kill", "new_player_join", "pk_reaction", "market_chatter"];
    private static readonly string[] LanguageKeys = ["vi", "en"];

    /// <summary>
    /// Verifies that all 4 personas x 5 triggers x 2 languages parse and emit distinct, non-empty, token-resolved messages.
    /// </summary>
    /// <param name="personaKey">The persona identifier.</param>
    /// <param name="triggerKey">The trigger identifier.</param>
    /// <param name="languageKey">The language identifier.</param>
    [Test]
    public void TryGenerateChat_AllPersonasTriggersAndLanguages_EmitsValidMessages(
        [ValueSource(nameof(PersonaKeys))] string personaKey,
        [ValueSource(nameof(TriggerKeys))] string triggerKey,
        [ValueSource(nameof(LanguageKeys))] string languageKey)
    {
        Assert.That(OfflineSmartBotChatEngine.TryParsePersona(personaKey, out var persona), Is.True);
        Assert.That(OfflineSmartBotChatEngine.TryParseTrigger(triggerKey, out var trigger), Is.True);
        Assert.That(OfflineSmartBotChatEngine.TryParseLanguage(languageKey, out var language), Is.True);

        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero));
        var engine = new OfflineSmartBotChatEngine(
            new Options
            {
                PerBotCooldown = TimeSpan.Zero,
                GlobalCooldown = TimeSpan.Zero,
                MaxMessagesPerBotPerWindow = 100,
                MaxGlobalMessagesPerWindow = 100,
                EnabledByDefault = true,
            },
            clock);

        var context = new ChatContext(
            PlayerName: "DarkKnight01",
            ItemName: "Wing of Angel",
            BossName: "Kundun",
            MapName: "Kalima");

        var result = engine.TryGenerateChat("bot-1", persona, trigger, language, context, seed: 7);

        Assert.Multiple(() =>
        {
            Assert.That(result.Emitted, Is.True);
            Assert.That(result.SuppressionReason, Is.EqualTo(SuppressionReason.None));
            Assert.That(result.Message, Is.Not.Null.And.Not.Empty);
            Assert.That(result.Message, Does.Not.Contain("{"));
            Assert.That(result.Message, Does.Not.Contain("}"));
            Assert.That(result.Persona, Is.EqualTo(persona));
            Assert.That(result.Trigger, Is.EqualTo(trigger));
            Assert.That(result.Language, Is.EqualTo(language));
        });
    }

    /// <summary>
    /// Verifies that the same seed and state produce identical output while different seeds vary naturally.
    /// </summary>
    [Test]
    public void TryGenerateChat_DeterministicSeed_ReproducesAndVariesNaturally()
    {
        var clockA = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 1, 0, 0, TimeSpan.Zero));
        var clockB = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 1, 0, 0, TimeSpan.Zero));
        var options = new Options
        {
            PerBotCooldown = TimeSpan.Zero,
            GlobalCooldown = TimeSpan.Zero,
            MaxMessagesPerBotPerWindow = 100,
            MaxGlobalMessagesPerWindow = 100,
            EnabledByDefault = true,
        };

        var engineA = new OfflineSmartBotChatEngine(options, clockA);
        var engineB = new OfflineSmartBotChatEngine(options, clockB);
        var context = new ChatContext("Hero", "Dragon Blade", "Selupan", "Raklion");

        var first = engineA.TryGenerateChat("bot-alpha", Persona.Friendly, Trigger.ItemPlus15, Language.En, context, seed: 42);
        var second = engineB.TryGenerateChat("bot-alpha", Persona.Friendly, Trigger.ItemPlus15, Language.En, context, seed: 42);

        Assert.That(first.Message, Is.EqualTo(second.Message));

        var distinctMessages = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 0; seed < 20; seed++)
        {
            var sample = engineA.TryGenerateChat("bot-alpha", Persona.Friendly, Trigger.ItemPlus15, Language.En, context, seed: seed);
            Assert.That(sample.Emitted, Is.True);
            distinctMessages.Add(sample.Message);
        }

        Assert.That(distinctMessages.Count, Is.GreaterThan(1));
    }

    /// <summary>
    /// Verifies strict per-bot cooldown and sliding-window cap enforcement and recovery after time advances.
    /// </summary>
    [Test]
    public void TryGenerateChat_PerBotRateLimiter_EnforcesAndRecovers()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 2, 0, 0, TimeSpan.Zero));
        var engine = new OfflineSmartBotChatEngine(
            new Options
            {
                PerBotCooldown = TimeSpan.FromSeconds(10),
                MaxMessagesPerBotPerWindow = 2,
                PerBotWindow = TimeSpan.FromSeconds(60),
                GlobalCooldown = TimeSpan.Zero,
                MaxGlobalMessagesPerWindow = 50,
                EnabledByDefault = true,
            },
            clock);

        var ctx = new ChatContext(PlayerName: "Hero", ItemName: "Dragon Blade", BossName: "Kundun", MapName: "Devias");
        var first = engine.TryGenerateChat("bot-1", Persona.Merchant, Trigger.MarketChatter, Language.Vi, ctx, seed: 1);
        var blockedByCooldown = engine.TryGenerateChat("bot-1", Persona.Merchant, Trigger.MarketChatter, Language.Vi, ctx, seed: 1);

        Assert.Multiple(() =>
        {
            Assert.That(first.Emitted, Is.True);
            Assert.That(blockedByCooldown.Emitted, Is.False);
            Assert.That(blockedByCooldown.SuppressionReason, Is.EqualTo(SuppressionReason.PerBotCooldown));
        });

        clock.Advance(TimeSpan.FromSeconds(10));
        var second = engine.TryGenerateChat("bot-1", Persona.Merchant, Trigger.MarketChatter, Language.Vi, ctx, seed: 2);
        Assert.That(second.Emitted, Is.True);

        // Cooldown passes, but per-bot window cap (2 in 60s) should block the 3rd message.
        clock.Advance(TimeSpan.FromSeconds(15));
        var blockedByWindow = engine.TryGenerateChat("bot-1", Persona.Merchant, Trigger.MarketChatter, Language.Vi, ctx, seed: 3);
        Assert.Multiple(() =>
        {
            Assert.That(blockedByWindow.Emitted, Is.False);
            Assert.That(blockedByWindow.SuppressionReason, Is.EqualTo(SuppressionReason.PerBotWindowLimit));
        });

        // Another bot is unaffected by bot-1's per-bot limit.
        var otherBot = engine.TryGenerateChat("bot-2", Persona.Veteran, Trigger.BossKill, Language.En, ctx, seed: 1);
        Assert.That(otherBot.Emitted, Is.True);

        // Advance past the 60s window from the first message (10 + 15 + 35 = 60s).
        clock.Advance(TimeSpan.FromSeconds(35));
        var recovered = engine.TryGenerateChat("bot-1", Persona.Merchant, Trigger.MarketChatter, Language.Vi, ctx, seed: 3);
        Assert.That(recovered.Emitted, Is.True);
    }

    /// <summary>
    /// Verifies strict global cooldown and sliding-window cap enforcement and recovery across multiple bots.
    /// </summary>
    [Test]
    public void TryGenerateChat_GlobalRateLimiter_EnforcesAndRecovers()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 3, 0, 0, TimeSpan.Zero));
        var engine = new OfflineSmartBotChatEngine(
            new Options
            {
                PerBotCooldown = TimeSpan.Zero,
                MaxMessagesPerBotPerWindow = 10,
                GlobalCooldown = TimeSpan.FromSeconds(5),
                MaxGlobalMessagesPerWindow = 2,
                GlobalWindow = TimeSpan.FromSeconds(30),
                EnabledByDefault = true,
            },
            clock);

        var ctx = new ChatContext(PlayerName: "Hero", ItemName: "Dragon Blade", BossName: "Kundun", MapName: "Devias");
        var first = engine.TryGenerateChat("bot-1", Persona.Friendly, Trigger.NewPlayerJoin, Language.En, ctx, seed: 1);
        var blockedByGlobalCooldown = engine.TryGenerateChat("bot-2", Persona.Grumpy, Trigger.PkReaction, Language.En, ctx, seed: 1);

        Assert.Multiple(() =>
        {
            Assert.That(first.Emitted, Is.True);
            Assert.That(blockedByGlobalCooldown.Emitted, Is.False);
            Assert.That(blockedByGlobalCooldown.SuppressionReason, Is.EqualTo(SuppressionReason.GlobalCooldown));
        });

        clock.Advance(TimeSpan.FromSeconds(5));
        var second = engine.TryGenerateChat("bot-2", Persona.Grumpy, Trigger.PkReaction, Language.En, ctx, seed: 1);
        Assert.That(second.Emitted, Is.True);

        clock.Advance(TimeSpan.FromSeconds(10));
        var blockedByGlobalWindow = engine.TryGenerateChat("bot-3", Persona.Veteran, Trigger.BossKill, Language.Vi, ctx, seed: 1);
        Assert.Multiple(() =>
        {
            Assert.That(blockedByGlobalWindow.Emitted, Is.False);
            Assert.That(blockedByGlobalWindow.SuppressionReason, Is.EqualTo(SuppressionReason.GlobalWindowLimit));
        });

        // Advance to 30s from first message (5 + 10 + 15 = 30s).
        clock.Advance(TimeSpan.FromSeconds(15));
        var recovered = engine.TryGenerateChat("bot-3", Persona.Veteran, Trigger.BossKill, Language.Vi, ctx, seed: 1);
        Assert.That(recovered.Emitted, Is.True);
    }

    /// <summary>
    /// Verifies that the host enable/disable toggle blocks output without consuming rate-limiter budget and resumes cleanly.
    /// </summary>
    [Test]
    public void TryGenerateChat_HostToggle_BlocksWhenDisabledAndResumesWhenEnabled()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 4, 0, 0, TimeSpan.Zero));
        var engine = new OfflineSmartBotChatEngine(
            new Options
            {
                EnabledByDefault = false,
                PerBotCooldown = TimeSpan.FromSeconds(30),
                GlobalCooldown = TimeSpan.FromSeconds(10),
            },
            clock);

        Assert.That(engine.IsEnabled, Is.False);
        var ctx = new ChatContext(MapName: "Noria");
        var disabledResult = engine.TryGenerateChat("bot-1", Persona.Friendly, Trigger.MarketChatter, Language.En, ctx, seed: 0);
        Assert.Multiple(() =>
        {
            Assert.That(disabledResult.Emitted, Is.False);
            Assert.That(disabledResult.SuppressionReason, Is.EqualTo(SuppressionReason.Disabled));
        });

        // Enabling immediately should allow emission without being blocked by the prior disabled call.
        engine.IsEnabled = true;
        var enabledResult = engine.TryGenerateChat("bot-1", Persona.Friendly, Trigger.MarketChatter, Language.En, ctx, seed: 0);
        Assert.That(enabledResult.Emitted, Is.True);

        // Disabling again blocks subsequent calls.
        engine.IsEnabled = false;
        clock.Advance(TimeSpan.FromMinutes(1));
        var disabledAgain = engine.TryGenerateChat("bot-1", Persona.Friendly, Trigger.MarketChatter, Language.En, ctx, seed: 0);
        Assert.Multiple(() =>
        {
            Assert.That(disabledAgain.Emitted, Is.False);
            Assert.That(disabledAgain.SuppressionReason, Is.EqualTo(SuppressionReason.Disabled));
        });
    }

    /// <summary>
    /// Verifies input sanitization and safe fallbacks when optional context fields are empty, whitespace, or contain unsafe characters.
    /// </summary>
    [Test]
    public void TryGenerateChat_SanitizesUnsafeTokensAndFallsBackWhenEmpty()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 5, 0, 0, TimeSpan.Zero));
        var engine = new OfflineSmartBotChatEngine(
            new Options
            {
                PerBotCooldown = TimeSpan.Zero,
                GlobalCooldown = TimeSpan.Zero,
                MaxMessagesPerBotPerWindow = 50,
                MaxGlobalMessagesPerWindow = 50,
                EnabledByDefault = true,
            },
            clock);

        var emptyContextResult = engine.TryGenerateChat(
            "bot-1",
            Persona.Friendly,
            Trigger.BossKill,
            Language.Vi,
            new ChatContext(PlayerName: "   ", ItemName: null, BossName: "\t\n", MapName: "Devias"),
            seed: 0);

        Assert.Multiple(() =>
        {
            Assert.That(emptyContextResult.Emitted, Is.True);
            Assert.That(emptyContextResult.Message, Does.Contain("chiến hữu"));
            Assert.That(emptyContextResult.Message, Does.Contain("Boss"));
            Assert.That(emptyContextResult.Message, Does.Contain("Devias"));
        });

        var unsafeContextResult = engine.TryGenerateChat(
            "bot-2",
            Persona.Veteran,
            Trigger.ItemPlus15,
            Language.En,
            new ChatContext(
                PlayerName: "{ItemName}\r\n  Knight\t01  ",
                ItemName: "Archangel\0Sword{BossName}",
                BossName: null,
                MapName: "Devias"),
            seed: 0);

        Assert.Multiple(() =>
        {
            Assert.That(unsafeContextResult.Emitted, Is.True);
            Assert.That(unsafeContextResult.Message, Does.Not.Contain("\r"));
            Assert.That(unsafeContextResult.Message, Does.Not.Contain("\n"));
            Assert.That(unsafeContextResult.Message.IndexOf('\0'), Is.EqualTo(-1));
            Assert.That(unsafeContextResult.Message, Does.Not.Contain("{"));
            Assert.That(unsafeContextResult.Message, Does.Not.Contain("}"));
            Assert.That(unsafeContextResult.Message, Does.Contain("Knight 01"));
            Assert.That(unsafeContextResult.Message, Does.Contain("ArchangelSwordBossName"));
        });
    }

    /// <summary>
    /// Verifies thread safety under concurrent calls and strict adherence to the global window cap.
    /// </summary>
    [Test]
    public void TryGenerateChat_ConcurrentCalls_RespectGlobalCapThreadSafely()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 6, 0, 0, TimeSpan.Zero));
        var engine = new OfflineSmartBotChatEngine(
            new Options
            {
                PerBotCooldown = TimeSpan.Zero,
                GlobalCooldown = TimeSpan.Zero,
                MaxMessagesPerBotPerWindow = 50,
                MaxGlobalMessagesPerWindow = 5,
                GlobalWindow = TimeSpan.FromMinutes(1),
                EnabledByDefault = true,
            },
            clock);

        var context = new ChatContext("Hero", "Dragon Blade", "Kundun", "Devias");
        var results = new ConcurrentBag<OfflineSmartBotChatEngine.ChatResult>();
        Parallel.For(0, 32, i =>
        {
            results.Add(engine.TryGenerateChat(
                $"bot-{i}",
                (Persona)(i % 4),
                (Trigger)(i % 5),
                (Language)(i % 2),
                context,
                seed: i));
        });

        Assert.That(results.Count(r => r.Emitted), Is.EqualTo(5));
        Assert.That(results.Count(r => !r.Emitted && r.SuppressionReason == SuppressionReason.GlobalWindowLimit), Is.EqualTo(27));
    }

    /// <summary>
    /// Verifies that <see cref="BotFeaturePlugIn.TryEmitSmartAmbientChatForEngineAsync"/> enforces <see cref="BotConfiguration.SmartAmbientChat"/>.
    /// </summary>
    [Test]
    public async Task TryEmitSmartAmbientChatForEngineAsync_RespectsHostSwitchAsync()
    {
        var engine = new OfflineSmartBotChatEngine(new Options { GlobalCooldown = TimeSpan.Zero, PerBotCooldown = TimeSpan.Zero });
        var cfg = new BotConfiguration { SmartAmbientChat = false };
        Assert.That(new BotConfiguration().SmartAmbientChat, Is.False);

        var suppressed = await BotFeaturePlugIn.TryEmitSmartAmbientChatForEngineAsync(engine, cfg, null).ConfigureAwait(false);
        Assert.That(suppressed.Emitted, Is.False);
        Assert.That(engine.IsEnabled, Is.False);

        cfg.SmartAmbientChat = true;
        await BotFeaturePlugIn.TryEmitSmartAmbientChatForEngineAsync(engine, cfg, null).ConfigureAwait(false);
        Assert.That(engine.IsEnabled, Is.True);
    }

    [Test]
    public void TryGenerateChat_DefaultsDisabled_AndSuppressesMissingItemOrMap()
    {
        var defaultEngine = new OfflineSmartBotChatEngine();
        Assert.That(defaultEngine.IsEnabled, Is.False);

        var enabledEngine = new OfflineSmartBotChatEngine(new Options
        {
            PerBotCooldown = TimeSpan.Zero,
            GlobalCooldown = TimeSpan.Zero,
            EnabledByDefault = true,
        });

        var missingItem = enabledEngine.TryGenerateChat("bot-1", Persona.Friendly, Trigger.ItemPlus15, Language.Vi, new ChatContext(PlayerName: "A", MapName: "Devias"), seed: 0);
        Assert.That(missingItem.Emitted, Is.False);
        Assert.That(missingItem.SuppressionReason, Is.EqualTo(SuppressionReason.MissingContext));

        var missingMap = enabledEngine.TryGenerateChat("bot-1", Persona.Friendly, Trigger.MarketChatter, Language.En, new ChatContext(PlayerName: "A"), seed: 0);
        Assert.That(missingMap.Emitted, Is.False);
        Assert.That(missingMap.SuppressionReason, Is.EqualTo(SuppressionReason.MissingContext));

        var realMap = enabledEngine.TryGenerateChat("bot-1", Persona.Merchant, Trigger.MarketChatter, Language.En, new ChatContext(MapName: "Noria"), seed: 0);
        Assert.That(realMap.Emitted, Is.True);
        Assert.That(realMap.Message, Does.Contain("Noria"));
        Assert.That(realMap.Message, Does.Not.Contain("Lorencia"));
        Assert.That(realMap.Message, Does.Not.Contain("+15 item"));
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public void Advance(TimeSpan delta) => this._utcNow = this._utcNow.Add(delta);
    }
}
