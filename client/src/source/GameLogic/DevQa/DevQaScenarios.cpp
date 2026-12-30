// <copyright file="DevQaScenarios.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "GameLogic/DevQa/DevQaScenarios.h"

#include "json.hpp"

#include <algorithm>
#include <cctype>

namespace GameLogic::DevQa
{
namespace
{
using nlohmann::json;

std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
    {
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    }
    return out;
}

void RecordFinding(ScenarioRunSummary& summary, QaFinding finding)
{
    ++summary.counters.total;
    ++summary.counters.failed;
    if (finding.severity == "P0")
        ++summary.counters.p0;
    else if (finding.severity == "P1")
        ++summary.counters.p1;
    else
        ++summary.counters.p2;
    summary.findings.push_back(std::move(finding));
}

void RecordPass(ScenarioRunSummary& summary)
{
    ++summary.counters.total;
    ++summary.counters.passed;
}
} // namespace

std::vector<QaScenarioDefinition> DevQaScenarioRunner::BuiltInScenarios()
{
    return {
        {"new-player-full-flow", "Full New-Player Flow (7 classes)", "Luồng Tân Thủ Đầy Đủ (7 lớp)", 4, 7},
        {"all-maps-npc-merchant-sweep", "All-Maps NPC & Merchant Sweep", "Quét Click NPC Toàn Bản Đồ", 4, 7},
        {"cash-shop-197-sweep", "Cash Shop 197 Sweep", "Kiểm Tra X-Shop 197 Gói", 4, 7},
        {"combat-immortal-hp0-detector", "Combat & Immortal / HP=0 Detector", "Phát Hiện Quái Bất Tử & HP=0", 4, 7},
        {"ui-envi-mobile-390x844-sweep", "EN/VI & Mobile 390x844 UI Sweep", "Quét Giao Diện EN/VI & 390x844", 4, 7},
        {"multi-bot-load-trade-event-stress", "Multi-Bot Load / Trade / Event Stress", "Tải Nhiều Bot / Giao Dịch / Sự Kiện", 4, 7},
    };
}

std::vector<QaScenarioDefinition> DevQaScenarioRunner::ParseScenariosJson(std::string_view jsonText)
{
    const json doc = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_array())
    {
        return {};
    }

    std::vector<QaScenarioDefinition> out;
    for (const auto& item : doc)
    {
        if (!item.is_object() ||
            !item.contains("scenarioId") || !item["scenarioId"].is_string() ||
            !item.contains("titleEn") || !item["titleEn"].is_string() ||
            !item.contains("titleVi") || !item["titleVi"].is_string())
        {
            return {};
        }
        QaScenarioDefinition def;
        def.scenarioId = item["scenarioId"].get<std::string>();
        def.titleEn = item["titleEn"].get<std::string>();
        def.titleVi = item["titleVi"].get<std::string>();
        if (item.contains("maxClassesClassic") && item["maxClassesClassic"].is_number_integer())
            def.maxClassesClassic = item["maxClassesClassic"].get<int>();
        if (item.contains("maxClassesModern") && item["maxClassesModern"].is_number_integer())
            def.maxClassesModern = item["maxClassesModern"].get<int>();
        out.push_back(std::move(def));
    }
    return out;
}

ScenarioRunSummary DevQaScenarioRunner::RunScenario(
    std::string_view scenarioId,
    const DevQaBotDriver& driver,
    const ScenarioProbeInputs& probes)
{
    ScenarioRunSummary summary;
    if (!driver.HasActiveVerifiedLease())
    {
        summary.errorCode = "unauthorized_no_lease";
        return summary;
    }

    summary.executed = true;
    const bool isClassic = ToLowerAscii(probes.seasonCode).find("classic") != std::string::npos ||
                           probes.seasonCode == "0.97d";

    if (scenarioId == "new-player-full-flow")
    {
        const int requiredClasses = isClassic ? 4 : 7;
        if (probes.classesVerified < requiredClasses)
        {
            RecordFinding(summary, {
                "P0",
                "NEW_PLAYER_CLASS_GAP",
                "Expected classes did not complete new-player loop",
                "Chưa đủ số lớp hoàn thành vòng tân thủ",
                0,
                125,
                125,
                {},
                {},
            });
        }
        else
        {
            RecordPass(summary);
        }
    }
    else if (scenarioId == "all-maps-npc-merchant-sweep")
    {
        if (probes.npcProbes.empty())
        {
            RecordPass(summary);
        }
        for (const auto& npc : probes.npcProbes)
        {
            if (isClassic && npc.mapId > 16)
            {
                RecordFinding(summary, {
                    "P0",
                    "CLASSIC_MAP_BOUNDS",
                    "Post-0.97d map leaked into Classic sweep",
                    "Bản đồ ngoài Classic 0.97d bị lọt vào quét",
                    npc.mapId,
                    0,
                    0,
                    {},
                    {},
                });
                continue;
            }
            const bool isDeviasIndoor = (npc.mapId == 2 && (npc.npcTile == 3 || npc.npcTile >= 10));
            const bool isHeroIndoor = (npc.mapId == 2 && (npc.heroTile == 3 || npc.heroTile >= 10));
            const bool selectionAllowed =
                !isDeviasIndoor || isHeroIndoor || npc.distanceTiles <= 5.0f;
            if (!selectionAllowed || !npc.clickOpened)
            {
                RecordFinding(summary, {
                    "P0",
                    "NPC_COUNTER_CLICK_BLOCKED",
                    "NPC click blocked across counter or indoor tile",
                    "Không click mở được NPC đứng sau quầy hoặc trong nhà",
                    npc.mapId,
                    186,
                    47,
                    {},
                    {},
                });
            }
            else
            {
                RecordPass(summary);
            }
        }
    }
    else if (scenarioId == "cash-shop-197-sweep")
    {
        if (probes.cashShop.loadedPackageCount < probes.cashShop.expectedPackageCount ||
            probes.cashShop.falseNotForSaleErrors > 0 ||
            probes.cashShop.hiddenPackageAppearedInUi)
        {
            RecordFinding(summary, {
                "P0",
                "CASH_SHOP_CATALOG_PARITY",
                "Cash Shop catalog parity or hidden package filter failed",
                "Danh mục X-Shop sai số lượng gói hoặc hiển thị gói đã tắt",
                0,
                0,
                0,
                {},
                {},
            });
        }
        else
        {
            RecordPass(summary);
        }
    }
    else if (scenarioId == "combat-immortal-hp0-detector")
    {
        if (probes.combatSamples.empty())
        {
            RecordPass(summary);
        }
        for (const auto& s : probes.combatSamples)
        {
            if (s.mobHealedToFullOnLeash && s.timeSinceLastHitMs < 10000)
            {
                RecordFinding(summary, {
                    "P0",
                    "IMMORTAL_LEASH_REGRESSION",
                    "Monster healed to full before 10s no-hit timeout",
                    "Quái tự hồi đầy máu trước hạn 10 giây không bị đánh",
                    0,
                    0,
                    0,
                    {},
                    {},
                });
            }
            else if (s.unitAlive && s.currentHp > 0.0f && s.displayedHp <= 0)
            {
                RecordFinding(summary, {
                    "P0",
                    "ALIVE_HP_ZERO_REGRESSION",
                    "Alive character/mob displayed HP = 0 rounding regression",
                    "Nhân vật hoặc quái còn sống nhưng hiển thị HP = 0",
                    0,
                    0,
                    0,
                    {},
                    {},
                });
            }
            else
            {
                RecordPass(summary);
            }
        }
    }
    else if (scenarioId == "ui-envi-mobile-390x844-sweep")
    {
        if (!probes.uiSweep.hasAllEnViLabels || probes.uiSweep.containsGitHubLinks ||
            probes.uiSweep.overflowElementCount > 0 || probes.uiSweep.minTouchTargetPx < 44)
        {
            RecordFinding(summary, {
                "P1",
                "UI_SWEEP_LAYOUT_OR_I18N",
                "EN/VI parity, hygiene link, or touch/viewport bounds failed",
                "Lỗi song ngữ EN/VI, tràn khung hoặc nút nhỏ hơn 44px",
                0,
                0,
                0,
                {},
                {},
            });
        }
        else
        {
            RecordPass(summary);
        }
    }
    else if (scenarioId == "multi-bot-load-trade-event-stress")
    {
        if (probes.tradeStress.preTradeTotalZen != probes.tradeStress.postTradeTotalZen ||
            probes.tradeStress.preTradeTotalItems != probes.tradeStress.postTradeTotalItems ||
            probes.tradeStress.unexpectedDisconnects > 0)
        {
            RecordFinding(summary, {
                "P0",
                "TRADE_DUPE_OR_LOSS",
                "Multi-bot trade conservation or connection stability failed",
                "Giao dịch nhiều bot sai lệch Zen/vật phẩm hoặc mất kết nối",
                0,
                0,
                0,
                {},
                {},
            });
        }
        else
        {
            RecordPass(summary);
        }
    }
    else
    {
        summary.executed = false;
        summary.errorCode = "unknown_scenario";
        return summary;
    }

    summary.passed = (summary.counters.failed == 0 && summary.counters.p0 == 0);
    return summary;
}

ScenarioRunSummary DevQaScenarioRunner::RunAllBuiltInScenarios(
    const DevQaBotDriver& driver,
    const ScenarioProbeInputs& probes)
{
    ScenarioRunSummary totalSummary;
    if (!driver.HasActiveVerifiedLease())
    {
        totalSummary.errorCode = "unauthorized_no_lease";
        return totalSummary;
    }

    totalSummary.executed = true;
    for (const auto& def : BuiltInScenarios())
    {
        const auto part = RunScenario(def.scenarioId, driver, probes);
        totalSummary.counters.total += part.counters.total;
        totalSummary.counters.passed += part.counters.passed;
        totalSummary.counters.failed += part.counters.failed;
        totalSummary.counters.p0 += part.counters.p0;
        totalSummary.counters.p1 += part.counters.p1;
        totalSummary.counters.p2 += part.counters.p2;
        totalSummary.findings.insert(totalSummary.findings.end(), part.findings.begin(), part.findings.end());
    }
    totalSummary.passed = (totalSummary.counters.failed == 0 && totalSummary.counters.p0 == 0);
    return totalSummary;
}
} // namespace GameLogic::DevQa
