#include "stdafx.h"
#include "UI/Hnmo/HnmoTeleportNpcWindow.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"

#include <algorithm>
#include <vector>

namespace mu::ui::hnmo
{
namespace
{
constexpr std::uint8_t kCommandSubCode = 0x4A;
constexpr std::uint8_t kStateSubCode = 0x4B;

std::string FormatWithCommas(std::int64_t value)
{
    std::string raw = std::to_string(value);
    const std::size_t start = (!raw.empty() && raw[0] == '-') ? 1u : 0u;
    std::string out;
    out.reserve(raw.size() + raw.size() / 3);
    if (start == 1u)
        out.push_back('-');
    const std::size_t digits = raw.size() - start;
    for (std::size_t i = 0; i < digits; ++i)
    {
        if (i > 0 && (digits - i) % 3 == 0)
            out.push_back(',');
        out.push_back(raw[start + i]);
    }
    return out;
}

std::string PickLocalized(const nlohmann::json& obj, const char* keyEn, const char* keyVi)
{
    const std::string en = JsonStr(obj, keyEn);
    const std::string vi = JsonStr(obj, keyVi);
    return IsVietnamese() ? (vi.empty() ? en : vi) : (en.empty() ? vi : en);
}
} // namespace

CHnmoTeleportNpcWindow& CHnmoTeleportNpcWindow::Instance()
{
    static CHnmoTeleportNpcWindow s_instance;
    return s_instance;
}

void CHnmoTeleportNpcWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    SendCommand(0, {});
}

void CHnmoTeleportNpcWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoTeleportNpcWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoTeleportNpcWindow::ResetSession()
{
    Close();
    auto& m = m_View.GetModel();
    m.enabled = true;
    m.hasEvent = false;
    m.eventOk = false;
    m.isEmpty = false;
    m.summary.clear();
    m.eventText.clear();
    m.destinations.clear();
    DirtyAll();
}

void CHnmoTeleportNpcWindow::SendCommand(std::uint8_t action, const std::string& destinationId)
{
    if (SocketClient == nullptr)
        return;

    const std::size_t maxIdBytes = 255u - 6u;
    const std::size_t idLen = std::min(destinationId.size(), maxIdBytes);
    const std::size_t totalLen = 6u + idLen; // C1 <len> F5 4A <action> <utf8...>\0

    std::vector<BYTE> packet(totalLen, 0);
    packet[0] = 0xC1;
    packet[1] = static_cast<BYTE>(totalLen);
    packet[2] = 0xF5;
    packet[3] = kCommandSubCode;
    packet[4] = action;
    if (idLen > 0)
        std::copy_n(destinationId.begin(), idLen, packet.begin() + 5);
    packet[totalLen - 1] = 0;
    SocketClient->Send(packet.data(), static_cast<int32_t>(packet.size()));
}

bool CHnmoTeleportNpcWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size < 6 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != kStateSubCode)
        return false;

    nlohmann::json root;
    if (!ParseF5JsonPacket(data, size, root))
        return true;

    const bool enabled = root.contains("enabled") ? JsonBool(root, "enabled") : false;
    const bool openFlag = JsonBool(root, "open");
    const bool closeAfterWarp = JsonBool(root, "closeAfterWarp");
    const bool hasEvent = root.contains("event") && root["event"].is_object();
    const bool eventOk = hasEvent ? JsonBool(root["event"], "ok") : false;

    if (openFlag)
    {
        m_Open = true;
        m_View.Ensure();
        UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    }
    else if (eventOk && closeAfterWarp && m_Open)
    {
        Close();
        return true;
    }

    auto& m = m_View.GetModel();
    RefreshLabels();
    m.enabled = enabled;
    m.hasEvent = hasEvent;
    m.eventOk = eventOk;
    m.eventText = hasEvent ? PickLocalized(root["event"], "textEn", "textVi") : Rml::String{};

    if (root.contains("me") && root["me"].is_object())
    {
        const auto& me = root["me"];
        const int level = JsonInt(me, "level");
        const int resets = JsonInt(me, "resets");
        const std::int64_t zen = me.contains("zen") && me["zen"].is_number() ? me["zen"].get<std::int64_t>() : 0;
        if (IsVietnamese())
        {
            m.summary = "Cấp độ: " + std::to_string(level) + " | Reset: " + std::to_string(resets) +
                        " | Zen: " + FormatWithCommas(zen);
        }
        else
        {
            m.summary = "Your Level: " + std::to_string(level) + " | Resets: " + std::to_string(resets) +
                        " | Zen: " + FormatWithCommas(zen);
        }
    }
    else
    {
        m.summary.clear();
    }

    m.destinations.clear();
    if (root.contains("destinations") && root["destinations"].is_array())
    {
        for (const auto& dest : root["destinations"])
        {
            if (!dest.is_object())
                continue;

            const int minLevel = JsonInt(dest, "minLevel");
            const int maxLevel = JsonInt(dest, "maxLevel");
            const int minResets = JsonInt(dest, "minResets");
            const std::int64_t zenCost =
                dest.contains("zenCost") && dest["zenCost"].is_number() ? dest["zenCost"].get<std::int64_t>() : 0;
            const bool vipOnly = JsonBool(dest, "vipOnly");
            const bool allowPk = dest.contains("allowPk") ? JsonBool(dest, "allowPk") : true;
            const bool eligible = JsonBool(dest, "eligible");

            std::vector<std::string> reqs;
            if (minLevel > 0 || maxLevel > 0)
            {
                const std::string cap = maxLevel > 0 ? (std::to_string(minLevel) + "-" + std::to_string(maxLevel))
                                                     : (std::to_string(minLevel) + "+");
                reqs.push_back(Tx("Lv ", "Cấp ") + cap);
            }
            if (minResets > 0)
            {
                reqs.push_back(std::to_string(minResets) + " RS");
            }
            if (vipOnly)
            {
                reqs.push_back("VIP");
            }
            if (!allowPk)
            {
                reqs.push_back(Tx("No PK", "Cấm PK"));
            }
            reqs.push_back(zenCost > 0 ? (FormatWithCommas(zenCost) + " Zen") : Tx("Free", "Miễn phí"));

            std::string reqLine;
            for (std::size_t i = 0; i < reqs.size(); ++i)
            {
                if (i > 0)
                    reqLine += " · ";
                reqLine += reqs[i];
            }

            const std::string reason = eligible ? std::string{} : PickLocalized(dest, "reasonEn", "reasonVi");
            m.destinations.push_back({
                JsonStr(dest, "id"),
                PickLocalized(dest, "nameEn", "nameVi"),
                reqLine,
                reason,
                Tx("Warp", "Dịch Chuyển"),
                eligible,
                !reason.empty(),
            });
        }
    }

    m.isEmpty = m.destinations.empty();
    DirtyAll();
    return true;
}

void CHnmoTeleportNpcWindow::DirtyAll()
{
    m_View.MarkDirty("enabled");
    m_View.MarkDirty("has_event");
    m_View.MarkDirty("is_empty");
    m_View.MarkDirty("title");
    m_View.MarkDirty("summary");
    m_View.MarkDirty("event_text");
    m_View.MarkDirty("empty_label");
    m_View.MarkDirty("disabled_label");
    m_View.MarkDirty("close_label");
    m_View.MarkDirty("destinations");
}

void CHnmoTeleportNpcWindow::RefreshLabels()
{
    auto& m = m_View.GetModel();
    m.title = Tx("Teleport NPC", "NPC Dịch Chuyển");
    m.emptyLabel = Tx("No destinations configured yet.", "Chưa có điểm dịch chuyển nào.");
    m.disabledLabel = Tx("Teleport NPC is not available right now.", "NPC Dịch Chuyển hiện đang tạm khóa.");
    m.closeLabel = Tx("Close", "Đóng");
    DirtyAll();
}

void CHnmoTeleportNpcWindow::BindModel(Rml::DataModelConstructor& c, TeleportNpcRmlModel& model)
{
    auto destStruct = c.RegisterStruct<TeleportDestItem>();
    destStruct.RegisterMember("id", &TeleportDestItem::id);
    destStruct.RegisterMember("name", &TeleportDestItem::name);
    destStruct.RegisterMember("reqs", &TeleportDestItem::reqs);
    destStruct.RegisterMember("reason", &TeleportDestItem::reason);
    destStruct.RegisterMember("warp_label", &TeleportDestItem::warpLabel);
    destStruct.RegisterMember("eligible", &TeleportDestItem::eligible);
    destStruct.RegisterMember("has_reason", &TeleportDestItem::hasReason);
    c.RegisterArray<std::vector<TeleportDestItem>>();

    c.Bind("enabled", &model.enabled);
    c.Bind("has_event", &model.hasEvent);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("summary", &model.summary);
    c.Bind("event_text", &model.eventText);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("disabled_label", &model.disabledLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("destinations", &model.destinations);

    c.BindEventCallback("tp_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
    c.BindEventCallback("tp_warp", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.size() < 2 || !args[1].Get<bool>())
            return;
        SendCommand(1, args[0].Get<Rml::String>());
    });
}
} // namespace mu::ui::hnmo
