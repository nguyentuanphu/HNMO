// <copyright file="MessageFormattingVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// Verifies all 75 vectors in <c>message-formatting.json</c>, incorporating OQ-5 clean VI overrides from SPEC.md §3.5.1.
/// </summary>
[TestFixture]
public sealed class MessageFormattingVectorTests
{
    private static readonly Dictionary<string, (string Title, string Description)> Oq5EventOverrides = new(StringComparer.Ordinal)
    {
        ["vi:castle-siege-register"] = ("Công thành chiến", "Thời gian đăng ký bang hội cho Công thành chiến mở đến <t:1797836400:f>."),
        ["vi:castle-siege-ready"] = ("Công thành chiến", "Công thành chiến sẽ bắt đầu <t:1797836400:R>."),
        ["vi:castle-siege-start"] = ("Công thành chiến", "Công thành chiến đã bắt đầu! Kết thúc <t:1797836400:R>."),
        ["vi:item-drop-exc-anc-lvl"] = ("Vật phẩm hiếm", "**Hero** đã nhặt được **Đồ hoàn hảo Thần Sword of Destruction +9** từ Kundun tại Kalima 7."),
        ["vi:item-drop-exc-only"] = ("Vật phẩm hiếm", "**Elf** đã nhặt được **Đồ hoàn hảo Divine Bow** từ Balgass tại Crywolf."),
        ["vi:item-drop-anc-only"] = ("Vật phẩm hiếm", "**Wizard** đã nhặt được **Thần Staff +13** từ Selupan tại Raklion."),
        ["vi:item-drop-plain"] = ("Vật phẩm hiếm", "**Knight** đã nhặt được **Short Sword** từ Bull Fighter tại Lorencia."),
        ["vi:level-milestone-master"] = ("Cột mốc quan trọng", "**Hero** (Blade Master) đã đạt cấp Master 100!"),
        ["vi:community-rare-drop"] = ("Nổi bật", "Hero nhat duoc Kiem hoan hao"),
        ["vi:community-boss-kill"] = ("Nổi bật", "Hero ha boss"),
        ["vi:community-guild-level"] = ("Nổi bật", "Legends dat cap 5"),
    };

    /// <summary>Executes all 52 event formatting vectors (26 EN + 26 VI).</summary>
    [Test]
    public void EventFormattingVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("message-formatting.json");
        var vectors = doc.RootElement.GetProperty("eventFormatting");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(52));

        var ts = TestSupport.FixedUtc;
        var soon = ts.AddMinutes(15);
        var later = ts.AddHours(2);

        foreach (var item in vectors.EnumerateArray())
        {
            var id = item.GetProperty("id").GetString()!;
            var language = item.GetProperty("language").GetString()!;
            var season = item.GetProperty("season").GetString()!;
            var serverId = item.GetProperty("serverId").GetByte();
            var serverName = serverId == 0 ? "Server 1" : "Server 2";

            var formatter = new DiscordMessageFormatter(DiscordLocalization.ResolveCulture(language), DiscordRealmProfile.ForSeason(season));
            var (gameEvent, ownerGuild) = BuildEventForVector(id, ts, soon, later, serverId);
            var actual = formatter.Format(gameEvent, serverName, ownerGuild);

            var expected = item.GetProperty("output");
            if (expected.ValueKind == JsonValueKind.Null)
            {
                Assert.That(actual, Is.Null, $"Vector {id} should produce null.");
                continue;
            }

            Assert.That(actual, Is.Not.Null, $"Vector {id} should produce an embed.");
            var expectedTitle = expected.GetProperty("title").GetString()!;
            var expectedDesc = expected.GetProperty("description").GetString()!;
            if (Oq5EventOverrides.TryGetValue(id, out var fixedVi))
            {
                expectedTitle = fixedVi.Title;
                expectedDesc = fixedVi.Description;
            }

            Assert.That(actual!.Category.ToString(), Is.EqualTo(expected.GetProperty("category").GetString()), id);
            Assert.That(actual.Embed.Title, Is.EqualTo(expectedTitle), id);
            Assert.That(actual.Embed.Description, Is.EqualTo(expectedDesc), id);
            Assert.That(actual.Embed.Color, Is.EqualTo(expected.GetProperty("colorInt").GetInt32()), id);
            Assert.That(actual.Embed.Footer, Is.EqualTo(expected.GetProperty("footer").GetString()), id);
            Assert.That(actual.Embed.TimestampUtc.ToUniversalTime().ToString("O"), Is.EqualTo(expected.GetProperty("timestampUtc").GetString()), id);
        }
    }

    /// <summary>Executes all 8 realm footer formatting vectors (s6, s9, arena, classic).</summary>
    [Test]
    public void RealmFooterVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("message-formatting.json");
        var vectors = doc.RootElement.GetProperty("realmFooterFormatting");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(8));

        foreach (var item in vectors.EnumerateArray())
        {
            var season = item.GetProperty("season").GetString()!;
            var hasServer = item.GetProperty("hasServerName").GetBoolean();
            var expected = item.GetProperty("footer").ValueKind == JsonValueKind.Null ? null : item.GetProperty("footer").GetString();

            var formatter = new DiscordMessageFormatter(DiscordLocalization.ResolveCulture("en"), DiscordRealmProfile.ForSeason(season));
            var actual = formatter.FormatFooter(hasServer ? "RealmGS-2" : null);
            Assert.That(actual, Is.EqualTo(expected), $"{season}:{hasServer}");
        }
    }

    /// <summary>Executes all 8 status and presence vectors (4 realms × EN/VI; OQ-5 applied to VI Presence/Status_Online).</summary>
    [Test]
    public void StatusAndPresenceVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("message-formatting.json");
        var vectors = doc.RootElement.GetProperty("statusAndPresence");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(8));

        IReadOnlyList<GameServerSnapshot> mixed =
        [
            new(0, "Server_1", true, 12, 100),
            new(1, "Server 2", false, 0, 100),
        ];
        IReadOnlyList<GameServerSnapshot> offline = [new(0, "Server 1", false, 0, 100)];
        IReadOnlyList<GameServerSnapshot> empty = [];

        foreach (var item in vectors.EnumerateArray())
        {
            var lang = item.GetProperty("language").GetString()!;
            var season = item.GetProperty("season").GetString()!;
            var label = item.GetProperty("seasonLabel").GetString()!;
            var suffix = label.Length == 0 ? string.Empty : $" [{label}]";
            var formatter = new DiscordStatusFormatter(DiscordLocalization.ResolveCulture(lang), DiscordRealmProfile.ForSeason(season));

            Assert.That(formatter.StatusTitle, Is.EqualTo(item.GetProperty("statusTitle").GetString()));
            if (lang == "vi")
            {
                // OQ-5 fixed VI strings from SPEC.md §3.5.1.
                Assert.That(formatter.FormatPresence(mixed), Is.EqualTo($"12 người chơi đang trực tuyến{suffix}"));
                Assert.That(formatter.FormatPresence(empty), Is.EqualTo($"0 người chơi đang trực tuyến{suffix}"));
            }
            else
            {
                Assert.That(formatter.FormatPresence(mixed), Is.EqualTo(item.GetProperty("presenceOnline").GetString()));
                Assert.That(formatter.FormatPresence(empty), Is.EqualTo(item.GetProperty("presenceEmpty").GetString()));
            }

            var onlineEmbed = formatter.FormatStatusEmbed(mixed, TestSupport.FixedUtc);
            var expectedOnline = item.GetProperty("onlineEmbed");
            Assert.That(onlineEmbed.Title, Is.EqualTo(expectedOnline.GetProperty("Title").GetString()));
            Assert.That(onlineEmbed.Color, Is.EqualTo(Convert.ToInt32(expectedOnline.GetProperty("colorHex").GetString(), 16)));
            if (lang == "vi")
            {
                Assert.That(onlineEmbed.Description, Is.EqualTo("🟢 **Server\\_1**: 12 / 100 người chơi\n🔴 **Server 2**: ngoại tuyến"));
            }
            else
            {
                Assert.That(onlineEmbed.Description, Is.EqualTo(expectedOnline.GetProperty("Description").GetString()));
            }

            var offlineEmbed = formatter.FormatStatusEmbed(offline, TestSupport.FixedUtc);
            Assert.That(offlineEmbed.Description, Is.EqualTo(item.GetProperty("offlineEmbed").GetProperty("Description").GetString()));
            Assert.That(offlineEmbed.Color, Is.EqualTo(DiscordMarkdown.BossKillColor));

            var emptyEmbed = formatter.FormatStatusEmbed(empty, TestSupport.FixedUtc);
            Assert.That(emptyEmbed.Description, Is.EqualTo(item.GetProperty("emptyEmbed").GetProperty("Description").GetString()));
            Assert.That(emptyEmbed.Color, Is.EqualTo(DiscordMarkdown.BossKillColor));
        }
    }

    /// <summary>Executes all 4 markdown escape vectors.</summary>
    [Test]
    public void MarkdownEscapeVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("message-formatting.json");
        var vectors = doc.RootElement.GetProperty("markdownEscape");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(4));

        foreach (var item in vectors.EnumerateArray())
        {
            Assert.That(
                DiscordMarkdown.Escape(item.GetProperty("input").GetString()),
                Is.EqualTo(item.GetProperty("escaped").GetString()));
        }
    }

    /// <summary>Executes all 3 embed limit truncation vectors.</summary>
    [Test]
    public void EmbedLimitVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("message-formatting.json");
        var vectors = doc.RootElement.GetProperty("embedLimit");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(3));

        foreach (var item in vectors.EnumerateArray())
        {
            var inp = item.GetProperty("inputLengths");
            var outp = item.GetProperty("outputLengths");
            var ell = item.GetProperty("endsWithEllipsis");

            var embed = new DiscordEmbed(
                new string('T', inp.GetProperty("titleLen").GetInt32()),
                new string('D', inp.GetProperty("descLen").GetInt32()),
                DiscordMarkdown.EventColor,
                TestSupport.FixedUtc,
                new string('F', inp.GetProperty("footerLen").GetInt32())).Limit();

            Assert.That(embed.Title.Length, Is.EqualTo(outp.GetProperty("titleLen").GetInt32()));
            Assert.That(embed.Description.Length, Is.EqualTo(outp.GetProperty("descLen").GetInt32()));
            Assert.That(embed.Footer!.Length, Is.EqualTo(outp.GetProperty("footerLen").GetInt32()));
            Assert.That(embed.TextLength, Is.EqualTo(outp.GetProperty("textLength").GetInt32()));
            Assert.That(embed.Title.EndsWith('…'), Is.EqualTo(ell.GetProperty("title").GetBoolean()));
            Assert.That(embed.Description.EndsWith('…'), Is.EqualTo(ell.GetProperty("desc").GetBoolean()));
            Assert.That(embed.Footer!.EndsWith('…'), Is.EqualTo(ell.GetProperty("footer").GetBoolean()));
        }
    }

    private static (GameEvent Event, string? OwnerGuild) BuildEventForVector(string id, DateTime ts, DateTime soon, DateTime later, byte serverId)
    {
        var key = id[(id.IndexOf(':') + 1)..];
        var isVi = id.StartsWith("vi:", StringComparison.Ordinal);
        return key switch
        {
            "minigame-opened" => (new MiniGameEntranceOpenedEvent(serverId, ts, "BloodCastle", isVi ? "Blood Castle||vi=Huyet Lau" : "Blood Castle", 2, soon), null),
            "minigame-started-ignored" => (new MiniGameStartedEvent(serverId, ts, "BloodCastle", "Blood Castle", 2, 5), null),
            "minigame-ended-winner" => (new MiniGameEndedEvent(serverId, ts, "BloodCastle", "Blood Castle", 2, "Hero_1", ["Hero_1"]), null),
            "minigame-ended-no-winner-ignored" => (new MiniGameEndedEvent(serverId, ts, "BloodCastle", "Blood Castle", 2, null, []), null),
            "invasion-started" => (new InvasionStartedEvent(serverId, ts, Guid.Empty, "Golden Invasion", ["Lorencia", "Devias"]), null),
            "invasion-ended" => (new InvasionEndedEvent(serverId, ts, Guid.Empty, "Golden Invasion", ["Lorencia", "Devias"]), null),
            "castle-siege-register" => (new CastleSiegeStateChangedEvent(serverId, ts, "Idle", "RegisterGuild", later, null), null),
            "castle-siege-ready" => (new CastleSiegeStateChangedEvent(serverId, ts, "RegisterGuild", "Ready", later, null), null),
            "castle-siege-start" => (new CastleSiegeStateChangedEvent(serverId, ts, "Ready", "Start", later, null), null),
            "castle-siege-end-with-owner" => (new CastleSiegeStateChangedEvent(serverId, ts, "Start", "End", later, Guid.NewGuid()), "Winners"),
            "castle-siege-end-no-owner" => (new CastleSiegeStateChangedEvent(serverId, ts, "Start", "End", later, null), null),
            "castle-siege-idle-ignored" => (new CastleSiegeStateChangedEvent(serverId, ts, "End", "Idle", later, null), null),
            "item-drop-exc-anc-lvl" => (new MonsterItemDroppedEvent(serverId, ts, "Hero", "Kundun", "Kalima 7", "Sword of Destruction", 9, true, true), null),
            "item-drop-exc-only" => (new MonsterItemDroppedEvent(serverId, ts, "Elf", "Balgass", "Crywolf", "Divine Bow", 0, true, false), null),
            "item-drop-anc-only" => (new MonsterItemDroppedEvent(serverId, ts, "Wizard", "Selupan", "Raklion", "Staff", 13, false, true), null),
            "item-drop-plain" => (new MonsterItemDroppedEvent(serverId, ts, "Knight", "Bull Fighter", "Lorencia", "Short Sword", 0, false, false), null),
            "boss-killed" => (new BossKilledEvent(serverId, ts, "Hero", "Kundun", "Kalima 7"), null),
            "level-milestone-normal" => (new CharacterLevelMilestoneEvent(serverId, ts, "Hero", "Blade Knight", 400, false), null),
            "level-milestone-master" => (new CharacterLevelMilestoneEvent(serverId, ts, "Hero", "Blade Master", 100, true), null),
            "world-boss-soon" => (new WorldBossAnnouncedEvent(serverId, ts, "soon", "Red Dragon", "Rong Do", "Red Dragon appears in 5 min", "Rong Do xuat hien sau 5 phut", soon), null),
            "world-boss-spawn" => (new WorldBossAnnouncedEvent(serverId, ts, "spawn", "Red Dragon", "Rong Do", "Red Dragon spawned in Lorencia", "Rong Do da xuat hien tai Lorencia", ts), null),
            "world-boss-kill" => (new WorldBossAnnouncedEvent(serverId, ts, "kill", "Red Dragon", "Rong Do", "Hero defeated Red Dragon", "Hero da ha Rong Do", ts), null),
            "community-rare-drop" => (new CommunityHighlightEvent(serverId, ts, "RareDrop", "Hero found Exc Sword", "Hero nhat duoc Kiem hoan hao"), null),
            "community-boss-kill" => (new CommunityHighlightEvent(serverId, ts, "WorldBossKill", "Hero killed boss", "Hero ha boss"), null),
            "community-guild-level" => (new CommunityHighlightEvent(serverId, ts, "GuildLevelUp", "Legends reached level 5", "Legends dat cap 5"), null),
            "global-notice-markdown" => (new GlobalNoticeEvent(serverId, ts, "GM", "!**Event** at _8_ ~soon~ `now` ||hide|| >q [a](b)#1\\"), null),
            _ => throw new InvalidOperationException($"Unknown vector id: {id}"),
        };
    }
}
