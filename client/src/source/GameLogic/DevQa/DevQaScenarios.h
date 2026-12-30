// <copyright file="DevQaScenarios.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include "GameLogic/DevQa/DevQaBotStudio.h"

#include <cstdint>
#include <string>
#include <string_view>
#include <vector>

namespace GameLogic::DevQa
{
struct QaScenarioDefinition
{
    std::string scenarioId;
    std::string titleEn;
    std::string titleVi;
    int maxClassesClassic = 4;
    int maxClassesModern = 7;
};

struct DeviasCounterNpcProbe
{
    std::string npcName;
    int mapId = 2;
    int npcTile = 3;
    int heroTile = 0;
    float distanceTiles = 3.0f;
    bool clickOpened = false;
};

struct CashShopProbeState
{
    int expectedPackageCount = 197;
    int loadedPackageCount = 197;
    int loadedOptionCount = 323;
    int falseNotForSaleErrors = 0;
    bool hiddenPackageAppearedInUi = false;
};

struct CombatTelemetrySample
{
    std::int64_t timeSinceLastHitMs = 0;
    bool mobHealedToFullOnLeash = false;
    bool unitAlive = true;
    float currentHp = 1.0f;
    int displayedHp = 1;
};

struct UiSweepSample
{
    bool hasAllEnViLabels = true;
    bool containsGitHubLinks = false;
    int viewportWidth = 390;
    int viewportHeight = 844;
    int overflowElementCount = 0;
    int minTouchTargetPx = 44;
};

struct TradeStressSample
{
    int visibleBots = 0;
    int swarmBots = 0;
    std::int64_t preTradeTotalZen = 0;
    std::int64_t postTradeTotalZen = 0;
    int preTradeTotalItems = 0;
    int postTradeTotalItems = 0;
    int unexpectedDisconnects = 0;
};

struct ScenarioProbeInputs
{
    std::string seasonCode = "s6.3";
    int classesVerified = 7;
    std::vector<DeviasCounterNpcProbe> npcProbes;
    CashShopProbeState cashShop{};
    std::vector<CombatTelemetrySample> combatSamples;
    UiSweepSample uiSweep{};
    TradeStressSample tradeStress{};
};

struct ScenarioRunSummary
{
    bool executed = false;
    bool passed = false;
    QaRunCounters counters{};
    std::vector<QaFinding> findings;
    std::string errorCode;
};

/**
 * Shared 6-scenario JSON runner and deterministic regression detectors (DQB-T05) for Desktop C++.
 */
class DevQaScenarioRunner
{
public:
    [[nodiscard]] static std::vector<QaScenarioDefinition> BuiltInScenarios();
    [[nodiscard]] static std::vector<QaScenarioDefinition> ParseScenariosJson(std::string_view jsonText);

    [[nodiscard]] static ScenarioRunSummary RunScenario(
        std::string_view scenarioId,
        const DevQaBotDriver& driver,
        const ScenarioProbeInputs& probes);

    [[nodiscard]] static ScenarioRunSummary RunAllBuiltInScenarios(
        const DevQaBotDriver& driver,
        const ScenarioProbeInputs& probes);
};
} // namespace GameLogic::DevQa
