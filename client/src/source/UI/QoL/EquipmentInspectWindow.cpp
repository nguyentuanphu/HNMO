// <copyright file="EquipmentInspectWindow.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "UI/QoL/EquipmentInspectWindow.h"

#include "json.hpp"

#include <algorithm>
#include <cctype>

namespace UI::QoL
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

std::string_view TrimAscii(std::string_view s)
{
    while (!s.empty() && (s.front() == ' ' || s.front() == '\t'))
    {
        s.remove_prefix(1);
    }
    while (!s.empty() && (s.back() == ' ' || s.back() == '\t'))
    {
        s.remove_suffix(1);
    }
    return s;
}

bool IsClassicClassCode(std::string_view classCode) noexcept
{
    return classCode == "DW" || classCode == "SM" ||
           classCode == "DK" || classCode == "BK" ||
           classCode == "ELF" || classCode == "ME" ||
           classCode == "MG";
}
} // namespace

const std::array<InspectSlotLabel, kInspectSlotCount>& EquipmentInspectWindow::CanonicalSlotLabels() noexcept
{
    static constexpr std::array<InspectSlotLabel, kInspectSlotCount> kLabels{{
        {0, "weapon_left", "Weapon (Left)", "Vũ khí (Trái)"},
        {1, "weapon_right", "Weapon (Right)", "Vũ khí (Phải)"},
        {2, "helm", "Helm", "Mũ"},
        {3, "armor", "Armor", "Áo"},
        {4, "pants", "Pants", "Quần"},
        {5, "gloves", "Gloves", "Găng"},
        {6, "boots", "Boots", "Giày"},
        {7, "wings", "Wings", "Cánh"},
        {8, "pet_helper", "Pet / Helper", "Thú cưỡi & Trợ thủ"},
        {9, "pendant", "Pendant", "Dây chuyền"},
        {10, "ring_left", "Ring (Left)", "Nhẫn (Trái)"},
        {11, "ring_right", "Ring (Right)", "Nhẫn (Phải)"},
    }};
    return kLabels;
}

bool EquipmentInspectWindow::IsClassicSeasonCode(std::string_view seasonCode) noexcept
{
    const std::string lower = ToLowerAscii(seasonCode);
    return lower == "classic" || lower == "0.97d" || lower == "classic-0.97d";
}

bool EquipmentInspectWindow::IsSafeDisplayText(std::string_view text) noexcept
{
    if (text.size() > 200)
    {
        return false;
    }
    for (unsigned char ch : text)
    {
        if (ch < 0x20 || ch == 0x7F || ch == '<' || ch == '>')
        {
            return false;
        }
    }
    const std::string lower = ToLowerAscii(text);
    const std::string dotCom = ".com";
    return lower.find(std::string("github") + dotCom) == std::string::npos &&
           lower.find(std::string("githubusercontent") + dotCom) == std::string::npos &&
           lower.find(std::string("gitlab") + dotCom) == std::string::npos;
}

void EquipmentInspectWindow::SetFeatureEnabled(bool enabled)
{
    m_featureEnabled = enabled;
    if (!m_featureEnabled)
    {
        CloseModal(false);
        m_character.reset();
        m_slots.clear();
        m_hiddenByTarget = false;
        m_statusMessageEn.clear();
        m_statusMessageVi.clear();
    }
}

std::optional<std::string> EquipmentInspectWindow::ParseInspectSlashCommand(std::string_view chatLine) const
{
    if (!m_featureEnabled)
    {
        return std::nullopt;
    }
    const std::string_view trimmed = TrimAscii(chatLine);
    static constexpr std::string_view kPrefix = "/inspect";
    if (trimmed.size() <= kPrefix.size() ||
        ToLowerAscii(trimmed.substr(0, kPrefix.size())) != kPrefix ||
        (trimmed[kPrefix.size()] != ' ' && trimmed[kPrefix.size()] != '\t'))
    {
        return std::nullopt;
    }

    const std::string_view target = TrimAscii(trimmed.substr(kPrefix.size()));
    if (target.empty() || target.size() > 16 || !IsSafeDisplayText(target))
    {
        return std::nullopt;
    }
    return std::string(target);
}

InspectResponseResult EquipmentInspectWindow::ValidateRequestPreflight(
    const TargetProximityContext& proximity,
    std::int64_t nowMs) const
{
    if (!m_featureEnabled)
    {
        return {false, false, false, "feature_disabled",
                "Equipment inspect is disabled.", "Tính năng xem trang bị đang tắt."};
    }
    if (m_requestInFlight || (nowMs - m_lastRequestMs) < kInspectRateLimitMs)
    {
        return {false, false, true, "rate_limited",
                "Please wait a moment before inspecting again.",
                "Vui lòng đợi một chút trước khi xem tiếp."};
    }
    if (!proximity.targetOnline ||
        proximity.requesterRealm != proximity.targetRealm ||
        proximity.requesterMapId != proximity.targetMapId ||
        proximity.tileDistance < 0 ||
        proximity.tileDistance > kMaxInspectTileRange)
    {
        return {false, false, false, "not_found_or_out_of_range",
                "Player not found or out of inspect range.",
                "Không tìm thấy người chơi hoặc ngoài tầm nhìn."};
    }
    return {true, false, false, "", "", ""};
}

void EquipmentInspectWindow::MarkRequestStarted(std::int64_t nowMs) noexcept
{
    m_requestInFlight = true;
    m_lastRequestMs = nowMs;
}

void EquipmentInspectWindow::MarkRequestFinished() noexcept
{
    m_requestInFlight = false;
}

InspectResponseResult EquipmentInspectWindow::RequestInspect(
    std::string_view targetName,
    std::string_view realmKey,
    std::string_view seasonCode,
    std::string_view locale,
    const TargetProximityContext& proximity,
    std::int64_t nowMs)
{
    const InspectResponseResult preflight = ValidateRequestPreflight(proximity, nowMs);
    if (!preflight.accepted)
    {
        return preflight;
    }
    if (!m_fetcher)
    {
        return {false, false, false, "unavailable",
                "Equipment inspect service is not connected.",
                "Dịch vụ xem trang bị chưa sẵn sàng."};
    }

    MarkRequestStarted(nowMs);
    const std::string body = m_fetcher(targetName, realmKey, locale);
    if (body.empty())
    {
        MarkRequestFinished();
        return {false, false, false, "network_error",
                "Unable to inspect equipment right now.",
                "Không thể xem trang bị lúc này."};
    }
    return LoadInspectResponseJson(body, seasonCode);
}

InspectResponseResult EquipmentInspectWindow::LoadInspectResponseJson(
    std::string_view jsonText,
    std::string_view seasonCode)
{
    m_requestInFlight = false;
    if (!m_featureEnabled)
    {
        return {false, false, false, "feature_disabled",
                "Equipment inspect is disabled.", "Tính năng xem trang bị đang tắt."};
    }

    const json doc = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_object() ||
        !doc.contains("schemaVersion") || doc["schemaVersion"].get<int>() != 1 ||
        !doc.contains("status") || !doc["status"].is_string())
    {
        return {false, false, false, "invalid_response",
                "Unable to inspect equipment right now.", "Không thể xem trang bị lúc này."};
    }

    const std::string status = doc["status"].get<std::string>();
    if (status == "feature_disabled")
    {
        SetFeatureEnabled(false);
        return {false, false, false, "feature_disabled",
                "Equipment inspect is disabled.", "Tính năng xem trang bị đang tắt."};
    }
    if (status == "rate_limited")
    {
        return {false, false, true, "rate_limited",
                "Rate limited.", "Thao tác quá nhanh."};
    }
    if (status == "not_found_or_out_of_range")
    {
        return {false, false, false, "not_found_or_out_of_range",
                "Player not found or out of range.", "Không tìm thấy người chơi hoặc quá xa."};
    }

    if (status == "hidden_by_player")
    {
        m_character.reset();
        m_slots.clear();
        m_hiddenByTarget = true;
        m_modalOpen = true;
        m_focusRestored = false;
        m_statusMessageEn = "This player has hidden their equipment.";
        m_statusMessageVi = "Người chơi này đã ẩn trang bị.";
        return {true, true, false, "", m_statusMessageEn, m_statusMessageVi};
    }

    if (status != "ok" || !doc.contains("character") || !doc["character"].is_object() ||
        !doc.contains("slots") || !doc["slots"].is_array())
    {
        return {false, false, false, "invalid_ok_payload",
                "Invalid inspect payload.", "Dữ liệu trang bị không hợp lệ."};
    }

    const auto& ch = doc["character"];
    if (!ch.contains("characterName") || !ch["characterName"].is_string() ||
        !ch.contains("classCode") || !ch["classCode"].is_string() ||
        !ch.contains("level") || !ch["level"].is_number_integer())
    {
        return {false, false, false, "invalid_character_header",
                "Invalid character header.", "Thông tin nhân vật không hợp lệ."};
    }

    const bool isClassic = IsClassicSeasonCode(seasonCode);
    InspectedCharacterHeader header;
    header.characterName = ch["characterName"].get<std::string>();
    header.classCode = ch["classCode"].get<std::string>();
    if (!IsSafeDisplayText(header.characterName) || !IsSafeDisplayText(header.classCode) ||
        (isClassic && !IsClassicClassCode(header.classCode)))
    {
        return {false, false, false, "unsafe_or_disallowed_character",
                "Invalid character info.", "Thông tin nhân vật không hợp lệ."};
    }

    if (ch.contains("className") && ch["className"].is_object())
    {
        if (ch["className"].contains("en") && ch["className"]["en"].is_string())
            header.classNameEn = ch["className"]["en"].get<std::string>();
        if (ch["className"].contains("vi") && ch["className"]["vi"].is_string())
            header.classNameVi = ch["className"]["vi"].get<std::string>();
    }
    if (!IsSafeDisplayText(header.classNameEn) || !IsSafeDisplayText(header.classNameVi))
    {
        return {false, false, false, "unsafe_class_name",
                "Invalid character info.", "Thông tin nhân vật không hợp lệ."};
    }

    header.level = ch["level"].get<int>();
    header.resetCount = (ch.contains("resetCount") && ch["resetCount"].is_number_integer())
                            ? ch["resetCount"].get<int>()
                            : 0;
    header.masterResetCount = (!isClassic && ch.contains("masterResetCount") &&
                               ch["masterResetCount"].is_number_integer())
                                  ? ch["masterResetCount"].get<int>()
                                  : 0;
    if (ch.contains("guildName") && ch["guildName"].is_string())
    {
        const std::string g = ch["guildName"].get<std::string>();
        if (IsSafeDisplayText(g) && !g.empty())
        {
            header.guildName = g;
        }
    }

    std::vector<InspectedItemSlot> nextSlots;
    const auto& labels = CanonicalSlotLabels();
    for (const auto& s : doc["slots"])
    {
        if (!s.is_object() || !s.contains("slotIndex") || !s["slotIndex"].is_number_integer() ||
            !s.contains("itemGroup") || !s["itemGroup"].is_number_integer() ||
            !s.contains("itemNumber") || !s["itemNumber"].is_number_integer())
        {
            return {false, false, false, "malformed_slot",
                    "Malformed equipment slot.", "Dữ liệu ô trang bị lỗi."};
        }

        // Security invariant: server must never leak itemSerial or PII keys inside slots.
        if (s.contains("itemSerial") || s.contains("accountId") || s.contains("accountName"))
        {
            return {false, false, false, "sensitive_field_leak_rejected",
                    "Blocked unsafe payload.", "Chặn dữ liệu không an toàn."};
        }

        InspectedItemSlot slot;
        slot.slotIndex = s["slotIndex"].get<int>();
        if (slot.slotIndex < 0 || slot.slotIndex >= static_cast<int>(kInspectSlotCount))
        {
            return {false, false, false, "slot_index_out_of_bounds",
                    "Slot index out of bounds.", "Vị trí ô trang bị sai."};
        }
        slot.slotKey = s.contains("slotKey") && s["slotKey"].is_string()
                           ? s["slotKey"].get<std::string>()
                           : std::string(labels[static_cast<std::size_t>(slot.slotIndex)].slotKey);
        slot.itemGroup = s["itemGroup"].get<int>();
        slot.itemNumber = s["itemNumber"].get<int>();
        if (slot.itemGroup < 0 || slot.itemGroup >= 16 || slot.itemNumber < 0 || slot.itemNumber >= 512)
        {
            return {false, false, false, "item_out_of_bounds",
                    "Item ID out of bounds.", "Mã vật phẩm sai."};
        }

        if (s.contains("itemName") && s["itemName"].is_object())
        {
            if (s["itemName"].contains("en") && s["itemName"]["en"].is_string())
                slot.itemNameEn = s["itemName"]["en"].get<std::string>();
            if (s["itemName"].contains("vi") && s["itemName"]["vi"].is_string())
                slot.itemNameVi = s["itemName"]["vi"].get<std::string>();
        }
        if (!IsSafeDisplayText(slot.itemNameEn) || !IsSafeDisplayText(slot.itemNameVi))
        {
            return {false, false, false, "unsafe_item_name",
                    "Blocked unsafe item label.", "Chặn tên vật phẩm không hợp lệ."};
        }

        if (s.contains("upgradeLevel") && s["upgradeLevel"].is_number_integer())
            slot.upgradeLevel = std::clamp(s["upgradeLevel"].get<int>(), 0, 15);
        if (s.contains("hasSkill") && s["hasSkill"].is_boolean())
            slot.hasSkill = s["hasSkill"].get<bool>();
        if (s.contains("hasLuck") && s["hasLuck"].is_boolean())
            slot.hasLuck = s["hasLuck"].get<bool>();
        if (s.contains("additionalOptionLevel") && s["additionalOptionLevel"].is_number_integer())
            slot.additionalOptionLevel = std::clamp(s["additionalOptionLevel"].get<int>(), 0, 7);

        if (s.contains("excellentOptions") && s["excellentOptions"].is_array())
        {
            for (const auto& opt : s["excellentOptions"])
            {
                if (opt.is_string() && IsSafeDisplayText(opt.get<std::string>()))
                    slot.excellentOptions.push_back(opt.get<std::string>());
            }
        }
        if (s.contains("ancientSetName") && s["ancientSetName"].is_string() &&
            IsSafeDisplayText(s["ancientSetName"].get<std::string>()))
        {
            slot.ancientSetName = s["ancientSetName"].get<std::string>();
        }

        // Classic 0.97d purity: strictly zero harmony/380/socket options on Classic realms.
        if (!isClassic)
        {
            if (s.contains("harmonyOption") && s["harmonyOption"].is_string() &&
                IsSafeDisplayText(s["harmonyOption"].get<std::string>()))
            {
                slot.harmonyOption = s["harmonyOption"].get<std::string>();
            }
            if (s.contains("has380Option") && s["has380Option"].is_boolean())
            {
                slot.has380Option = s["has380Option"].get<bool>();
            }
            if (s.contains("socketOptions") && s["socketOptions"].is_array())
            {
                for (const auto& sock : s["socketOptions"])
                {
                    if (sock.is_string() && IsSafeDisplayText(sock.get<std::string>()))
                        slot.socketOptions.push_back(sock.get<std::string>());
                }
            }
        }

        nextSlots.push_back(std::move(slot));
    }

    m_character = std::move(header);
    m_slots = std::move(nextSlots);
    m_hiddenByTarget = false;
    m_modalOpen = true;
    m_focusRestored = false;
    m_statusMessageEn.clear();
    m_statusMessageVi.clear();
    return {true, false, false, "", "", ""};
}

std::string EquipmentInspectWindow::BuildPrivacyUpdateJson(
    std::string_view realmKey,
    std::string_view characterName,
    bool hideEquipment,
    bool applyToAccount) const
{
    json body{
        {"realmKey", std::string(realmKey)},
        {"characterName", std::string(characterName)},
        {"hideEquipment", hideEquipment},
        {"applyToAccount", applyToAccount},
    };
    return body.dump();
}

bool EquipmentInspectWindow::ApplyPrivacyResponseJson(std::string_view jsonText)
{
    const json doc = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_object() ||
        !doc.contains("hideEquipment") || !doc["hideEquipment"].is_boolean())
    {
        return false;
    }
    m_hideMyEquipment = doc["hideEquipment"].get<bool>();
    return true;
}

bool EquipmentInspectWindow::RequestSetPrivacy(
    std::string_view realmKey,
    std::string_view characterName,
    bool hideEquipment,
    bool applyToAccount)
{
    if (!m_featureEnabled || !m_privacyUpdater)
    {
        m_statusMessageEn = "Privacy service is not connected.";
        m_statusMessageVi = "Dịch vụ cài đặt riêng tư chưa sẵn sàng.";
        return false;
    }
    const bool previous = m_hideMyEquipment;
    const std::string body = m_privacyUpdater(realmKey, characterName, hideEquipment, applyToAccount);
    if (body.empty() || !ApplyPrivacyResponseJson(body))
    {
        m_hideMyEquipment = previous;
        m_statusMessageEn = "Failed to save equipment privacy setting.";
        m_statusMessageVi = "Lưu cài đặt ẩn trang bị thất bại.";
        return false;
    }
    return true;
}

void EquipmentInspectWindow::CloseModal(bool viaEscape)
{
    m_modalOpen = false;
    if (viaEscape)
    {
        m_focusRestored = true;
    }
}

bool EquipmentInspectWindow::HandleKeyEscape()
{
    if (!IsOpen())
    {
        return false;
    }
    CloseModal(true);
    return true;
}

EquipmentInspectViewModel EquipmentInspectWindow::BuildViewModel(
    std::string_view locale,
    int viewportWidth,
    int viewportHeight) const
{
    EquipmentInspectViewModel vm;
    if (!IsOpen())
    {
        return vm;
    }

    (void)viewportHeight;
    const bool vi = ToLowerAscii(locale) == "vi";
    vm.open = true;
    vm.readOnly = true;
    vm.hideMyEquipment = m_hideMyEquipment;
    vm.hiddenByTarget = m_hiddenByTarget;
    vm.focusRestored = m_focusRestored;
    vm.mobileLayout = viewportWidth > 0 && viewportWidth <= 480;
    vm.modalWidthPx = vm.mobileLayout ? std::max(320, viewportWidth - 24) : 480;
    vm.gridColumns = vm.mobileLayout ? 2 : 3;
    vm.titleText = vi ? "Xem trang bị" : "Inspect Gear";
    vm.hideToggleLabel = vi ? "Ẩn trang bị của tôi" : "Hide my equipment";
    vm.statusMessage = vi ? m_statusMessageVi : m_statusMessageEn;
    vm.character = m_character;
    vm.slots = m_slots;
    return vm;
}

EquipmentInspectWindow& GlobalEquipmentInspectWindow()
{
    static EquipmentInspectWindow instance;
    return instance;
}
} // namespace UI::QoL
