// <copyright file="PlayerTextsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Components.PlayerPreviews;

/// <summary>
/// Tests of <see cref="PlayerTexts"/>, and of the player's side it follows: the website and the game clients are written
/// in other languages, so their code can't be shared. When one of the rules changes there, a test here fails, and the
/// preview has to change with it.
/// </summary>
[TestFixture]
public class PlayerTextsTests
{
    private static readonly PlayerPreviewView English = new(false, false);
    private static readonly PlayerPreviewView Vietnamese = new(true, false);

    /// <summary>A news line is cut after 120 characters, and its line breaks become spaces.</summary>
    [Test]
    public void CutsTheNewsLine()
    {
        Assert.That(PlayerTexts.NewsChatLine("T", "a\n\n b ", English), Is.EqualTo("[News] T — a b"));
        Assert.That(PlayerTexts.NewsChatLine("T", string.Empty, Vietnamese), Is.EqualTo("[Tin tức] T"));
        Assert.That(PlayerTexts.NewsChatLine("T", new string('x', 120), English), Is.EqualTo("[News] T — " + new string('x', 120)));
        Assert.That(PlayerTexts.NewsChatLine("T", new string('x', 121), English), Is.EqualTo("[News] T — " + new string('x', 117) + "..."));
    }

    /// <summary>The time of a letter is written as in the mailbox.</summary>
    [Test]
    public void WritesTheTimeOfALetter()
    {
        var utc = new DateTime(2026, 12, 24, 13, 5, 0, DateTimeKind.Utc);
        var sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        var vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        Assert.That(PlayerTexts.MailTime(utc, sydney, English), Is.EqualTo("25/12/2026, 12:05 am (Sydney)"));
        Assert.That(PlayerTexts.MailTime(utc, vietnam, Vietnamese), Does.StartWith("20:05 24/12/2026 (Asia/").And.Not.Contain("Sydney"));
        Assert.That(PlayerTexts.MailTime(null, TimeZoneInfo.Utc, Vietnamese), Is.EqualTo("Không giới hạn"));
    }

    /// <summary>Items are written as in the mailbox, in the chat and on the website.</summary>
    [Test]
    public void WritesItems()
    {
        Assert.That(PlayerTexts.MailItem(new GiftCodeItem { Count = 1 }, "Kris"), Is.EqualTo("1x Kris"));
        Assert.That(PlayerTexts.MailItem(new GiftCodeItem { Count = 2, Level = 3, Luck = true, Skill = true, OptionLevel = 4, ExcellentOptions = 1 }, "Kris"), Is.EqualTo("2x Kris (+3 Luck Skill +Opt4 Exc)"));

        var stack = new StarterKitItem { Group = 14, Count = 3, Durability = 3 };
        Assert.That(PlayerTexts.KitItemInChat(stack, "Apple"), Is.EqualTo("Apple x9"));
        Assert.That(PlayerTexts.KitItemOnWebsite(stack, "Apple", Vietnamese), Is.EqualTo("Apple x3 (chồng 3)"));

        var sword = new StarterKitItem { Group = 0, Count = 1, Durability = 20, Level = 3, Skill = true, Luck = true, OptionLevel = 2 };
        Assert.That(PlayerTexts.KitItemInChat(sword, "Kris"), Is.EqualTo("Kris +3"));
        Assert.That(PlayerTexts.KitItemOnWebsite(sword, "Kris", English), Is.EqualTo("Kris +3 (skill, luck, +8)"));

        var items = new[] { new ItemDefinition { Group = 0, Number = 1, Name = "Sword||vi=Kiếm" } };
        Assert.That(PlayerTexts.ItemName(items, 0, 1, Vietnamese), Is.EqualTo("Kiếm"));
        Assert.That(PlayerTexts.ItemName(items, 0, 2, English), Is.Null);
    }

    /// <summary>A reward names only what is given.</summary>
    [Test]
    public void WritesRewards()
    {
        MissionItemReward[] items = [new() { Group = 14, Number = 13, Count = 2 }, new() { Group = 0, Number = 0, Count = 0 }];
        Assert.That(PlayerTexts.Reward(1000, 5, CashShopCoinType.WCoinP, items, (_, _) => "Jewel", Vietnamese), Is.EqualTo("1.000 Zen · 5 W Coin (P) · Jewel x2"));
        Assert.That(PlayerTexts.Reward(0, 0, CashShopCoinType.WCoinC, [], (_, _) => "Jewel", English), Is.Empty);
    }

    /// <summary>A duration is written in the largest unit which fits evenly.</summary>
    /// <param name="seconds">The seconds.</param>
    /// <param name="english">The English words.</param>
    /// <param name="vietnamese">The Vietnamese words.</param>
    [TestCase(0, "No time limit", "Không giới hạn thời gian")]
    [TestCase(86400, "1 day", "1 ngày")]
    [TestCase(7200, "2 hours", "2 giờ")]
    [TestCase(90000, "25 hours", "25 giờ")]
    [TestCase(300, "5 minutes", "5 phút")]
    [TestCase(61, "61 seconds", "61 giây")]
    public void WritesDurations(int seconds, string english, string vietnamese)
    {
        Assert.That(PlayerTexts.ShopDuration(TimeSpan.FromSeconds(seconds), English), Is.EqualTo(english));
        Assert.That(PlayerTexts.ShopDuration(TimeSpan.FromSeconds(seconds), Vietnamese), Is.EqualTo(vietnamese));
    }

    /// <summary>Only complete https links without a sign-in are shown, by the name of their site.</summary>
    /// <param name="link">The link.</param>
    /// <param name="shown">What is shown.</param>
    [TestCase("https://titan.example/a?b=c", "titan.example")]
    [TestCase("http://titan.example", null)]
    [TestCase("https://ann:secret@titan.example", null)]
    [TestCase("https://titan.example/a b", null)]
    [TestCase("titan.example", null)]
    [TestCase("", null)]
    public void ShowsOnlySafeLinks(string link, string? shown) => Assert.That(PlayerTexts.WebsiteLink(link), Is.EqualTo(shown));

    /// <summary>The website and the web game still have the rules which the previews follow.</summary>
    /// <param name="file">The file, in client/web.</param>
    /// <param name="rules">Pieces of its code.</param>
    [TestCase(
        "src/ui/newsPanel.ts",
        "posts.slice(0, 5)",
        "`Tin tức & Thông báo (${visible.length})` : `Server news & announcements (${visible.length})`",
        "vi ? 'Ghim' : 'Pinned'",
        "`${post.publishSydney} Sydney`",
        "fetch('/website/news',",
        "isVi() ? '[Tin tức]' : '[News]'",
        "body.length > 120 ? `${body.slice(0, 117)}...` : body",
        "`${prefix} ${headline} — ${snippet}` : `${prefix} ${headline}`")]
    [TestCase(
        "src/website.ts",
        "parts.push(`${format(reward.coins)} ${coinName(reward.coinType)}`)",
        "parts.push(`${format(reward.zen)} Zen`)",
        "${item.level > 0 ? ` +${item.level}` : \"\"} x${item.count}`",
        "extras.push(`+${item.optionLevel * 4}`)",
        "if (item.group === 14 && item.durability > 1) extras.push(t(\"newStack\")",
        "(`${t(\"newFinal\")}: ${final}.`)",
        "post.pinned ? `[${t(\"newsPinned\")}] ` : \"\"",
        "post.author ? ` · ${post.author}` : \"\"",
        "body.style.whiteSpace = \"pre-line\"",
        "seasonUrl(\"/website/news\")")]
    [TestCase(
        "src/websiteBrand.ts",
        "value.length > 200",
        "url.protocol === 'https:' && !url.username && !url.password",
        "/^#[0-9a-f]{6}$/i",
        ".replace(/[<>]/g, '').trim().slice(0, 200)",
        "element.hidden = !brand.shortDescription",
        "anchor.dataset.label ?? new URL(link).hostname",
        "logo.hidden = !brand.logoUrl")]
    [TestCase("src/coinNames.ts", "{ WCoinC: 'W Coin (C)', WCoinP: 'W Coin (P)', GoblinPoints: 'Goblin Points' }")]
    [TestCase("public/home.html", "<span class=\"crest\">H</span>", "id=\"server-guide-season\"")]
    [TestCase(
        "src/giftBoxTexts.ts",
        "language === 'vi' ? 'Không giới hạn' : 'No expiry'",
        "language === 'vi' ? 'vi-VN' : 'en-AU'",
        "timeZone === 'Australia/Sydney' ? 'Sydney' : timeZone",
        "})} (${label})`",
        "heading: 'Mailbox / Gift Box'",
        "heading: 'Hộp thư / Quà tặng'",
        "ready: 'Ready to claim'",
        "ready: 'Chờ nhận'",
        "collect: 'Collect Reward'",
        "collect: 'Nhận quà'",
        "sentAt: 'Ngày gửi'",
        "expiresAt: 'Hết hạn'",
        "coins: 'Xu'")]
    [TestCase(
        "src/accountGiftBox.ts",
        "item.luck ? 'Luck' : ''",
        "item.skill ? 'Skill' : ''",
        "item.optionLevel > 0 ? `+Opt${item.optionLevel}` : ''",
        "item.excellentOptions > 0 ? 'Exc' : ''",
        "`${item.count}x ${item.name}${flags ? ` (${flags})` : ''}`",
        "${detail.coins.toLocaleString()} ${coinName(detail.coinType, lang)}`")]
    [TestCase(
        "src/ui/onboardingWindow.ts",
        "new Set(['KillMonsters', 'UseItem', 'UseSkill', 'LearnSkill', 'AddStatPoints', 'ReachLevel'])",
        "item.count * (item.durability && item.durability > 1 && item.group === 14 ? item.durability : 1)",
        "${total > 1 ? ` x${total}` : ''}`",
        "if (kit.coins > 0 && coinRewardsShown())",
        "parts.join(' · ')",
        "s.id === current?.id ? '▸' : '·'")]
    [TestCase("src/ui/missionsWindow.ts", "parts.push(tr('%s zen', number(reward.zen)))", "${item.level > 0 ? ` +${item.level}` : ''} x${item.count}`")]
    [TestCase(
        "src/websiteServerGuide.ts",
        "`${name(item)} +${item.itemLevel}`, item.quantity, `${item.price} ${coinName(item.coinType)}${item.bundle ? ` (${t('bundle')})` : ''}`",
        "[['day', 86400], ['hour', 3600], ['minute', 60], ['second', 1]]",
        "units.find(([, size]) => seconds % size === 0)",
        "unitDisplay: 'long'")]
    [TestCase(
        "src/websiteServerGuideCopy.ts",
        "['Currently offered shop items', 'Vật phẩm cửa hàng đang bán']",
        "['Quantity', 'Số lượng']",
        "['Coin price', 'Giá coin']",
        "['Whole bundle price', 'Giá cả gói']",
        "['No time limit', 'Không giới hạn thời gian']")]
    public void TheWebsiteAndTheWebGameStillHaveTheseRules(string file, params string[] rules) => AssertContains(file, PreviewHarness.ReadRepositoryFile("client", "web", file), rules);

    /// <summary>The fixed words of the website are the ones in the previews.</summary>
    /// <param name="key">The key of the text.</param>
    /// <param name="english">The English text.</param>
    /// <param name="vietnamese">The Vietnamese text.</param>
    [TestCase("eyebrow", "A world worth returning to", "Thế giới luôn chờ bạn trở lại")]
    [TestCase("hero", "Your legend.\\nYour next chapter.", "Huyền thoại của bạn.\\nHành trình mới.")]
    [TestCase("play", "Enter the game →", "Vào trò chơi →")]
    [TestCase("explore", "Explore the server", "Khám phá server")]
    [TestCase("downloadClient", "Download PC client", "Tải bản PC")]
    [TestCase("browser", "Play directly in your browser with the game launcher.", "Chơi ngay trên trình duyệt thông qua trình khởi chạy.")]
    [TestCase("newsOff", "News feed is switched off on this server.", "Mục tin tức đang tắt trên server này.")]
    [TestCase("newsPinned", "Pinned", "Ghim")]
    [TestCase("newsAtSydney", "%s Sydney", "%s giờ Sydney")]
    [TestCase("missionsReward", "Reward", "Phần thưởng")]
    [TestCase("newTitle", "Your first half hour", "Nửa giờ đầu tiên")]
    [TestCase("newKit", "Starter kit", "Quà tân thủ")]
    [TestCase("newKitPerAccount", "Once per account, for its first new character.", "Một lần mỗi tài khoản, cho nhân vật mới đầu tiên.")]
    [TestCase("newKitPerCharacter", "For every new character.", "Cho mỗi nhân vật mới.")]
    [TestCase("newKitMoneyPerAccount", "%s: once per account, for its first new character.", "%s: một lần mỗi tài khoản, cho nhân vật mới đầu tiên.")]
    [TestCase("newKitAll", "Every class", "Mọi lớp")]
    [TestCase("newKitPoints", "%d extra stat points", "%d điểm cộng thêm")]
    [TestCase("newKitBuff", "%s for %d minutes", "%s trong %d phút")]
    [TestCase("newKitBuffPlain", "An EXP buff for %d minutes", "Bùa tăng kinh nghiệm trong %d phút")]
    [TestCase("newSkill", "skill", "kỹ năng")]
    [TestCase("newLuck", "luck", "may mắn")]
    [TestCase("newStack", "stacks of %d", "chồng %d")]
    [TestCase("newSteps", "Guide steps", "Các bước hướng dẫn")]
    [TestCase("newOptional", "optional", "không bắt buộc")]
    [TestCase("newFinal", "When every step is done", "Khi xong mọi bước")]
    [TestCase("newOff", "The new-player guide and starter kit are switched off on this server.", "Server này đang tắt hướng dẫn tân thủ và quà tân thủ.")]
    [TestCase("newLevel", "Characters up to level %d count as new too.", "Nhân vật tới cấp %d cũng được tính là mới.")]
    public void TheWebsiteStillHasTheseWords(string key, string english, string vietnamese) =>
        AssertContains("website.ts", PreviewHarness.ReadRepositoryFile("client", "web", "src", "website.ts"), $"{key}: \"{english}\"", $"{key}: \"{vietnamese}\"");

    /// <summary>The Vietnamese words of the guide in the web game are the ones in the preview.</summary>
    /// <param name="english">The English text, which is the key.</param>
    /// <param name="vietnamese">The Vietnamese text.</param>
    [TestCase("Welcome! Your starter kit: %s.", "Chào mừng! Quà tân thủ của bạn: %s.")]
    [TestCase("%s zen", "%s Zen")]
    [TestCase("%d stat points", "%d điểm cộng")]
    [TestCase("an EXP buff for %d minutes", "bùa tăng kinh nghiệm trong %d phút")]
    [TestCase("Goblin Points", "Goblin Points")]
    [TestCase("W Coin (C)", "W Coin (C)")]
    [TestCase("W Coin (P)", "W Coin (P)")]
    [TestCase("New-player guide", "Hướng dẫn tân thủ")]
    [TestCase("Step %d of %d", "Bước %d / %d")]
    [TestCase("Not yet", "Chưa xong")]
    [TestCase("Reward", "Phần thưởng")]
    [TestCase("All steps", "Tất cả các bước")]
    [TestCase("optional", "không bắt buộc")]
    [TestCase("When every step is done", "Khi xong mọi bước")]
    [TestCase("Skip step", "Bỏ bước")]
    [TestCase("Skip guide", "Bỏ qua")]
    [TestCase("Close", "Đóng")]
    [TestCase("The new-player guide is switched off right now.", "Hướng dẫn tân thủ hiện đang tắt.")]
    public void TheWebGameStillHasTheseWords(string english, string vietnamese)
    {
        using var file = JsonDocument.Parse(PreviewHarness.ReadRepositoryFile("client", "web", "public", "data", "lang", "vi.json"));
        Assert.That(file.RootElement.GetProperty("texts").GetProperty(english).GetString(), Is.EqualTo(vietnamese));
    }

    /// <summary>The web game says the same before a message for the guild as the desktop client and the preview.</summary>
    [Test]
    public void TheWebGameHasTheSameGuildNotice()
    {
        using var file = JsonDocument.Parse(PreviewHarness.ReadRepositoryFile("client", "web", "public", "data", "lang", "vi.json"));
        Assert.That(
            file.RootElement.GetProperty("texts").GetProperty(PlayerTexts.GuildNoticeStart + "%s").GetString(),
            Is.EqualTo(PlayerTexts.GuildNoticeStartVietnamese + "%s"));
    }

    /// <summary>The game client shows the messages of the server as the preview says.</summary>
    [Test]
    public void TheGameClientStillShowsMessagesThisWay()
    {
        var client = PreviewHarness.ReadRepositoryFile("client", "src", "source", "Network", "Server", "WSclient.cpp");
        var start = client.IndexOf("void ReceiveNotice(", StringComparison.Ordinal);
        var method = client[start..client.IndexOf("\n}\n", start, StringComparison.Ordinal)];
        AssertContains(
            "WSclient.cpp",
            method,
            "UI::Notices::Create(Text, 0)",
            "UI::Chat::PostSystem(Text",
            "I18N::Game::NoticeForGuildMembersS",
            "UI::Notices::Create(FullText, 1)",
            "UI::Hud::AddSlideNotice(");

        var words = $"<value>{PlayerTexts.GuildNoticeStart}%s</value>";
        Assert.That(PreviewHarness.ReadRepositoryFile("client", "src", "Localization", "Game.en.resx"), Does.Contain(words));
        var vietnamese = $"<value>{PlayerTexts.GuildNoticeStartVietnamese}%s</value>";
        Assert.That(PreviewHarness.ReadRepositoryFile("client", "src", "Localization", "Game.vi.resx"), Does.Contain(vietnamese));
    }

    private static void AssertContains(string file, string text, params string[] rules)
    {
        foreach (var rule in rules)
        {
            Assert.That(text.Contains(rule, StringComparison.Ordinal), Is.True, $"{file} doesn't have this any more: {rule}. The preview follows it (PlayerTexts and the components next to it).");
        }
    }
}
