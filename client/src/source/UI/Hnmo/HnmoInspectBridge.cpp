// <copyright file="HnmoInspectBridge.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "stdafx.h"
#include "UI/Hnmo/HnmoInspectBridge.h"

#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "Network/Server/WSclient.h"
#include "UI/QoL/EquipmentInspectWindow.h"
#include "UI/QoL/EventsTimetableWindow.h"

#include "json.hpp"

#include <algorithm>
#include <string>
#include <string_view>
#include <vector>

namespace mu::ui::hnmo
{
namespace
{
constexpr std::uint8_t kHnmoGroup = 0xF5;
constexpr std::uint8_t kInspectSubCode = 0x7D;
constexpr std::uint8_t kInspectPrivacySubCode = 0x7E;

void SendHnmoJson(std::uint8_t subCode, const std::string& jsonPayload)
{
    if (SocketClient == nullptr || jsonPayload.size() > 256)
    {
        return;
    }

    const std::size_t totalLen = 5 + jsonPayload.size();
    std::vector<std::uint8_t> packet(totalLen);
    packet[0] = 0xC2;
    packet[1] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFF);
    packet[2] = static_cast<std::uint8_t>(totalLen & 0xFF);
    packet[3] = kHnmoGroup;
    packet[4] = subCode;
    std::copy(jsonPayload.begin(), jsonPayload.end(), packet.begin() + 5);
    SocketClient->Send(packet.data(), static_cast<int32_t>(packet.size()));
}

std::string ExtractJson(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size <= 5)
    {
        return {};
    }
    const std::size_t payloadLen = size - 5;
    std::string out(reinterpret_cast<const char*>(data + 5), payloadLen);
    while (!out.empty() && out.back() == '\0')
    {
        out.pop_back();
    }
    return out;
}
} // namespace

void HnmoInspectBridge::Install()
{
    static bool s_installed = false;
    if (s_installed)
    {
        return;
    }
    s_installed = true;

    auto& inspectWin = UI::QoL::GlobalEquipmentInspectWindow();
    inspectWin.SetInspectFetcher(
        [](std::string_view targetName, std::string_view /*realmKey*/, std::string_view locale) -> std::string {
            nlohmann::json body{
                {"targetName", std::string(targetName)},
                {"lang", std::string(locale)},
            };
            SendHnmoJson(kInspectSubCode, body.dump());
            // Result arrives asynchronously in HandleInspectPacket (F5 7D).
            return {};
        });

    inspectWin.SetPrivacyUpdater(
        [](std::string_view /*realmKey*/, std::string_view /*characterName*/, bool hideEquipment, bool applyToAccount) -> std::string {
            nlohmann::json body{
                {"action", "set"},
                {"hideEquipment", hideEquipment},
                {"applyToAccount", applyToAccount},
            };
            SendHnmoJson(kInspectPrivacySubCode, body.dump());
            // Authoritative confirmation arrives asynchronously in HandlePrivacyPacket (F5 7E).
            return {};
        });

    auto& timetableWin = UI::QoL::GlobalEventsTimetableWindow();
    timetableWin.SetTimetableFetcher(
        [](std::string_view /*realmKey*/, std::string_view /*ifNoneMatchEtag*/) -> std::string {
            if (SocketClient != nullptr)
            {
                SocketClient->ToGameServer()->SendHnmoTimetableCommand(HnmoTimetableActionType::Request, u"");
            }
            return {};
        });
}

void HnmoInspectBridge::HandleInspectPacket(const std::uint8_t* data, std::size_t size)
{
    const std::string jsonText = ExtractJson(data, size);
    if (jsonText.empty())
    {
        return;
    }
    const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
    std::string_view season = "s6.3";
    switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
    {
    case GameLogic::SeasonNine::RealmKey::Classic:
        season = "classic";
        break;
    case GameLogic::SeasonNine::RealmKey::SeasonNine:
        season = "s9";
        break;
    case GameLogic::SeasonNine::RealmKey::Arena:
        season = "arena";
        break;
    case GameLogic::SeasonNine::RealmKey::SeasonSix:
    default:
        season = s9State.IsClassicRealm()
            ? "classic"
            : (s9State.IsSeasonNineRealm() ? "s9" : "s6.3");
        break;
    }
    UI::QoL::GlobalEquipmentInspectWindow().LoadInspectResponseJson(jsonText, season);
}

void HnmoInspectBridge::HandlePrivacyPacket(const std::uint8_t* data, std::size_t size)
{
    const std::string jsonText = ExtractJson(data, size);
    if (jsonText.empty())
    {
        return;
    }
    UI::QoL::GlobalEquipmentInspectWindow().ApplyPrivacyResponseJson(jsonText);
}
} // namespace mu::ui::hnmo
