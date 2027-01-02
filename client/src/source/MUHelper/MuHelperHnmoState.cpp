#include "stdafx.h"
#include "MUHelper/MuHelperHnmoState.h"

#include "Core/Utilities/Log/MuLogger.h"
#include "Data/GameConfig/ClientConfigPath.h"
#include "json.hpp"

#include <algorithm>
#include <cctype>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iterator>

namespace MUHelper
{
    namespace
    {
        using nlohmann::json;

        void ParseFeature(const json& features, const char* key, UltimateFeatureAccess& out)
        {
            if (!features.contains(key) || !features[key].is_object())
                return;
            const auto& obj = features[key];
            out.mode = obj.value("mode", out.mode);
            out.allowed = obj.value("allowed", out.allowed);
            out.vipRequired = obj.value("vipRequired", out.vipRequired);
            out.requiredVipLevel = obj.value("requiredVipLevel", out.requiredVipLevel);
        }
    }

    bool HnmoAutoPlayState::HandlePolicyPacket(const std::uint8_t* data, std::size_t size)
    {
        if (data == nullptr || size <= 5 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x57)
            return false;

        const char* start = reinterpret_cast<const char*>(data + 5);
        const std::size_t maxLen = size - 5;
        const void* nul = std::memchr(start, '\0', maxLen);
        const std::size_t len = nul != nullptr ? static_cast<std::size_t>(static_cast<const char*>(nul) - start) : maxLen;
        if (len == 0)
            return false;

        const json parsed = json::parse(start, start + len, nullptr, false);
        if (parsed.is_discarded() || !parsed.is_object())
            return false;

        UltimateAutoPlayPolicy next;
        next.v = parsed.value("v", 2);
        next.enabled = parsed.value("enabled", true);
        next.isVip = parsed.value("isVip", false);
        next.vipLevel = parsed.value("vipLevel", next.isVip ? 1 : 0);
        if (parsed.contains("features") && parsed["features"].is_object())
        {
            const auto& f = parsed["features"];
            ParseFeature(f, "sparkleGuide", next.sparkleGuide);
            ParseFeature(f, "extrasTown", next.extrasTown);
            ParseFeature(f, "manaSdPotions", next.manaSdPotions);
            ParseFeature(f, "jewelDeposit", next.jewelDeposit);
            ParseFeature(f, "targetPriority", next.targetPriority);
            ParseFeature(f, "patrol", next.patrol);
            ParseFeature(f, "survival", next.survival);
            ParseFeature(f, "bossFocus", next.bossFocus);
            ParseFeature(f, "presetsStats", next.presetsStats);
        }

        m_policy = next;
        return true;
    }

    namespace
    {
        std::vector<std::uint8_t> EncodeF5Packet(std::uint8_t subCode, const nlohmann::json& payload)
        {
            const std::string jsonText = payload.dump();
            const std::size_t totalLen = 5 + jsonText.size();
            std::vector<std::uint8_t> packet(totalLen);
            packet[0] = 0xC2;
            packet[1] = static_cast<std::uint8_t>((totalLen >> 8) & 0xFFu);
            packet[2] = static_cast<std::uint8_t>(totalLen & 0xFFu);
            packet[3] = 0xF5;
            packet[4] = subCode;
            std::copy(jsonText.begin(), jsonText.end(), packet.begin() + 5);
            return packet;
        }

        bool ParseAllowedFlag(const nlohmann::json& parsed, const char* primaryKey, const char* altKey, const char* featureKey, bool fallback)
        {
            if (parsed.contains(primaryKey) && parsed[primaryKey].is_boolean())
                return parsed[primaryKey].get<bool>();
            if (parsed.contains(altKey) && parsed[altKey].is_boolean())
                return parsed[altKey].get<bool>();
            if (parsed.contains("features") && parsed["features"].is_object())
            {
                const auto& f = parsed["features"];
                if (f.contains(featureKey) && f[featureKey].is_boolean())
                    return f[featureKey].get<bool>();
            }
            return fallback;
        }
    }

    bool HnmoAutoPlayState::HandlePrefsPacket(const std::uint8_t* data, std::size_t size)
    {
        if (data == nullptr || size <= 5 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x85)
            return false;

        const char* start = reinterpret_cast<const char*>(data + 5);
        const std::size_t maxLen = size - 5;
        const void* nul = std::memchr(start, '\0', maxLen);
        const std::size_t len = nul != nullptr ? static_cast<std::size_t>(static_cast<const char*>(nul) - start) : maxLen;
        if (len == 0)
            return false;

        const json parsed = json::parse(start, start + len, nullptr, false);
        if (parsed.is_discarded() || !parsed.is_object())
            return false;

        const bool ok = parsed.value("ok", true);
        std::string error;
        if (parsed.contains("error") && parsed["error"].is_string())
            error = parsed["error"].get<std::string>();

        const HnmoAutoPlayPrefs& base = ok ? m_prefs : m_confirmedPrefs;
        HnmoAutoPlayPrefs next = base;
        next.allowAutoReset = parsed.contains("allowAutoReset") && parsed["allowAutoReset"].is_boolean()
            ? parsed["allowAutoReset"].get<bool>()
            : false;
        next.allowAfkSummary = parsed.contains("allowAfkSummary") && parsed["allowAfkSummary"].is_boolean()
            ? parsed["allowAfkSummary"].get<bool>()
            : false;
        next.allowAutoMapProgression = ParseAllowedFlag(parsed, "allowAutoMapProgression", "autoMapProgressionAllowed", "autoMapProgression", base.allowAutoMapProgression);
        next.allowAutoJoinEvents = ParseAllowedFlag(parsed, "allowAutoJoinEvents", "autoJoinEventsAllowed", "autoJoinEvents", base.allowAutoJoinEvents);

        auto boolOr = [&](const char* key, bool fallback) {
            return parsed.contains(key) && parsed[key].is_boolean() ? parsed[key].get<bool>() : fallback;
        };
        auto intOr = [&](const char* key, int fallback) {
            return parsed.contains(key) && parsed[key].is_number_integer() ? parsed[key].get<int>() : fallback;
        };

        next.autoReset = boolOr("autoReset", base.autoReset);
        next.autoResetStopAt = std::max(0, intOr("autoResetStopAt", base.autoResetStopAt));
        next.afkSummary = boolOr("afkSummary", base.afkSummary);
        next.autoStatEnabled = boolOr("autoStatEnabled", base.autoStatEnabled);
        next.strPercent = intOr("strPercent", base.strPercent);
        next.agiPercent = intOr("agiPercent", base.agiPercent);
        next.vitPercent = intOr("vitPercent", base.vitPercent);
        next.enePercent = intOr("enePercent", base.enePercent);
        next.cmdPercent = intOr("cmdPercent", base.cmdPercent);
        next.antiPkRetreat = boolOr("antiPkRetreat", base.antiPkRetreat);
        next.autoMapProgression = boolOr("autoMapProgression", base.autoMapProgression);
        next.autoJoinEvents = boolOr("autoJoinEvents", base.autoJoinEvents);

        const bool isFirstReply = !m_serverOfflevelPrefs.received;
        ServerOfflevelPrefs serverOfflevel = m_serverOfflevelPrefs;
        serverOfflevel.received = true;
        const bool hasRetreatHp = parsed.contains("retreatBelowHpPercent") && parsed["retreatBelowHpPercent"].is_number_integer();
        const bool hasReturnAfterDeath = parsed.contains("returnAfterDeath") && parsed["returnAfterDeath"].is_boolean();
        const bool hasTownTrip = parsed.contains("townTripForPotionsAndRepair") && parsed["townTripForPotionsAndRepair"].is_boolean();
        const bool hasAutoStop = parsed.contains("autoStopMinutes") && parsed["autoStopMinutes"].is_number_integer();
        const bool hasJewelsToVault = parsed.contains("jewelsToVault") && parsed["jewelsToVault"].is_boolean();
        const bool hasUseSdPotion = parsed.contains("useSdPotion") && parsed["useSdPotion"].is_boolean();

        if (hasRetreatHp)
            serverOfflevel.retreatBelowHpPercent = std::clamp(parsed["retreatBelowHpPercent"].get<int>(), 0, 95);
        if (hasReturnAfterDeath)
            serverOfflevel.returnAfterDeath = parsed["returnAfterDeath"].get<bool>();
        if (hasTownTrip)
            serverOfflevel.townTripForPotionsAndRepair = parsed["townTripForPotionsAndRepair"].get<bool>();
        else
            serverOfflevel.townTripForPotionsAndRepair = std::nullopt;
        if (hasAutoStop)
            serverOfflevel.autoStopMinutes = std::clamp(parsed["autoStopMinutes"].get<int>(), 0, 1440);
        if (hasJewelsToVault)
            serverOfflevel.jewelsToVault = parsed["jewelsToVault"].get<bool>();
        if (hasUseSdPotion)
            serverOfflevel.useSdPotion = parsed["useSdPotion"].get<bool>();
        m_serverOfflevelPrefs = serverOfflevel;

        if (isFirstReply)
        {
            if (!(m_offlevelDirtyMask & OfflevelDirtyBit::RetreatHp) && hasRetreatHp)
                m_settings.retreatHpPercent = serverOfflevel.retreatBelowHpPercent;
            if (!(m_offlevelDirtyMask & OfflevelDirtyBit::ReturnAfterDeath) && hasReturnAfterDeath)
                m_settings.autoReturnAfterDeath = serverOfflevel.returnAfterDeath;
            if (!(m_offlevelDirtyMask & OfflevelDirtyBit::TownTrip) && hasTownTrip)
            {
                const bool val = *serverOfflevel.townTripForPotionsAndRepair;
                m_settings.returnWhenOutOfPotions = val;
                m_settings.returnWhenBagFull = val;
                m_settings.sellJunk = val;
            }
            if (!(m_offlevelDirtyMask & OfflevelDirtyBit::AutoStopMinutes) && hasAutoStop)
                m_settings.stopAfterMinutes = serverOfflevel.autoStopMinutes;
            if (!(m_offlevelDirtyMask & OfflevelDirtyBit::JewelsToVault) && hasJewelsToVault)
                m_settings.autoDepositJewels = serverOfflevel.jewelsToVault;
            if (!(m_offlevelDirtyMask & OfflevelDirtyBit::UseSdPotion) && hasUseSdPotion)
                m_settings.useSdPotion = serverOfflevel.useSdPotion;
            if (m_offlevelDirtyMask != 0)
                m_pendingSaveAfterFirstReply = true;
        }

        m_confirmedPrefs = next;
        m_prefs = next;
        if (!ok)
        {
            m_prefsSaveErrorCode = error.empty() ? "save_failed" : error;
        }
        else
        {
            m_prefsSaveErrorCode.clear();
        }
        return true;
    }

    std::vector<std::uint8_t> HnmoAutoPlayState::BuildPrefsQueryPacket() const
    {
        return EncodeF5Packet(0x84, json{{"queryOnly", true}});
    }

    std::vector<std::uint8_t> HnmoAutoPlayState::BuildPrefsSavePacket() const
    {
        if (!m_serverOfflevelPrefs.received)
            return {};
        json payload{
            {"autoReset", m_prefs.autoReset},
            {"autoResetStopAt", m_prefs.autoResetStopAt},
            {"afkSummary", m_prefs.afkSummary},
            {"autoStatEnabled", m_prefs.autoStatEnabled},
            {"strPercent", m_prefs.strPercent},
            {"agiPercent", m_prefs.agiPercent},
            {"vitPercent", m_prefs.vitPercent},
            {"enePercent", m_prefs.enePercent},
            {"cmdPercent", m_prefs.cmdPercent},
            {"antiPkRetreat", m_prefs.antiPkRetreat},
            {"autoMapProgression", m_prefs.autoMapProgression},
            {"autoJoinEvents", m_prefs.autoJoinEvents},
            {"retreatBelowHpPercent", std::clamp(m_settings.retreatHpPercent, 0, 95)},
            {"returnAfterDeath", m_settings.autoReturnAfterDeath},
            {"autoStopMinutes", std::clamp(m_settings.stopAfterMinutes, 0, 1440)},
            {"jewelsToVault", m_settings.autoDepositJewels},
            {"useSdPotion", m_settings.useSdPotion},
        };
        if (m_serverOfflevelPrefs.townTripForPotionsAndRepair.has_value() ||
            (m_offlevelDirtyMask & OfflevelDirtyBit::TownTrip) != 0)
        {
            payload["townTripForPotionsAndRepair"] =
                m_settings.returnWhenOutOfPotions || m_settings.returnWhenBagFull || m_settings.sellJunk;
        }
        return EncodeF5Packet(0x84, payload);
    }

    bool HnmoAutoPlayState::ToggleAutoReset(bool enabled)
    {
        if (!m_prefs.allowAutoReset)
            return false;
        m_prefs.autoReset = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::SetAutoResetStopAt(int limit)
    {
        if (!m_prefs.allowAutoReset)
            return false;
        m_prefs.autoResetStopAt = std::max(0, limit);
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::SetStatSplit(int str, int agi, int vit, int ene, int cmd)
    {
        if (str < 0 || agi < 0 || vit < 0 || ene < 0 || cmd < 0)
            return false;
        if (str + agi + vit + ene + cmd != 100)
            return false;
        m_prefs.strPercent = str;
        m_prefs.agiPercent = agi;
        m_prefs.vitPercent = vit;
        m_prefs.enePercent = ene;
        m_prefs.cmdPercent = cmd;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAfkSummary(bool enabled)
    {
        if (!m_prefs.allowAfkSummary)
            return false;
        m_prefs.afkSummary = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAutoStat(bool enabled)
    {
        m_prefs.autoStatEnabled = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAntiPkRetreat(bool enabled)
    {
        m_prefs.antiPkRetreat = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAutoMapProgression(bool enabled)
    {
        if (!m_prefs.allowAutoMapProgression)
            return false;
        m_prefs.autoMapProgression = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    bool HnmoAutoPlayState::ToggleAutoJoinEvents(bool enabled)
    {
        if (!m_prefs.allowAutoJoinEvents)
            return false;
        m_prefs.autoJoinEvents = enabled;
        m_prefsSaveErrorCode.clear();
        return true;
    }

    namespace
    {
        std::string HexEncodeLower(std::string_view input)
        {
            static constexpr char kHex[] = "0123456789abcdef";
            std::string out;
            out.reserve(input.size() * 2);
            for (unsigned char ch : input)
            {
                out.push_back(kHex[(ch >> 4) & 0x0Fu]);
                out.push_back(kHex[ch & 0x0Fu]);
            }
            return out;
        }

        std::string PathToUtf8(const std::filesystem::path& path)
        {
            const auto u8 = path.u8string();
            return std::string(reinterpret_cast<const char*>(u8.data()), u8.size());
        }
    }

    void HnmoAutoPlayState::MarkOfflevelFieldDirty(std::uint8_t bit)
    {
        m_offlevelDirtyMask = static_cast<std::uint8_t>(m_offlevelDirtyMask | bit);
    }

    void HnmoAutoPlayState::SetCharacterIdentity(std::string_view season, std::string_view characterName, std::string_view serverAddress)
    {
        m_season.assign(season.data(), season.size());
        m_characterName.assign(characterName.data(), characterName.size());
        m_serverAddress.assign(serverAddress.data(), serverAddress.size());
    }

    std::filesystem::path HnmoAutoPlayState::ExtrasFilePath() const
    {
        if (m_characterName.empty())
            return {};
        const std::filesystem::path configDir = Data::Config::GetUserConfigDirectory();
        if (configDir.empty())
            return {};
        const std::string seasonToken = HexEncodeLower(m_season.empty() ? std::string_view("default") : std::string_view(m_season));
        const std::string serverToken = HexEncodeLower(m_serverAddress.empty() ? std::string_view("default") : std::string_view(m_serverAddress));
        const std::string nameToken = HexEncodeLower(m_characterName);
        return configDir / ("autoplay_extras_" + seasonToken + "_" + serverToken + "_" + nameToken + ".json");
    }

    std::string HnmoAutoPlayState::SerializeExtrasJson() const
    {
        json spots = json::array();
        const std::size_t count = std::min<std::size_t>(m_settings.patrolSpots.size(), 8);
        for (std::size_t i = 0; i < count; ++i)
        {
            const auto& spot = m_settings.patrolSpots[i];
            spots.push_back(json{{"map", spot.map}, {"x", spot.x}, {"y", spot.y}});
        }

        const json payload{
            {"season", m_season},
            {"character", m_characterName},
            {"server", m_serverAddress},
            {"returnWhenBagFull", m_settings.returnWhenBagFull},
            {"returnWhenOutOfPotions", m_settings.returnWhenOutOfPotions},
            {"potionsToBuy", std::clamp(m_settings.potionsToBuy, 0, 999)},
            {"sellJunk", m_settings.sellJunk},
            {"stopAfterMinutes", std::clamp(m_settings.stopAfterMinutes, 0, 1440)},
            {"alertOnDeath", m_settings.alertOnDeath},
            {"alertOnBagFull", m_settings.alertOnBagFull},
            {"preset", static_cast<int>(m_settings.preset)},
            {"useManaPotion", m_settings.useManaPotion},
            {"manaThreshold", std::clamp(m_settings.manaThreshold, 0, 100)},
            {"manaPotionsToBuy", std::clamp(m_settings.manaPotionsToBuy, 0, 999)},
            {"useSdPotion", m_settings.useSdPotion},
            {"sdThreshold", std::clamp(m_settings.sdThreshold, 0, 100)},
            {"autoDepositJewels", m_settings.autoDepositJewels},
            {"targetPriority", static_cast<int>(m_settings.targetPriority)},
            {"prioritizeRareDrops", m_settings.prioritizeRareDrops},
            {"patrolEnabled", m_settings.patrolEnabled},
            {"patrolIdleSeconds", std::clamp(m_settings.patrolIdleSeconds, 0, 3600)},
            {"patrolSpots", std::move(spots)},
            {"retreatHpPercent", std::clamp(m_settings.retreatHpPercent, 0, 95)},
            {"autoReturnAfterDeath", m_settings.autoReturnAfterDeath},
            {"sparkleGuide", m_settings.sparkleGuide},
            {"bossFocus", m_settings.bossFocus},
        };
        return payload.dump();
    }

    bool HnmoAutoPlayState::ApplyExtrasJson(std::string_view jsonText)
    {
        if (jsonText.empty())
            return false;

        const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
        if (parsed.is_discarded() || !parsed.is_object())
            return false;

        auto matchesIdentity = [&](const char* key, const std::string& current) {
            if (current.empty())
                return true;
            if (!parsed.contains(key) || !parsed[key].is_string())
                return false;
            return parsed[key].get<std::string>() == current;
        };
        if (!matchesIdentity("season", m_season) ||
            !matchesIdentity("character", m_characterName) ||
            !matchesIdentity("server", m_serverAddress))
        {
            return false;
        }

        auto readBool = [&](const char* key, bool& target) {
            if (parsed.contains(key) && parsed[key].is_boolean())
                target = parsed[key].get<bool>();
        };
        auto readInt = [&](const char* key, int minVal, int maxVal, int& target) {
            if (parsed.contains(key) && parsed[key].is_number_integer())
                target = std::clamp(parsed[key].get<int>(), minVal, maxVal);
        };

        readBool("returnWhenBagFull", m_settings.returnWhenBagFull);
        readBool("returnWhenOutOfPotions", m_settings.returnWhenOutOfPotions);
        readInt("potionsToBuy", 0, 999, m_settings.potionsToBuy);
        readBool("sellJunk", m_settings.sellJunk);
        readInt("stopAfterMinutes", 0, 1440, m_settings.stopAfterMinutes);
        readBool("alertOnDeath", m_settings.alertOnDeath);
        readBool("alertOnBagFull", m_settings.alertOnBagFull);

        int presetInt = static_cast<int>(m_settings.preset);
        readInt("preset", 0, 3, presetInt);
        m_settings.preset = static_cast<UltimatePreset>(presetInt);

        readBool("useManaPotion", m_settings.useManaPotion);
        readInt("manaThreshold", 0, 100, m_settings.manaThreshold);
        readInt("manaPotionsToBuy", 0, 999, m_settings.manaPotionsToBuy);
        readBool("useSdPotion", m_settings.useSdPotion);
        readInt("sdThreshold", 0, 100, m_settings.sdThreshold);
        readBool("autoDepositJewels", m_settings.autoDepositJewels);

        int targetPriorityInt = static_cast<int>(m_settings.targetPriority);
        readInt("targetPriority", 0, 2, targetPriorityInt);
        m_settings.targetPriority = static_cast<TargetPriority>(targetPriorityInt);

        readBool("prioritizeRareDrops", m_settings.prioritizeRareDrops);
        readBool("patrolEnabled", m_settings.patrolEnabled);
        readInt("patrolIdleSeconds", 0, 3600, m_settings.patrolIdleSeconds);

        if (parsed.contains("patrolSpots") && parsed["patrolSpots"].is_array())
        {
            m_settings.patrolSpots.clear();
            for (const auto& entry : parsed["patrolSpots"])
            {
                if (m_settings.patrolSpots.size() >= 8)
                    break;
                if (!entry.is_object())
                    continue;
                if (!entry.contains("map") || !entry["map"].is_number_integer() ||
                    !entry.contains("x") || !entry["x"].is_number_integer() ||
                    !entry.contains("y") || !entry["y"].is_number_integer())
                    continue;
                m_settings.patrolSpots.push_back(PatrolSpot{
                    entry["map"].get<int>(),
                    entry["x"].get<int>(),
                    entry["y"].get<int>(),
                });
            }
        }

        readInt("retreatHpPercent", 0, 95, m_settings.retreatHpPercent);
        readBool("autoReturnAfterDeath", m_settings.autoReturnAfterDeath);
        readBool("sparkleGuide", m_settings.sparkleGuide);
        readBool("bossFocus", m_settings.bossFocus);
        return true;
    }

    bool HnmoAutoPlayState::SaveExtrasToFile(const std::filesystem::path& path) const
    {
        if (path.empty())
            return false;

        std::error_code ec;
        const std::filesystem::path parent = path.parent_path();
        if (!parent.empty())
        {
            std::filesystem::create_directories(parent, ec);
            if (ec)
            {
                MU_LOG_WARN(mu::log::Get("muhelper"), "Failed to create autoplay extras dir '{}': {}",
                            PathToUtf8(parent), ec.message());
                return false;
            }
        }

        std::filesystem::path tmpPath = path;
        tmpPath += ".tmp";
        {
            std::ofstream out(tmpPath, std::ios::binary | std::ios::trunc);
            if (!out.is_open())
            {
                MU_LOG_WARN(mu::log::Get("muhelper"), "Failed to open temp autoplay extras file '{}'",
                            PathToUtf8(tmpPath));
                return false;
            }

            const std::string body = SerializeExtrasJson();
            out.write(body.data(), static_cast<std::streamsize>(body.size()));
            out.flush();
            if (!out.good())
            {
                out.close();
                std::error_code rmEc;
                std::filesystem::remove(tmpPath, rmEc);
                MU_LOG_WARN(mu::log::Get("muhelper"), "Failed to write temp autoplay extras file '{}'",
                            PathToUtf8(tmpPath));
                return false;
            }
        }

        std::filesystem::rename(tmpPath, path, ec);
        if (ec)
        {
            std::error_code rmEc;
            std::filesystem::remove(tmpPath, rmEc);
            MU_LOG_WARN(mu::log::Get("muhelper"), "Failed to rename autoplay extras '{}' -> '{}': {}",
                        PathToUtf8(tmpPath), PathToUtf8(path), ec.message());
            return false;
        }
        return true;
    }

    bool HnmoAutoPlayState::LoadExtrasFromFile(const std::filesystem::path& path)
    {
        if (path.empty())
            return false;

        std::ifstream in(path, std::ios::binary);
        if (!in.is_open())
            return false;

        const std::string body((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());
        return ApplyExtrasJson(body);
    }

    void HnmoAutoPlayState::ResetPrefs()
    {
        m_prefs = HnmoAutoPlayPrefs{};
        m_confirmedPrefs = HnmoAutoPlayPrefs{};
        m_serverOfflevelPrefs = ServerOfflevelPrefs{};
        m_settings = HnmoAutoPlaySettings{};
        m_offlevelDirtyMask = 0;
        m_pendingSaveAfterFirstReply = false;
        ResetStats();
        m_prefsSaveErrorCode.clear();
    }

    void HnmoAutoPlayState::ApplyPreset(UltimatePreset preset)
    {
        m_settings.preset = preset;
        switch (preset)
        {
        case UltimatePreset::Balanced:
            m_settings.returnWhenBagFull = true;
            m_settings.returnWhenOutOfPotions = true;
            m_settings.potionsToBuy = 20;
            m_settings.sellJunk = true;
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 30;
            m_settings.manaPotionsToBuy = 10;
            m_settings.useSdPotion = false;
            m_settings.sdThreshold = 0;
            m_settings.autoDepositJewels = true;
            m_settings.targetPriority = TargetPriority::Nearest;
            m_settings.prioritizeRareDrops = true;
            m_settings.patrolEnabled = false;
            m_settings.patrolIdleSeconds = 0;
            m_settings.retreatHpPercent = 15;
            m_settings.autoReturnAfterDeath = false;
            m_settings.sparkleGuide = false;
            m_settings.bossFocus = false;
            break;
        case UltimatePreset::AfkFarm:
            m_settings.returnWhenBagFull = true;
            m_settings.returnWhenOutOfPotions = true;
            m_settings.potionsToBuy = 40;
            m_settings.sellJunk = true;
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 35;
            m_settings.manaPotionsToBuy = 20;
            m_settings.useSdPotion = true;
            m_settings.sdThreshold = 40;
            m_settings.autoDepositJewels = true;
            m_settings.targetPriority = TargetPriority::Nearest;
            m_settings.prioritizeRareDrops = true;
            m_settings.patrolEnabled = true;
            m_settings.patrolIdleSeconds = 15;
            m_settings.retreatHpPercent = 20;
            m_settings.autoReturnAfterDeath = true;
            m_settings.sparkleGuide = false;
            m_settings.bossFocus = false;
            break;
        case UltimatePreset::BossHunt:
            m_settings.returnWhenBagFull = true;
            m_settings.returnWhenOutOfPotions = true;
            m_settings.potionsToBuy = 30;
            m_settings.sellJunk = true;
            m_settings.useManaPotion = true;
            m_settings.manaThreshold = 40;
            m_settings.manaPotionsToBuy = 20;
            m_settings.useSdPotion = true;
            m_settings.sdThreshold = 50;
            m_settings.autoDepositJewels = true;
            m_settings.targetPriority = TargetPriority::AggroFirst;
            m_settings.prioritizeRareDrops = true;
            m_settings.patrolEnabled = false;
            m_settings.patrolIdleSeconds = 0;
            m_settings.retreatHpPercent = 15;
            m_settings.autoReturnAfterDeath = false;
            m_settings.sparkleGuide = true;
            m_settings.bossFocus = true;
            break;
        case UltimatePreset::Custom:
        default:
            break;
        }
    }

    void HnmoAutoPlayState::ResetSettingsToDefaults()
    {
        // Server-synced prefs (autoReset, afkSummary, etc.) live in m_prefs and are kept across reset.
        m_settings = HnmoAutoPlaySettings{};
    }

    void HnmoAutoPlayState::ResetStats()
    {
        m_stats = HnmoSessionStats{};
    }

    void HnmoAutoPlayState::AddPatrolSpot(int map, int x, int y)
    {
        if (m_settings.patrolSpots.size() >= 8)
            return;
        m_settings.patrolSpots.push_back(PatrolSpot{map, x, y});
    }

    void HnmoAutoPlayState::ClearPatrolSpots()
    {
        m_settings.patrolSpots.clear();
    }

    void HnmoAutoPlayState::CycleTargetPriority()
    {
        const int next = (static_cast<int>(m_settings.targetPriority) + 1) % 3;
        m_settings.targetPriority = static_cast<TargetPriority>(next);
        m_settings.preset = UltimatePreset::Custom;
    }

    HnmoAutoPlayState& HnmoState()
    {
        static HnmoAutoPlayState instance;
        return instance;
    }
}
