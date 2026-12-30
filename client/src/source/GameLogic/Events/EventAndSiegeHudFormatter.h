#pragma once

#include <cstddef>
#include <cstdint>
#include <string>

namespace hnmo::gamelogic::events
{

enum class TimedEventKind : std::uint8_t
{
    BloodCastle = 0,
    DevilSquare = 1,
    ChaosCastle = 2,
    GoldenInvasion = 3,
};

struct EventCountdownState
{
    TimedEventKind kind = TimedEventKind::BloodCastle;
    int remainingSeconds = 0;
    int lastAnnouncedThreshold = -2;
};

struct EventCountdownBanner
{
    bool shouldAnnounce = false;
    int thresholdSeconds = -1;
    std::string formattedTime;
    std::string message;
};

struct SiegeAndWarHudState
{
    bool isSiegeActive = false;
    std::string crownHolderGuild;
    int sealSecondsRemaining = 0;
    int attackerScore = 0;
    int defenderScore = 0;
    std::string guildWarOpponent;
};

struct SiegeAndWarHudSummary
{
    std::string crownLine;
    std::string sealTimerLine;
    std::string scoreLine;
    std::string warLine;
};

std::string EventDisplayName(TimedEventKind kind, bool useVietnamese = false);

int SelectCountdownThresholdSeconds(int remainingSeconds);

std::string TruncateUtf8Safe(const std::string& text, std::size_t maxCodePoints);

EventCountdownBanner FormatEventCountdown(const EventCountdownState& state, bool useVietnamese = false);

SiegeAndWarHudSummary FormatSiegeAndWarHud(
    const SiegeAndWarHudState& state,
    bool useVietnamese = false,
    std::size_t maxNameChars = 18);

} // namespace hnmo::gamelogic::events
