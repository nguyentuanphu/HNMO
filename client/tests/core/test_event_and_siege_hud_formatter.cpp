#include <doctest/doctest.h>

#include "GameLogic/Events/EventAndSiegeHudFormatter.h"

using hnmo::gamelogic::events::EventCountdownState;
using hnmo::gamelogic::events::FormatEventCountdown;
using hnmo::gamelogic::events::FormatSiegeAndWarHud;
using hnmo::gamelogic::events::SelectCountdownThresholdSeconds;
using hnmo::gamelogic::events::SiegeAndWarHudState;
using hnmo::gamelogic::events::TimedEventKind;
using hnmo::gamelogic::events::TruncateUtf8Safe;

TEST_CASE("FormatEventCountdown formats EN/VI countdowns and deduplicates by threshold")
{
    CHECK(SelectCountdownThresholdSeconds(360) == -1);
    CHECK(SelectCountdownThresholdSeconds(300) == 300);
    CHECK(SelectCountdownThresholdSeconds(179) == 180);
    CHECK(SelectCountdownThresholdSeconds(0) == 0);

    EventCountdownState first{TimedEventKind::BloodCastle, 180, -2};
    const auto b1 = FormatEventCountdown(first, false);
    CHECK(b1.shouldAnnounce == true);
    CHECK(b1.thresholdSeconds == 180);
    CHECK(b1.formattedTime == "03:00");
    CHECK(b1.message == "Blood Castle opens in 03:00");

    // Same 180s bucket -> suppressed (anti-spam dedup)
    EventCountdownState repeat{TimedEventKind::BloodCastle, 150, 180};
    const auto b2 = FormatEventCountdown(repeat, false);
    CHECK(b2.shouldAnnounce == false);
    CHECK(b2.thresholdSeconds == 180);

    EventCountdownState openedVi{TimedEventKind::GoldenInvasion, -3, 10};
    const auto b3 = FormatEventCountdown(openedVi, true);
    CHECK(b3.shouldAnnounce == true);
    CHECK(b3.formattedTime == "00:00");
    CHECK(b3.message == "Binh Đoàn Rồng Vàng đã mở!");
}

TEST_CASE("TruncateUtf8Safe never splits multi-byte Vietnamese code points")
{
    const std::string vi = "ChiếnBinhĐạiViệt";
    const std::string cut = TruncateUtf8Safe(vi, 10);
    // 7 Vietnamese code points + "..." = 10 code points
    CHECK(cut == "ChiếnBi...");
    CHECK(TruncateUtf8Safe("Short", 10) == "Short");
    CHECK(TruncateUtf8Safe("ABCDEF", 3) == "ABC");
}

TEST_CASE("FormatSiegeAndWarHud clamps scores and formats EN/VI HUD lines")
{
    SiegeAndWarHudState state;
    state.isSiegeActive = true;
    state.crownHolderGuild = "HuyềnThoạiViệtNamMuOnline";
    state.sealSecondsRemaining = 45;
    state.attackerScore = 140;
    state.defenderScore = -5;
    state.guildWarOpponent = "RồngThiêng";

    const auto en = FormatSiegeAndWarHud(state, false, 12);
    CHECK(en.crownLine == "Crown: HuyềnThoạ...");
    CHECK(en.sealTimerLine == "Seal: 00:45");
    CHECK(en.scoreLine == "Score: ATK 100/100 - DEF 0/100");
    CHECK(en.warLine == "Guild War vs RồngThiêng");

    const auto vi = FormatSiegeAndWarHud(state, true, 12);
    CHECK(vi.crownLine == "Vương miện: HuyềnThoạ...");
    CHECK(vi.sealTimerLine == "Ấn: 00:45");
    CHECK(vi.scoreLine == "Điểm: Công 100/100 - Thủ 0/100");
    CHECK(vi.warLine == "Chiến hội vs RồngThiêng");
}
