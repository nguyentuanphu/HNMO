// <copyright file="test_ping_display.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "doctest.h"

#include "UI/HUD/PingDisplay.h"

using namespace UI::Hud;

TEST_CASE("PingDisplayTracker matches web networkQualityIndicator thresholds and EN/VI wording")
{
    PingDisplayTracker tracker(20);

    // Disconnected initially.
    auto snap = tracker.GetSnapshot();
    CHECK_FALSE(snap.connected);
    CHECK(snap.textEn == "Disconnected");
    CHECK(snap.textVi == "Mất kết nối");

    // Connected via server ping arrival but no RTT probe yet -> never fakes latency.
    tracker.RecordServerPingArrival(1000);
    snap = tracker.GetSnapshot();
    CHECK(snap.connected);
    CHECK_FALSE(snap.medianRttMs.has_value());
    CHECK(snap.textEn == "Ping --");
    CHECK(snap.textVi == "Ping --");

    // Good tier (< 80ms).
    tracker.RecordPingMs(42);
    snap = tracker.GetSnapshot();
    CHECK(snap.tier == NetworkQualityTier::Good);
    CHECK(snap.medianRttMs == 42);
    CHECK(snap.textEn == "Good · Ping 42ms");
    CHECK(snap.textVi == "Tốt · Ping 42ms");
    CHECK(snap.tooltipEn == "Good · Ping 42ms (P95 42ms, loss 0%)");
    CHECK(snap.tooltipVi == "Tốt · Ping 42ms (P95 42ms, mất gói 0%)");

    // Fair tier (80..180ms).
    tracker.Reset();
    tracker.RecordPingMs(120);
    snap = tracker.GetSnapshot();
    CHECK(snap.tier == NetworkQualityTier::Fair);
    CHECK(snap.textEn == "Fair · Ping 120ms");
    CHECK(snap.textVi == "Trung bình · Ping 120ms");

    // Poor tier (> 180ms) with packet loss.
    tracker.Reset();
    tracker.RecordPingMs(250);
    tracker.RecordLoss();
    snap = tracker.GetSnapshot();
    CHECK(snap.tier == NetworkQualityTier::Poor);
    CHECK(snap.packetLossPercent == 50);
    CHECK(snap.textEn == "Poor · Ping 250ms");
    CHECK(snap.textVi == "Kém · Ping 250ms");
    CHECK(snap.tooltipEn == "Poor · Ping 250ms (P95 250ms, loss 50%)");
    CHECK(snap.tooltipVi == "Kém · Ping 250ms (P95 250ms, mất gói 50%)");

    // F5 86 round-trip echo packet builds and records live RTT cleanly.
    tracker.Reset();
    std::uint8_t pkt[kPingEchoPacketSize]{};
    CHECK(PingDisplayTracker::BuildPingEchoPacket(10000, pkt));
    CHECK(tracker.ShouldSendEcho(10000));
    CHECK_FALSE(tracker.ShouldSendEcho(12000));
    CHECK_FALSE(tracker.ShouldSendEcho(15000)); // In-flight probe blocks duplicate send.
    CHECK(tracker.HandlePingEchoPacket(pkt, sizeof(pkt), 10037));
    snap = tracker.GetSnapshot();
    CHECK(snap.connected);
    CHECK(snap.medianRttMs == 37);
    CHECK(snap.textEn == "Good · Ping 37ms");
    CHECK(snap.textVi == "Tốt · Ping 37ms");

    // Missing reply for >= 10 seconds records loss and frees next probe.
    CHECK(tracker.ShouldSendEcho(20000));
    CHECK_FALSE(tracker.CheckEchoTimeout(29999));
    CHECK(tracker.CheckEchoTimeout(30000));
    snap = tracker.GetSnapshot();
    CHECK(snap.packetLossPercent == 50);

    // Disconnect reset clears old samples and returns Disconnected.
    tracker.Reset();
    snap = tracker.GetSnapshot();
    CHECK_FALSE(snap.connected);
    CHECK(snap.sampleCount == 0);
    CHECK(snap.packetLossPercent == 0);
}
