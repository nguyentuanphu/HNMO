#include "EventAndSiegeHudFormatter.h"

#include <algorithm>
#include <array>

namespace hnmo::gamelogic::events
{
namespace
{

std::string FormatMmSs(int totalSeconds)
{
    const int safe = std::max(0, totalSeconds);
    const int mins = safe / 60;
    const int secs = safe % 60;
    std::string mm = (mins < 10 ? "0" : "") + std::to_string(mins);
    std::string ss = (secs < 10 ? "0" : "") + std::to_string(secs);
    return mm + ":" + ss;
}

std::size_t CountUtf8CodePoints(const std::string& text)
{
    std::size_t count = 0;
    for (unsigned char ch : text)
    {
        if ((ch & 0xC0u) != 0x80u)
        {
            ++count;
        }
    }
    return count;
}

std::string SliceUtf8CodePoints(const std::string& text, std::size_t maxCodePoints)
{
    if (maxCodePoints == 0)
    {
        return {};
    }
    std::size_t seen = 0;
    std::size_t byteEnd = 0;
    while (byteEnd < text.size())
    {
        const unsigned char ch = static_cast<unsigned char>(text[byteEnd]);
        if ((ch & 0xC0u) != 0x80u)
        {
            if (seen == maxCodePoints)
            {
                break;
            }
            ++seen;
        }
        ++byteEnd;
    }
    return text.substr(0, byteEnd);
}

} // namespace

std::string EventDisplayName(TimedEventKind kind, bool useVietnamese)
{
    switch (kind)
    {
    case TimedEventKind::BloodCastle:
        return useVietnamese ? "Lâu Đài Máu" : "Blood Castle";
    case TimedEventKind::DevilSquare:
        return useVietnamese ? "Quảng Trường Quỷ" : "Devil Square";
    case TimedEventKind::ChaosCastle:
        return useVietnamese ? "Hỗn Nguyên Lâu" : "Chaos Castle";
    case TimedEventKind::GoldenInvasion:
        return useVietnamese ? "Binh Đoàn Rồng Vàng" : "Golden Invasion";
    default:
        return useVietnamese ? "Sự kiện" : "Event";
    }
}

int SelectCountdownThresholdSeconds(int remainingSeconds)
{
    if (remainingSeconds <= 0)
    {
        return 0;
    }
    static constexpr std::array<int, 5> kThresholds = {10, 30, 60, 180, 300};
    for (int t : kThresholds)
    {
        if (remainingSeconds <= t)
        {
            return t;
        }
    }
    return -1;
}

std::string TruncateUtf8Safe(const std::string& text, std::size_t maxCodePoints)
{
    const std::size_t total = CountUtf8CodePoints(text);
    if (total <= maxCodePoints)
    {
        return text;
    }
    if (maxCodePoints <= 3)
    {
        return SliceUtf8CodePoints(text, maxCodePoints);
    }
    return SliceUtf8CodePoints(text, maxCodePoints - 3) + "...";
}

EventCountdownBanner FormatEventCountdown(const EventCountdownState& state, bool useVietnamese)
{
    EventCountdownBanner banner;
    banner.thresholdSeconds = SelectCountdownThresholdSeconds(state.remainingSeconds);
    banner.shouldAnnounce =
        banner.thresholdSeconds >= 0 && banner.thresholdSeconds != state.lastAnnouncedThreshold;
    banner.formattedTime = FormatMmSs(state.remainingSeconds);

    const std::string name = EventDisplayName(state.kind, useVietnamese);
    if (state.remainingSeconds <= 0)
    {
        banner.message = useVietnamese
            ? (name + " đã mở!")
            : (name + " is now open!");
    }
    else
    {
        banner.message = useVietnamese
            ? (name + " mở sau " + banner.formattedTime)
            : (name + " opens in " + banner.formattedTime);
    }
    return banner;
}

SiegeAndWarHudSummary FormatSiegeAndWarHud(
    const SiegeAndWarHudState& state,
    bool useVietnamese,
    std::size_t maxNameChars)
{
    SiegeAndWarHudSummary summary;
    const std::string crownName = state.crownHolderGuild.empty()
        ? (useVietnamese ? "Chưa có" : "None")
        : TruncateUtf8Safe(state.crownHolderGuild, maxNameChars);

    summary.crownLine = useVietnamese
        ? ("Vương miện: " + crownName)
        : ("Crown: " + crownName);

    const int safeSeal = std::max(0, state.sealSecondsRemaining);
    summary.sealTimerLine = useVietnamese
        ? ("Ấn: " + FormatMmSs(safeSeal))
        : ("Seal: " + FormatMmSs(safeSeal));

    const int atk = std::clamp(state.attackerScore, 0, 100);
    const int def = std::clamp(state.defenderScore, 0, 100);
    summary.scoreLine = useVietnamese
        ? ("Điểm: Công " + std::to_string(atk) + "/100 - Thủ " + std::to_string(def) + "/100")
        : ("Score: ATK " + std::to_string(atk) + "/100 - DEF " + std::to_string(def) + "/100");

    if (!state.guildWarOpponent.empty())
    {
        const std::string opp = TruncateUtf8Safe(state.guildWarOpponent, maxNameChars);
        summary.warLine = useVietnamese
            ? ("Chiến hội vs " + opp)
            : ("Guild War vs " + opp);
    }
    else
    {
        summary.warLine = useVietnamese ? "Chiến hội: Đang chờ" : "Guild War: Idle";
    }

    return summary;
}

} // namespace hnmo::gamelogic::events
