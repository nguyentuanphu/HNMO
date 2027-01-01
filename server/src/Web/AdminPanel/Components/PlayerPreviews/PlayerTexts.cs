// <copyright file="PlayerTexts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.PlayerPreviews;

using System.Globalization;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Web.AdminPanel.Components.EasyForm;

/// <summary>
/// Texts which the website and the web game put together themselves, in the same form for the previews. Their code can't
/// be shared with the panel, so each method names the file it follows, and PlayerTextsTests checks that the files still
/// have these rules.
/// </summary>
public static partial class PlayerTexts
{
    /// <summary>The most characters of a news text in the chat (client/web/src/ui/newsPanel.ts, NewsChatHandler).</summary>
    public const int NewsChatLength = 120;

    /// <summary>The most posts on the login screen (client/web/src/ui/newsPanel.ts, renderNewsPanel).</summary>
    public const int NewsOnLoginScreen = 5;

    /// <summary>What the game client puts before a green message (client/src/source/Network/Server/WSclient.cpp, ReceiveNotice).</summary>
    public const string GuildNoticeStart = "[Notice for guild members] ";

    /// <summary>The same in Vietnamese (client/src/Localization/Game.vi.resx).</summary>
    public const string GuildNoticeStartVietnamese = "Thông báo trong Hội: ";

    /// <summary>Gets a number with separators, like the website and the web game write it.</summary>
    /// <param name="number">The number.</param>
    /// <param name="view">For whom.</param>
    /// <returns>The text: 1,000 in English, 1.000 in Vietnamese.</returns>
    public static string Number(long number, PlayerPreviewView view) => number.ToString("N0", view.Culture);

    /// <summary>Gets the name of a coin (client/web/src/website.ts, coinLabel; the same in both languages).</summary>
    /// <param name="type">The coin.</param>
    /// <returns>The name.</returns>
    public static string CoinName(CashShopCoinType type) => type switch
    {
        CashShopCoinType.GoblinPoints => "Goblin Points",
        CashShopCoinType.WCoinP => "W Coin (P)",
        _ => "W Coin (C)",
    };

    /// <summary>Gets the name of an item in the player's language.</summary>
    /// <param name="items">The items of the season.</param>
    /// <param name="group">The item group.</param>
    /// <param name="number">The number.</param>
    /// <param name="view">For whom.</param>
    /// <returns>The name, or <c>null</c>, when the season doesn't have the item.</returns>
    public static string? ItemName(IEnumerable<ItemDefinition>? items, int group, int number, PlayerPreviewView view) =>
        items?.FirstOrDefault(item => item.Group == group && item.Number == number)?.Name.GetTranslation(view.Culture);

    /// <summary>Gets the chat line of a post (client/web/src/ui/newsPanel.ts, NewsChatHandler).</summary>
    /// <param name="title">The title.</param>
    /// <param name="body">The text.</param>
    /// <param name="view">For whom.</param>
    /// <returns>The line; a long text is cut.</returns>
    public static string NewsChatLine(string title, string body, PlayerPreviewView view)
    {
        var text = Spaces().Replace(body, " ").Trim();
        var snippet = text.Length > NewsChatLength ? text[..(NewsChatLength - 3)] + "..." : text;
        var line = $"{view.L("[News]", "[Tin tức]")} {title}";
        return snippet.Length == 0 ? line : $"{line} — {snippet}";
    }

    /// <summary>Gets a time of the mailbox (client/web/src/giftBoxTexts.ts, formatSydneyTime).</summary>
    /// <param name="utc">The time, if there is one.</param>
    /// <param name="zone">The time zone of the host.</param>
    /// <param name="view">For whom.</param>
    /// <returns>The text.</returns>
    public static string MailTime(DateTime? utc, TimeZoneInfo zone, PlayerPreviewView view)
    {
        if (utc is not { } time)
        {
            return view.L("No expiry", "Không giới hạn");
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(time, DateTimeKind.Utc), zone);
        var text = view.IsVietnamese
            ? local.ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture)
            : local.ToString("dd/MM/yyyy, hh:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();
        var id = TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;
        return $"{text} ({(id == "Australia/Sydney" ? "Sydney" : id)})";
    }

    /// <summary>Gets the line of an item in a letter (client/web/src/accountGiftBox.ts, render).</summary>
    /// <param name="item">The item.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The line, for example "2x Sword (+3 Luck)".</returns>
    public static string MailItem(GiftCodeItem item, string name)
    {
        string?[] flags =
        [
            item.Level > 0 ? $"+{item.Level}" : null,
            item.Luck ? "Luck" : null,
            item.Skill ? "Skill" : null,
            item.OptionLevel > 0 ? $"+Opt{item.OptionLevel}" : null,
            item.ExcellentOptions > 0 ? "Exc" : null,
        ];
        var words = string.Join(' ', flags.OfType<string>());
        return $"{item.Count}x {name}{(words.Length == 0 ? string.Empty : $" ({words})")}";
    }

    /// <summary>Gets a reward of the guide (client/web/src/website.ts, rewardLine; client/web/src/ui/missionsWindow.ts, rewardText).</summary>
    /// <param name="zen">The Zen.</param>
    /// <param name="coins">The coins.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="items">The items.</param>
    /// <param name="itemName">Gives the name of an item.</param>
    /// <param name="view">For whom.</param>
    /// <param name="zenWord">The word for Zen; the game writes "zen" in English, the website "Zen".</param>
    /// <returns>The line; empty, when nothing is given.</returns>
    public static string Reward(int zen, int coins, CashShopCoinType coinType, IEnumerable<MissionItemReward> items, Func<int, int, string> itemName, PlayerPreviewView view, string zenWord = "Zen")
    {
        var parts = new List<string>();
        if (zen > 0)
        {
            parts.Add($"{Number(zen, view)} {zenWord}");
        }

        if (coins > 0)
        {
            parts.Add($"{Number(coins, view)} {CoinName(coinType)}");
        }

        parts.AddRange(items.Where(item => item.Count > 0).Select(item => $"{itemName(item.Group, item.Number)}{Level(item.Level)} x{item.Count}"));
        return string.Join(" · ", parts);
    }

    /// <summary>Gets a kit item for the chat (client/web/src/ui/onboardingWindow.ts, kitItems): stacks count their pieces.</summary>
    /// <param name="item">The item.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The words, for example "Apple x9".</returns>
    public static string KitItemInChat(StarterKitItem item, string name)
    {
        var total = item.Count * (item.Group == 14 && item.Durability > 1 ? item.Durability : 1);
        return $"{name}{Level(item.Level)}{(total > 1 ? $" x{total}" : string.Empty)}";
    }

    /// <summary>Gets a kit item for the website (client/web/src/website.ts, kitItemLine).</summary>
    /// <param name="item">The item.</param>
    /// <param name="name">Its name.</param>
    /// <param name="view">For whom.</param>
    /// <returns>The words, for example "Short Sword +3 (luck)".</returns>
    public static string KitItemOnWebsite(StarterKitItem item, string name, PlayerPreviewView view)
    {
        string?[] extras =
        [
            item.Skill ? view.L("skill", "kỹ năng") : null,
            item.Luck ? view.L("luck", "may mắn") : null,
            item.OptionLevel > 0 ? $"+{item.OptionLevel * 4}" : null,
            item.Group == 14 && item.Durability > 1 ? view.L($"stacks of {item.Durability}", $"chồng {item.Durability}") : null,
        ];
        var words = string.Join(", ", extras.OfType<string>());
        return $"{name}{Level(item.Level)}{(item.Count > 1 ? $" x{item.Count}" : string.Empty)}{(words.Length == 0 ? string.Empty : $" ({words})")}";
    }

    /// <summary>Gets how long a shop item lasts (client/web/src/websiteServerGuide.ts, catalogDuration): in the largest unit which fits evenly.</summary>
    /// <param name="duration">The duration; zero for ever.</param>
    /// <param name="view">For whom.</param>
    /// <returns>The words.</returns>
    public static string ShopDuration(TimeSpan duration, PlayerPreviewView view)
    {
        var seconds = (long)duration.TotalSeconds;
        if (seconds == 0)
        {
            return view.L("No time limit", "Không giới hạn thời gian");
        }

        var (size, en, vi) = seconds switch
        {
            _ when seconds % 86400 == 0 => (86400, "day", "ngày"),
            _ when seconds % 3600 == 0 => (3600, "hour", "giờ"),
            _ when seconds % 60 == 0 => (60, "minute", "phút"),
            _ => (1, "second", "giây"),
        };
        var amount = seconds / size;
        return $"{Number(amount, view)} {view.L(amount == 1 ? en : en + "s", vi)}";
    }

    /// <summary>Gets the text of a link on the website (client/web/src/websiteBrand.ts, readHttpsLink and applyWebsiteBrand).</summary>
    /// <param name="link">The link.</param>
    /// <returns>The name of the site; <c>null</c>, when the website doesn't show the link.</returns>
    public static string? WebsiteLink(string? link) =>
        link is { Length: > 0 and <= 200 } && !BadLinkSigns().IsMatch(link)
        && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0
            ? uri.IdnHost
            : null;

    /// <summary>Tells whether the website takes a colour (client/web/src/websiteBrand.ts, readWebsiteBrand); otherwise the theme's counts.</summary>
    /// <param name="color">The colour.</param>
    /// <param name="theme">The colour of the theme.</param>
    /// <returns>The colour which players see.</returns>
    public static string Color(string? color, string theme) => color?.Trim() is { } own && HexColor().IsMatch(own) ? own : theme;

    private static string Level(int level) => level > 0 ? $" +{level}" : string.Empty;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[\s\\<>""'\u0000-\u001f\u007f\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]")]
    private static partial Regex BadLinkSigns();

    [GeneratedRegex(@"^#[0-9a-fA-F]{6}\z")]
    private static partial Regex HexColor();
}
